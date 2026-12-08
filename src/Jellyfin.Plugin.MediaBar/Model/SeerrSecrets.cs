using System.Text.Json.Serialization;

namespace Jellyfin.Plugin.MediaBarPlus.Model
{
    public sealed class SeerrSecretsRequest
    {
        [JsonPropertyName("seerrApiKey")]
        public string? SeerrApiKey { get; set; }

        [JsonPropertyName("clearSeerrApiKey")]
        public bool ClearSeerrApiKey { get; set; }
    }

    public sealed class SeerrSecretsResponse
    {
        [JsonPropertyName("hasSeerrApiKey")]
        public bool HasSeerrApiKey { get; set; }
    }

    public sealed class SeerrSecretsError
    {
        [JsonPropertyName("error")]
        public string Error { get; set; } = string.Empty;
    }
}
