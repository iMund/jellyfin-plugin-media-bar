using System.Globalization;
using System.Text;
using System.Text.Json;
using Jellyfin.Plugin.MediaBarPlus.Configuration;
using Jellyfin.Plugin.MediaBarPlus.Model;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.MediaBarPlus.Services
{
    public static class TrendingUrlBuilder
    {
        public static string Build(string baseUrl, int page, string window)
        {
            string normalized = PluginConfiguration.NormalizeTrendingBaseUrl(baseUrl)
                ?? throw new ArgumentException("Invalid Seerr base URL.", nameof(baseUrl));

            if (!PluginConfiguration.IsValidTrendingWindow(window))
            {
                throw new ArgumentOutOfRangeException(nameof(window));
            }

            string normalizedWindow = window.Trim().ToLowerInvariant();
            int safePage = Math.Max(1, page);

            return normalized +
                "/api/v1/discover/trending?page=" +
                safePage.ToString(CultureInfo.InvariantCulture) +
                "&mediaType=all&timeWindow=" +
                normalizedWindow;
        }
    }

    public static class SeerrTrendingParser
    {
        public const int MaxBodyLength = 2 * 1024 * 1024;

        public const int MaxCandidates = 200;

        public static SeerrTrendingParseResult Parse(string? body)
        {
            if (string.IsNullOrWhiteSpace(body))
            {
                return new SeerrTrendingParseResult { Error = "not JSON" };
            }

            if (body.Length > MaxBodyLength)
            {
                return new SeerrTrendingParseResult { Error = "response too large" };
            }

            if (body.TrimStart().StartsWith('<'))
            {
                return new SeerrTrendingParseResult { Error = "not JSON" };
            }

            JsonDocument document;
            try
            {
                document = JsonDocument.Parse(body);
            }
            catch (JsonException)
            {
                return new SeerrTrendingParseResult { Error = "not JSON" };
            }

            using (document)
            {
                if (document.RootElement.ValueKind != JsonValueKind.Object ||
                    !document.RootElement.TryGetProperty("results", out JsonElement results) ||
                    results.ValueKind != JsonValueKind.Array)
                {
                    return new SeerrTrendingParseResult { Error = "missing results" };
                }

                int totalPages = 1;
                if (document.RootElement.TryGetProperty("totalPages", out JsonElement totalPagesElement) &&
                    totalPagesElement.ValueKind == JsonValueKind.Number &&
                    totalPagesElement.TryGetInt32(out int parsedTotalPages) &&
                    parsedTotalPages > 0)
                {
                    totalPages = parsedTotalPages;
                }

                var candidates = new List<TrendingCandidate>();
                var seen = new HashSet<string>(StringComparer.Ordinal);

                foreach (JsonElement result in results.EnumerateArray())
                {
                    if (candidates.Count >= MaxCandidates)
                    {
                        break;
                    }

                    if (result.ValueKind != JsonValueKind.Object ||
                        !result.TryGetProperty("mediaType", out JsonElement mediaTypeElement) ||
                        mediaTypeElement.ValueKind != JsonValueKind.String)
                    {
                        continue;
                    }

                    string mediaType =
                        (mediaTypeElement.GetString() ?? string.Empty).Trim().ToLowerInvariant();
                    if (mediaType != "movie" && mediaType != "tv")
                    {
                        continue;
                    }

                    if (!result.TryGetProperty("id", out JsonElement idElement) ||
                        idElement.ValueKind != JsonValueKind.Number ||
                        !idElement.TryGetInt32(out int tmdbId) ||
                        tmdbId <= 0)
                    {
                        continue;
                    }

                    if (!seen.Add(mediaType + ":" + tmdbId.ToString(CultureInfo.InvariantCulture)))
                    {
                        continue;
                    }

                    candidates.Add(new TrendingCandidate
                    {
                        MediaType = mediaType,
                        TmdbId = tmdbId,
                    });
                }

                return new SeerrTrendingParseResult
                {
                    Candidates = candidates,
                    TotalPages = totalPages,
                };
            }
        }
    }

    public interface ISeerrClient
    {
        Task<SeerrTrendingFetchResult> FetchTrendingAsync(
            string baseUrl,
            string apiKey,
            string window,
            int pages,
            CancellationToken cancellationToken);
    }

    public sealed class SeerrClient : ISeerrClient
    {
        private const int MaxResponseBytes = 2 * 1024 * 1024;

        private static readonly TimeSpan PageTimeout = TimeSpan.FromSeconds(5);

        private readonly IHttpClientFactory _httpClientFactory;
        private readonly ILogger<SeerrClient> _logger;

        public SeerrClient(
            IHttpClientFactory httpClientFactory,
            ILogger<SeerrClient> logger)
        {
            _httpClientFactory = httpClientFactory;
            _logger = logger;
        }

        public async Task<SeerrTrendingFetchResult> FetchTrendingAsync(
            string baseUrl,
            string apiKey,
            string window,
            int pages,
            CancellationToken cancellationToken)
        {
            string? normalized = PluginConfiguration.NormalizeTrendingBaseUrl(baseUrl);
            if (normalized is null)
            {
                return new SeerrTrendingFetchResult { Error = "invalid URL" };
            }

            if (string.IsNullOrWhiteSpace(apiKey))
            {
                return new SeerrTrendingFetchResult { Error = "missing API key" };
            }

            if (apiKey.Any(char.IsControl))
            {
                return new SeerrTrendingFetchResult { Error = "invalid API key" };
            }

            if (!PluginConfiguration.IsValidTrendingWindow(window))
            {
                window = "day";
            }

            int pageCount = PluginConfiguration.ClampTrendingPages(pages);
            var fetched = new List<TrendingCandidate>();

            using HttpClient client = _httpClientFactory.CreateClient("MediaBarSeerr");

            for (int page = 1; page <= pageCount; page++)
            {
                using var request = new HttpRequestMessage(
                    HttpMethod.Get,
                    TrendingUrlBuilder.Build(normalized, page, window));
                request.Headers.TryAddWithoutValidation("X-Api-Key", apiKey);
                request.Headers.TryAddWithoutValidation("Accept", "application/json");
                request.Headers.TryAddWithoutValidation(
                    "User-Agent",
                    "MediaBar/" + (typeof(SeerrClient).Assembly.GetName().Version?.ToString() ?? "3"));

                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                timeout.CancelAfter(PageTimeout);

                HttpResponseMessage response;

                try
                {
                    response = await client.SendAsync(
                        request,
                        HttpCompletionOption.ResponseHeadersRead,
                        timeout.Token);
                }
                catch (OperationCanceledException)
                {
                    return FailPage(
                        fetched,
                        page,
                        cancellationToken.IsCancellationRequested ? "canceled" : "timeout");
                }
                catch (HttpRequestException)
                {
                    return FailPage(fetched, page, "unreachable");
                }

                using (response)
                {
                    if (response.Content.Headers.ContentLength is long contentLength &&
                        contentLength > MaxResponseBytes)
                    {
                        return FailPage(fetched, page, "response too large");
                    }

                    if (!response.IsSuccessStatusCode)
                    {
                        string error = "HTTP " +
                            ((int)response.StatusCode).ToString(CultureInfo.InvariantCulture);
                        return FailPage(fetched, page, error);
                    }

                    string? body;
                    try
                    {
                        body = await ReadBodyAsync(response.Content, timeout.Token);
                    }
                    catch (OperationCanceledException)
                    {
                        return FailPage(
                            fetched,
                            page,
                            cancellationToken.IsCancellationRequested ? "canceled" : "timeout");
                    }
                    catch (HttpRequestException)
                    {
                        return FailPage(fetched, page, "unreachable");
                    }
                    catch (IOException)
                    {
                        return FailPage(fetched, page, "unreachable");
                    }

                    if (body is null)
                    {
                        return FailPage(fetched, page, "response too large");
                    }

                    SeerrTrendingParseResult parsed = SeerrTrendingParser.Parse(body);
                    if (parsed.Error is not null)
                    {
                        return FailPage(fetched, page, parsed.Error);
                    }

                    fetched.AddRange(parsed.Candidates);

                    if (page >= parsed.TotalPages)
                    {
                        break;
                    }
                }
            }

            return new SeerrTrendingFetchResult { Candidates = Deduplicate(fetched) };
        }

        private static async Task<string?> ReadBodyAsync(
            HttpContent content,
            CancellationToken cancellationToken)
        {
            using Stream stream = await content.ReadAsStreamAsync(cancellationToken);
            using var buffer = new MemoryStream();
            byte[] chunk = new byte[8192];
            int read;

            while ((read = await stream.ReadAsync(chunk, cancellationToken)) > 0)
            {
                if (buffer.Length + read > MaxResponseBytes)
                {
                    return null;
                }

                buffer.Write(chunk, 0, read);
            }

            return Encoding.UTF8.GetString(buffer.ToArray());
        }

        private SeerrTrendingFetchResult FailPage(
            List<TrendingCandidate> fetched,
            int page,
            string error)
        {
            if (fetched.Count > 0)
            {
                _logger.LogWarning(
                    "MediaBar trending: page {Page} failed ({Error}); using the previous pages.",
                    page,
                    error);
                return new SeerrTrendingFetchResult { Candidates = Deduplicate(fetched) };
            }

            return new SeerrTrendingFetchResult { Error = error };
        }

        private static IReadOnlyList<TrendingCandidate> Deduplicate(
            IEnumerable<TrendingCandidate> candidates)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var unique = new List<TrendingCandidate>();

            foreach (TrendingCandidate candidate in candidates)
            {
                if (seen.Add(candidate.MediaType + ":" +
                    candidate.TmdbId.ToString(CultureInfo.InvariantCulture)))
                {
                    unique.Add(candidate);
                }
            }

            return unique;
        }
    }

    public interface ITrendingLibraryLookup
    {
        string? FindItemId(TrendingCandidate candidate);

        TrendingResolution Resolve(TrendingItem cached, Guid userId);
    }

    public static class TrendingMatcher
    {
        public static IReadOnlyList<TrendingItem> Match(
            IEnumerable<TrendingCandidate> candidates,
            ITrendingLibraryLookup lookup,
            int limit)
        {
            var matched = new List<TrendingItem>();
            if (candidates is null || lookup is null)
            {
                return matched;
            }

            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (TrendingCandidate candidate in candidates)
            {
                if (candidate is null)
                {
                    continue;
                }

                string? itemId = lookup.FindItemId(candidate);
                if (string.IsNullOrWhiteSpace(itemId) || !seen.Add(itemId))
                {
                    continue;
                }

                matched.Add(new TrendingItem
                {
                    MediaType = candidate.MediaType,
                    TmdbId = candidate.TmdbId,
                    ItemId = itemId,
                });

                if (limit > 0 && matched.Count >= limit)
                {
                    break;
                }
            }

            return matched;
        }
    }

    public static class TrendingCachePolicy
    {
        public static readonly TimeSpan FreshFor = TimeSpan.FromHours(2);

        public static readonly TimeSpan UsableFor = TimeSpan.FromHours(24);

        public static bool IsFresh(DateTimeOffset updatedAt, DateTimeOffset now)
        {
            return updatedAt != default &&
                updatedAt <= now &&
                now - updatedAt < FreshFor;
        }

        public static bool IsUsable(
            DateTimeOffset updatedAt,
            DateTimeOffset now,
            string? cachedHash,
            string? currentHash)
        {
            return updatedAt != default &&
                updatedAt <= now &&
                !string.IsNullOrEmpty(cachedHash) &&
                string.Equals(cachedHash, currentHash, StringComparison.Ordinal) &&
                now - updatedAt < UsableFor;
        }
    }
}
