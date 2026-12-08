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
            ILogger<TrendingService> logger)
        {
            _configuration = configuration;
            _seerrClient = seerrClient;
            _lookup = lookup;
            _store = store;
            _secrets = secrets;
            _logger = logger;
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
                        DateTimeOffset.UtcNow,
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
                        cacheItem = resolution.Item;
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

                DateTimeOffset now = DateTimeOffset.UtcNow;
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
                    UpdatedAt = DateTimeOffset.UtcNow,
                    Items = matched.ToList(),
                };

                lock (_cacheLock)
                {
                    _cache = updated;
                    PersistLocked(updated);
                }

                _logger.LogInformation(
                    "MediaBar trending: {Candidates} candidates, {Matched} matched.",
                    fetched.Candidates.Count,
                    matched.Count);

                return new TrendingRefreshResult
                {
                    Configured = true,
                    Reachable = true,
                    Candidates = fetched.Candidates.Count,
                    Matched = matched.Count,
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
