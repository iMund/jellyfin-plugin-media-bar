using System.Text.Json.Serialization;

namespace Jellyfin.Plugin.MediaBarPlus.Model
{
    /// <summary>
    /// One title returned by the Seerr trending endpoint.
    /// </summary>
    public sealed class TrendingCandidate
    {
        [JsonPropertyName("mediaType")]
        public string MediaType { get; set; } = string.Empty;

        [JsonPropertyName("tmdbId")]
        public int TmdbId { get; set; }
    }

    /// <summary>
    /// One trending title matched to a real library item.
    /// </summary>
    public sealed class TrendingItem
    {
        [JsonPropertyName("mediaType")]
        public string MediaType { get; set; } = string.Empty;

        [JsonPropertyName("tmdbId")]
        public int TmdbId { get; set; }

        [JsonPropertyName("itemId")]
        public string ItemId { get; set; } = string.Empty;

        [JsonPropertyName("logoAttemptedAt")]
        public DateTimeOffset? LogoAttemptedAt { get; set; }
    }

    public enum TrendingVisibility
    {
        Visible,
        Hidden,
        Missing,
    }

    /// <summary>
    /// Outcome of revalidating one cached title for a specific user.
    /// Hidden items stay in the server cache; they just do not reach this user.
    /// </summary>
    public sealed class TrendingResolution
    {
        public TrendingVisibility Visibility { get; set; }

        public TrendingItem? Item { get; set; }

        public bool ItemIdChanged { get; set; }

        public static TrendingResolution VisibleItem(
            TrendingItem item,
            bool itemIdChanged = false)
        {
            return new TrendingResolution
            {
                Visibility = TrendingVisibility.Visible,
                Item = item,
                ItemIdChanged = itemIdChanged,
            };
        }

        public static TrendingResolution HiddenItem()
        {
            return new TrendingResolution { Visibility = TrendingVisibility.Hidden };
        }

        public static TrendingResolution MissingItem()
        {
            return new TrendingResolution { Visibility = TrendingVisibility.Missing };
        }
    }

    /// <summary>
    /// On-disk cache. Contains no URL, key or response body.
    /// </summary>
    public sealed class TrendingCache
    {
        [JsonPropertyName("sourceHash")]
        public string SourceHash { get; set; } = string.Empty;

        [JsonPropertyName("updatedAt")]
        public DateTimeOffset UpdatedAt { get; set; }

        [JsonPropertyName("items")]
        public List<TrendingItem> Items { get; set; } = new List<TrendingItem>();
    }

    /// <summary>
    /// What the bar receives. Never carries the Seerr address or key.
    /// </summary>
    public sealed class TrendingResponse
    {
        [JsonPropertyName("enabled")]
        public bool Enabled { get; set; }

        [JsonPropertyName("updatedAt")]
        public DateTimeOffset? UpdatedAt { get; set; }

        [JsonPropertyName("items")]
        public IReadOnlyList<string> Items { get; set; } = Array.Empty<string>();
    }

    /// <summary>
    /// Parsed outcome of one Seerr response page.
    /// </summary>
    public sealed class SeerrTrendingParseResult
    {
        public IReadOnlyList<TrendingCandidate> Candidates { get; set; } =
            Array.Empty<TrendingCandidate>();

        public int TotalPages { get; set; } = 1;

        public string? Error { get; set; }
    }

    /// <summary>
    /// Outcome of fetching every requested Seerr page.
    /// </summary>
    public sealed class SeerrTrendingFetchResult
    {
        public IReadOnlyList<TrendingCandidate> Candidates { get; set; } =
            Array.Empty<TrendingCandidate>();

        public string? Error { get; set; }
    }

    /// <summary>
    /// Result of a manual or scheduled refresh.
    /// </summary>
    public sealed class TrendingRefreshResult
    {
        [JsonPropertyName("configured")]
        public bool Configured { get; set; }

        [JsonPropertyName("reachable")]
        public bool Reachable { get; set; }

        [JsonPropertyName("candidates")]
        public int Candidates { get; set; }

        [JsonPropertyName("matched")]
        public int Matched { get; set; }

        [JsonPropertyName("withLogo")]
        public int? WithLogo { get; set; }

        [JsonPropertyName("updatedAt")]
        public DateTimeOffset? UpdatedAt { get; set; }

        [JsonPropertyName("error")]
        public string? Error { get; set; }
    }
}
