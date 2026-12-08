using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Xml.Serialization;
using MediaBrowser.Model.Plugins;

namespace Jellyfin.Plugin.MediaBarPlus.Configuration
{
    public enum MediaBarState
    {
        Disabled,
        Enabled,
    }
    
    public class PluginConfiguration : BasePluginConfiguration
    {
        public const string EmbeddedVersion = "embedded";

        public MediaBarState Enabled { get; set; } = MediaBarState.Enabled;

        public string VersionString { get; set; } = EmbeddedVersion;

        public bool AllowUnpinnedRefs { get; set; } = false;

        public static bool UsesEmbeddedAssets(string? version, bool allowUnpinnedRefs)
        {
            version = version?.Trim();

            if (string.IsNullOrWhiteSpace(version) ||
                string.Equals(version, EmbeddedVersion, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            // main/latest predate the embedded assets; configs that saved them meant
            // "newest", which is the embedded copy unless the admin opts back in
            return !allowUnpinnedRefs &&
                   (string.Equals(version, "main", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(version, "latest", StringComparison.OrdinalIgnoreCase));
        }

        internal static bool IsSafeVersionRef(string? version)
        {
            if (string.IsNullOrWhiteSpace(version))
            {
                return false;
            }

            version = version.Trim();

            if (version.Length > 100 ||
                version.Contains("..", StringComparison.Ordinal) ||
                version.StartsWith('/') ||
                version.EndsWith('/') ||
                version.Contains("//", StringComparison.Ordinal))
            {
                return false;
            }

            foreach (string segment in version.Split('/'))
            {
                if (segment.Length == 0 || !char.IsAsciiLetterOrDigit(segment[0]))
                {
                    return false;
                }

                foreach (char character in segment)
                {
                    if (!char.IsAsciiLetterOrDigit(character) &&
                        character != '.' &&
                        character != '_' &&
                        character != '-')
                    {
                        return false;
                    }
                }

                if (segment.EndsWith(".lock", StringComparison.Ordinal))
                {
                    return false;
                }
            }

            return true;
        }

        public bool UseAvatarsFile { get; set; } = true;

        public string AvatarsPlaylist { get; set; } = string.Empty;

        public bool TrendingEnabled { get; set; } = false;

        public bool FetchMissingLogos { get; set; } = true;

        public string TrendingUrl { get; set; } = string.Empty;

        public string TrendingApiKey { get; set; } = string.Empty;

        public string TrendingWindow { get; set; } = "day";

        public int TrendingPages { get; set; } = 3;

        public static string? NormalizeTrendingBaseUrl(string? url)
        {
            if (string.IsNullOrWhiteSpace(url))
            {
                return null;
            }

            url = url.Trim();

            if (url.Contains('%', StringComparison.Ordinal))
            {
                return null;
            }

            if (url.Contains("/../", StringComparison.Ordinal) ||
                url.EndsWith("/..", StringComparison.Ordinal) ||
                !Uri.TryCreate(url, UriKind.Absolute, out Uri? uri))
            {
                return null;
            }

            if (!string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.Ordinal) &&
                !string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.Ordinal))
            {
                return null;
            }

            if (uri.UserInfo.Length > 0 ||
                uri.Query.Length > 0 ||
                uri.Fragment.Length > 0 ||
                string.IsNullOrEmpty(uri.Host))
            {
                return null;
            }

            if (uri.AbsolutePath.Contains('%', StringComparison.Ordinal))
            {
                return null;
            }

            string path = Uri.UnescapeDataString(uri.AbsolutePath);
            if (path.Contains("//", StringComparison.Ordinal))
            {
                return null;
            }

            foreach (string segment in path.Split('/', StringSplitOptions.RemoveEmptyEntries))
            {
                if (segment == "..")
                {
                    return null;
                }
            }

            path = path.TrimEnd('/');
            if (path.EndsWith("/api/v1", StringComparison.OrdinalIgnoreCase))
            {
                path = path[..^"/api/v1".Length];
            }

            path = path.TrimEnd('/');
            return $"{uri.Scheme}://{uri.Authority}{path}";
        }

        public static bool IsValidTrendingWindow(string? window)
        {
            return window?.Trim().ToLowerInvariant() is "day" or "week";
        }

        public static int ClampTrendingPages(int pages)
        {
            return Math.Clamp(pages, 1, 5);
        }

        public static string TrendingSourceHash(
            string? url,
            string? window,
            int pages,
            string? apiKey)
        {
            string normalizedUrl = NormalizeTrendingBaseUrl(url) ?? string.Empty;
            string normalizedWindow = IsValidTrendingWindow(window)
                ? window!.Trim().ToLowerInvariant()
                : "day";
            string payload =
                normalizedUrl + "|" +
                normalizedWindow + "|" +
                ClampTrendingPages(pages).ToString(CultureInfo.InvariantCulture) + "|" +
                (apiKey ?? string.Empty).Trim();

            return Convert.ToHexString(
                SHA256.HashData(Encoding.UTF8.GetBytes(payload))).ToLowerInvariant();
        }

        public WebConfig WebConfig { get; set; } = new WebConfig();

        public PluginConfiguration WithoutSecrets()
        {
            var clone = (PluginConfiguration)MemberwiseClone();
            clone.TrendingApiKey = string.Empty;
            return clone;
        }
    }

    public class WebConfig
    {
        [XmlIgnore]
        public bool OriginalMediaBarInstalled { get; set; }

        public ImageSvgs ImageSvgs { get; set; } = new ImageSvgs();
        
        public int ShuffleInterval { get; set; } = -1;
        
        public int RetryInterval { get; set; } = -1;
        
        public int MinSwipeDistance { get; set; } = -1;
        
        public int LoadingCheckInterval { get; set; } = -1;
        
        public int MaxPlotLength { get; set; } = -1;

        public int MaxMovies { get; set; } = -1;
        
        public int MaxTvShows { get; set; } = -1;

        public int MaxItems { get; set; } = -1;

        public int PreloadCount { get; set; } = -1;
        
        public int FadeTransitionDuration { get; set; } = -1;

        public bool SlideAnimationEnabled { get; set; } = true;
        
        public bool SyncPageBackdrop { get; set; } = false;

        public bool EnableTrailers { get; set; } = true;

        private static string NormalizeLayout(string? value)
        {
            string normalized = value?.Trim().ToLowerInvariant() ?? string.Empty;
            return normalized is "classic" or "marquee" or "plate" ? normalized : "marquee";
        }

        private string _layoutDesktop = "marquee";

        public string LayoutDesktop
        {
            get => _layoutDesktop;
            set => _layoutDesktop = NormalizeLayout(value);
        }

        private string _layoutMobile = "marquee";

        public string LayoutMobile
        {
            get => _layoutMobile;
            set => _layoutMobile = NormalizeLayout(value);
        }

        public bool AllowUserLayout { get; set; } = true;
    }

    public class ImageSvgs
    {
        public string? ImdbLogo { get; set; } = null;

        public string? TomatoLogo { get; set; } = null;

        public string? FreshTomato { get; set; } = null;
        
        public string? RottenTomato { get; set; } = null;
    }
}