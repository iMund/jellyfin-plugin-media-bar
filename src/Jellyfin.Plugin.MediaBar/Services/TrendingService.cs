using System.Globalization;
using Jellyfin.Plugin.MediaBarPlus.Configuration;
using Jellyfin.Plugin.MediaBarPlus.Model;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.MediaBarPlus.Services
{
    public interface ITrendingConfigurationProvider
    {
        PluginConfiguration Current { get; }
    }

    public sealed class PluginTrendingConfigurationProvider : ITrendingConfigurationProvider
    {
        public PluginConfiguration Current => MediaBarPlugin.GetConfiguration();
    }

    public interface ITrendingService
    {
        TrendingResponse GetCurrent(Guid userId);

        Task<TrendingRefreshResult> RefreshAsync(bool force, CancellationToken cancellationToken);
    }

    public sealed class TrendingService : ITrendingService
    {
        private const int MaxCachedItems = 100;

        private readonly ITrendingConfigurationProvider _configuration;
        private readonly ISeerrClient _seerrClient;
        private readonly ITrendingLibraryLookup _lookup;
        private readonly ITrendingCacheStore _store;
        private readonly ISeerrApiKeyStore _secrets;
        private readonly ILogger<TrendingService> _logger;
        private readonly ITrendingLogoService? _logos;
        private readonly TimeProvider _time;
        private readonly SemaphoreSlim _gate = new SemaphoreSlim(1, 1);
        private readonly object _cacheLock = new object();
        private bool _loaded;
        private TrendingCache? _cache;

        public TrendingService(
            ITrendingConfigurationProvider configuration,
            ISeerrClient seerrClient,
            ITrendingLibraryLookup lookup,
            ITrendingCacheStore store,
            ISeerrApiKeyStore secrets,
            ILogger<TrendingService> logger,
            ITrendingLogoService? logos = null,
            TimeProvider? timeProvider = null)
        {
            _configuration = configuration;
            _seerrClient = seerrClient;
            _lookup = lookup;
            _store = store;
            _secrets = secrets;
            _logger = logger;
            _logos = logos;
            _time = timeProvider ?? TimeProvider.System;
        }

        public TrendingResponse GetCurrent(Guid userId)
        {
            PluginConfiguration config = _configuration.Current;
            if (!config.TrendingEnabled)
            {
                return new TrendingResponse { Enabled = false };
            }

            lock (_cacheLock)
            {
                EnsureLoadedLocked();

                string apiKey = _secrets.Read().Key ?? string.Empty;
                string hash = PluginConfiguration.TrendingSourceHash(
                    config.TrendingUrl,
                    config.TrendingWindow,
                    config.TrendingPages,
                    apiKey);
                TrendingCache? cache = _cache;

                if (cache is null ||
                    !TrendingCachePolicy.IsUsable(
                        cache.UpdatedAt,
                        _time.GetUtcNow(),
                        cache.SourceHash,
                        hash))
                {
                    return new TrendingResponse { Enabled = true };
                }

                var responseItems = new List<TrendingItem>();
                var cacheItems = new List<TrendingItem>(cache.Items.Count);
                var seenResponse = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var seenCache = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                bool changed = false;

                foreach (TrendingItem cachedItem in cache.Items)
                {
                    if (cachedItem is null)
                    {
                        changed = true;
                        continue;
                    }

                    TrendingResolution resolution = _lookup.Resolve(cachedItem, userId);

                    if (resolution.Visibility == TrendingVisibility.Missing)
                    {
                        // Gone from the whole library: safe to drop from the shared cache.
                        changed = true;
                        continue;
                    }

                    if (resolution.Item is null)
                    {
                        // Hidden for this user only. Keep it in the shared cache.
                        seenCache.Add(cachedItem.ItemId);
                        cacheItems.Add(cachedItem);
                        continue;
                    }

                    TrendingItem cacheItem = cachedItem;
                    if (resolution.ItemIdChanged)
                    {
                        changed = true;
                        cacheItem = resolution.Item!;
                        cacheItem.LogoAttemptedAt = cachedItem.LogoAttemptedAt;
                    }

                    if (!seenCache.Add(cacheItem.ItemId))
                    {
                        changed = true;
                        continue;
                    }

                    cacheItems.Add(cacheItem);

                    if (seenResponse.Add(resolution.Item.ItemId))
                    {
                        responseItems.Add(resolution.Item);
                    }
                }

                if (changed)
                {
                    cache.Items = cacheItems;
                    PersistLocked(cache);
                }

                return new TrendingResponse
                {
                    Enabled = true,
                    UpdatedAt = cache.UpdatedAt,
                    Items = responseItems
                        .Take(MaxCachedItems)
                        .Select(item => item.ItemId)
                        .ToArray(),
                };
            }
        }

        public async Task<TrendingRefreshResult> RefreshAsync(
            bool force,
            CancellationToken cancellationToken)
        {
            PluginConfiguration config = _configuration.Current;

            if (!force && !config.TrendingEnabled)
            {
                return new TrendingRefreshResult
                {
                    Configured = false,
                    Reachable = false,
                    Error = "disabled",
                };
            }

            string? url = PluginConfiguration.NormalizeTrendingBaseUrl(config.TrendingUrl);
            string apiKey = _secrets.Read().Key ?? string.Empty;

            if (url is null || apiKey.Length == 0)
            {
                return new TrendingRefreshResult
                {
                    Configured = false,
                    Reachable = false,
                    Error = "configure first",
                };
            }

            string window = PluginConfiguration.IsValidTrendingWindow(config.TrendingWindow)
                ? config.TrendingWindow.Trim().ToLowerInvariant()
                : "day";
            int pages = PluginConfiguration.ClampTrendingPages(config.TrendingPages);
            string hash = PluginConfiguration.TrendingSourceHash(url, window, pages, apiKey);

            await _gate.WaitAsync(cancellationToken);
            try
            {
                TrendingCache? cache;
                lock (_cacheLock)
                {
                    EnsureLoadedLocked();
                    cache = _cache;
                }

                DateTimeOffset now = _time.GetUtcNow();
                bool cacheMatches = cache is not null &&
                    string.Equals(cache.SourceHash, hash, StringComparison.Ordinal);

                if (!force &&
                    cacheMatches &&
                    TrendingCachePolicy.IsFresh(cache!.UpdatedAt, now))
                {
                    return new TrendingRefreshResult
                    {
                        Configured = true,
                        Reachable = true,
                        Candidates = cache.Items.Count,
                        Matched = cache.Items.Count,
                        UpdatedAt = cache.UpdatedAt,
                    };
                }

                SeerrTrendingFetchResult fetched = await _seerrClient.FetchTrendingAsync(
                    url,
                    apiKey,
                    window,
                    pages,
                    cancellationToken);

                if (fetched.Error is not null)
                {
                    _logger.LogWarning(
                        "MediaBar trending: refresh failed ({Error}).",
                        fetched.Error);

                    bool usable = cache is not null &&
                        TrendingCachePolicy.IsUsable(
                            cache.UpdatedAt,
                            now,
                            cache.SourceHash,
                            hash);

                    return new TrendingRefreshResult
                    {
                        Configured = true,
                        Reachable = false,
                        UpdatedAt = usable ? cache!.UpdatedAt : null,
                        Error = fetched.Error,
                    };
                }

                IReadOnlyList<TrendingItem> matched = TrendingMatcher.Match(
                    fetched.Candidates,
                    _lookup,
                    MaxCachedItems);
                var updated = new TrendingCache
                {
                    SourceHash = hash,
                    UpdatedAt = _time.GetUtcNow(),
                    Items = matched.ToList(),
                };

                PreserveLogoAttempts(updated, cache);

                lock (_cacheLock)
                {
                    _cache = updated;
                    PersistLocked(updated);
                }

                int? withLogo = null;
                int logoRequests = 0;
                int logoSkipped = 0;
                int logoFailed = 0;

                if (_logos is not null)
                {
                    Dictionary<string, bool> hasLogo = CountLogos(matched);
                    withLogo = hasLogo.Values.Count(has => has);

                    if (config.TrendingEnabled && config.FetchMissingLogos)
                    {
                        DateTimeOffset attemptAt = _time.GetUtcNow();
                        DateTimeOffset dueBefore = attemptAt.AddDays(-7);
                        var pending = new List<(TrendingItem Item, Guid Id)>();

                        foreach (TrendingItem item in matched)
                        {
                            if (item is null || string.IsNullOrWhiteSpace(item.ItemId))
                            {
                                continue;
                            }

                            if (hasLogo.TryGetValue(item.ItemId, out bool present) && present)
                            {
                                continue;
                            }

                            if (item.LogoAttemptedAt is DateTimeOffset attempted &&
                                attempted > dueBefore &&
                                attempted <= attemptAt)
                            {
                                continue;
                            }

                            if (Guid.TryParse(item.ItemId, out Guid itemId))
                            {
                                pending.Add((item, itemId));
                            }
                        }

                        await Parallel.ForEachAsync(
                            pending,
                            new ParallelOptions
                            {
                                MaxDegreeOfParallelism = 4,
                                CancellationToken = cancellationToken,
                            },
                            async (request, token) =>
                            {
                                try
                                {
                                    LogoRequestOutcome outcome =
                                        await _logos.RequestLogoAsync(request.Id, token)
                                            .ConfigureAwait(false);

                                    switch (outcome)
                                    {
                                        case LogoRequestOutcome.Attempted:
                                            request.Item.LogoAttemptedAt = attemptAt;
                                            Interlocked.Increment(ref logoRequests);
                                            break;
                                        case LogoRequestOutcome.Skipped:
                                            Interlocked.Increment(ref logoSkipped);
                                            break;
                                        default:
                                            Interlocked.Increment(ref logoFailed);
                                            break;
                                    }
                                }
                                catch (OperationCanceledException) when (token.IsCancellationRequested)
                                {
                                    throw;
                                }
                                catch (Exception)
                                {
                                    Interlocked.Increment(ref logoFailed);
                                }
                            }).ConfigureAwait(false);

                        lock (_cacheLock)
                        {
                            PersistLocked(updated);
                        }
                    }
                }

                _logger.LogInformation(
                    "MediaBar trending: {Candidates} candidates, {Matched} matched, {WithLogo} with logo, {Requests} logo requests, {Skipped} skipped, {Failed} failed.",
                    fetched.Candidates.Count,
                    matched.Count,
                    withLogo?.ToString(CultureInfo.InvariantCulture) ?? "n/a",
                    logoRequests,
                    logoSkipped,
                    logoFailed);

                return new TrendingRefreshResult
                {
                    Configured = true,
                    Reachable = true,
                    Candidates = fetched.Candidates.Count,
                    Matched = matched.Count,
                    WithLogo = withLogo,
                    UpdatedAt = updated.UpdatedAt,
                };
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                return new TrendingRefreshResult
                {
                    Configured = true,
                    Reachable = false,
                    Error = "canceled",
                };
            }
            finally
            {
                _gate.Release();
            }
        }

        private Dictionary<string, bool> CountLogos(IReadOnlyList<TrendingItem> items)
        {
            var result = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);

            foreach (TrendingItem item in items)
            {
                if (item is null || string.IsNullOrWhiteSpace(item.ItemId))
                {
                    continue;
                }

                bool hasLogo = false;
                try
                {
                    hasLogo = _logos!.HasLogo(item.ItemId);
                }
                catch (Exception)
                {
                    hasLogo = false;
                }

                result[item.ItemId] = hasLogo;
            }

            return result;
        }

        private static void PreserveLogoAttempts(
            TrendingCache updated,
            TrendingCache? previous)
        {
            if (previous?.Items is null)
            {
                return;
            }

            var dates = new Dictionary<string, DateTimeOffset>(
                StringComparer.OrdinalIgnoreCase);

            foreach (TrendingItem oldItem in previous.Items)
            {
                if (oldItem is null || oldItem.LogoAttemptedAt is null)
                {
                    continue;
                }

                dates[LogoKey(oldItem)] = oldItem.LogoAttemptedAt.Value;
            }

            if (dates.Count == 0)
            {
                return;
            }

            foreach (TrendingItem item in updated.Items)
            {
                if (item is not null &&
                    dates.TryGetValue(LogoKey(item), out DateTimeOffset attemptedAt))
                {
                    item.LogoAttemptedAt = attemptedAt;
                }
            }
        }

        private static string LogoKey(TrendingItem item)
        {
            return (item.MediaType ?? string.Empty) + ":" +
                item.TmdbId.ToString(CultureInfo.InvariantCulture);
        }

        private void EnsureLoadedLocked()
        {
            if (_loaded)
            {
                return;
            }

            _loaded = true;

            try
            {
                _cache = _store.Load();
                if (_cache is not null && _cache.Items is null)
                {
                    _cache.Items = new List<TrendingItem>();
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "MediaBar trending: could not read the cache.");
                _cache = null;
            }
        }

        private void PersistLocked(TrendingCache cache)
        {
            try
            {
                _store.Save(cache);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "MediaBar trending: could not save the cache.");
            }
        }
    }
}
