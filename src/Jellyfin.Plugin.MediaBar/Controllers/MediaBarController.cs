using System.Reflection;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Jellyfin.Plugin.MediaBarPlus.Configuration;
using Jellyfin.Plugin.MediaBarPlus.Model;
using Jellyfin.Plugin.MediaBarPlus.Services;
using MediaBrowser.Common.Api;
using MediaBrowser.Common.Plugins;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.MediaBarPlus.Controllers
{
    [Route("MediaBarPlus")]
    public class MediaBarController : ControllerBase
    {
        private readonly ITrendingService? _trendingService;
        private readonly IPluginManager? _pluginManager;
        private readonly ILogger<MediaBarPlugin>? _logger;
        private readonly ISeerrApiKeyStore? _secrets;

        public MediaBarController(
            ITrendingService? trendingService = null,
            IPluginManager? pluginManager = null,
            ILogger<MediaBarPlugin>? logger = null,
            ISeerrApiKeyStore? secrets = null)
        {
            _trendingService = trendingService;
            _pluginManager = pluginManager;
            _logger = logger;
            _secrets = secrets;
        }

        [HttpGet("{file}")]
        public ActionResult GetFile([FromRoute] string file)
        {
            if (file != "slideshowpure.js" && file != "slideshowpure.css")
            {
                return NotFound();
            }

            Stream? fileStream = Assembly.GetExecutingAssembly().GetManifestResourceStream("Jellyfin.Plugin.MediaBarPlus.Inject." + file);

            if (fileStream == null)
            {
                return NotFound();
            }

            using StreamReader streamReader = new StreamReader(fileStream);
            string fileContents = streamReader.ReadToEnd();

            string contentType = "text/plain";

            if (Path.GetExtension(file) == ".js")
            {
                contentType = "text/javascript";
            }
            else if (Path.GetExtension(file) == ".css")
            {
                contentType = "text/css";
            }
            else if (Path.GetExtension(file) == ".html")
            {
                contentType = "text/html";
            }

            string etag = "\"" + Convert.ToHexString(
                SHA256.HashData(Encoding.UTF8.GetBytes(fileContents))) + "\"";

            Response.Headers.ETag = etag;
            Response.Headers.CacheControl = "public, max-age=31536000, immutable";

            if (Request.Headers.IfNoneMatch.Any(value => IfNoneMatchMatches(value, etag)))
            {
                return StatusCode(304);
            }

            return Content(fileContents, contentType);
        }

        [Authorize]
        [HttpGet("WebConfig")]
        public ActionResult<WebConfig> GetWebConfig()
        {
            MediaBarPlugin.WarnIfOriginalInstalled(_pluginManager, _logger);

            return Ok(MediaBarPlugin.GetConfiguration().WebConfig);
        }

        [Authorize]
        [HttpGet("Trending")]
        public ActionResult<TrendingResponse> GetTrending()
        {
            if (_trendingService is null)
            {
                return StatusCode(StatusCodes.Status503ServiceUnavailable);
            }

            if (CurrentUserId() is not Guid userId)
            {
                return Unauthorized();
            }

            Response.Headers.CacheControl = "no-store";
            return Ok(_trendingService.GetCurrent(userId));
        }

        [Authorize(Policy = Policies.RequiresElevation)]
        [HttpPost("Trending/Refresh")]
        public async Task<ActionResult<TrendingRefreshResult>> RefreshTrending(
            CancellationToken cancellationToken)
        {
            if (_trendingService is null)
            {
                return StatusCode(StatusCodes.Status503ServiceUnavailable);
            }

            return Ok(await _trendingService.RefreshAsync(true, cancellationToken));
        }

        [Authorize(Policy = Policies.RequiresElevation)]
        [HttpGet("Secrets")]
        public ActionResult<SeerrSecretsResponse> GetSecrets()
        {
            Response.Headers.CacheControl = "no-store";

            if (_secrets is null)
            {
                return StatusCode(StatusCodes.Status503ServiceUnavailable);
            }

            return Ok(new SeerrSecretsResponse
            {
                HasSeerrApiKey = _secrets.Read().HasKey,
            });
        }

        [Authorize(Policy = Policies.RequiresElevation)]
        [HttpPost("Secrets")]
        public ActionResult<SeerrSecretsResponse> SetSecrets([FromBody] SeerrSecretsRequest? request)
        {
            Response.Headers.CacheControl = "no-store";

            if (_secrets is null)
            {
                return StatusCode(StatusCodes.Status503ServiceUnavailable);
            }

            if (request is null)
            {
                return BadRequest(new SeerrSecretsError { Error = "Invalid request." });
            }

            if (request.ClearSeerrApiKey && !string.IsNullOrWhiteSpace(request.SeerrApiKey))
            {
                return BadRequest(new SeerrSecretsError { Error = "Invalid request." });
            }

            if (request.ClearSeerrApiKey)
            {
                MediaBarPlugin? plugin = MediaBarPlugin.Instance;
                if (plugin is null)
                {
                    return StatusCode(
                        StatusCodes.Status500InternalServerError,
                        new SeerrSecretsError { Error = "Could not remove the API key." });
                }

                if (!plugin.DiscardLegacySeerrApiKey())
                {
                    return StatusCode(
                        StatusCodes.Status500InternalServerError,
                        new SeerrSecretsError { Error = "Could not remove the API key." });
                }

                try
                {
                    _secrets.Clear();
                }
                catch (IOException)
                {
                    return StatusCode(
                        StatusCodes.Status500InternalServerError,
                        new SeerrSecretsError { Error = "Could not remove the API key." });
                }
                catch (UnauthorizedAccessException)
                {
                    return StatusCode(
                        StatusCodes.Status500InternalServerError,
                        new SeerrSecretsError { Error = "Could not remove the API key." });
                }

                return Ok(new SeerrSecretsResponse { HasSeerrApiKey = false });
            }

            string key = request.SeerrApiKey ?? string.Empty;
            if (string.IsNullOrWhiteSpace(key))
            {
                return Ok(new SeerrSecretsResponse
                {
                    HasSeerrApiKey = _secrets.Read().HasKey,
                });
            }

            try
            {
                _secrets.SetKey(key);
            }
            catch (ArgumentException ex)
            {
                return BadRequest(new SeerrSecretsError { Error = ex.Message });
            }
            catch (IOException)
            {
                return StatusCode(
                    StatusCodes.Status500InternalServerError,
                    new SeerrSecretsError { Error = "Could not save the API key." });
            }
            catch (UnauthorizedAccessException)
            {
                return StatusCode(
                    StatusCodes.Status500InternalServerError,
                    new SeerrSecretsError { Error = "Could not save the API key." });
            }

            MediaBarPlugin? current = MediaBarPlugin.Instance;
            if (current is null || !current.DiscardLegacySeerrApiKey())
            {
                return StatusCode(
                    StatusCodes.Status500InternalServerError,
                    new SeerrSecretsError { Error = "The API key was saved, but the old file was not cleaned." });
            }

            return Ok(new SeerrSecretsResponse
            {
                HasSeerrApiKey = _secrets.Read().HasKey,
            });
        }

        private Guid? CurrentUserId()
        {
            string? raw = User?.FindFirst("Jellyfin-UserId")?.Value
                ?? User?.FindFirst(ClaimTypes.NameIdentifier)?.Value;

            return ParseUserId(raw);
        }

        public static Guid? ParseUserId(string? raw)
        {
            return Guid.TryParse(raw, out Guid userId) && userId != Guid.Empty
                ? userId
                : null;
        }

        public static bool IfNoneMatchMatches(string? header, string etag)
        {
            if (string.IsNullOrWhiteSpace(header) || string.IsNullOrWhiteSpace(etag))
            {
                return false;
            }

            ReadOnlySpan<char> value = header.AsSpan();
            int start = 0;
            bool quoted = false;

            for (int index = 0; index <= value.Length; index++)
            {
                char current = index < value.Length ? value[index] : ',';
                if (current == '"')
                {
                    quoted = !quoted;
                }
                else if (current == ',' && !quoted)
                {
                    if (MatchesTag(value[start..index], etag))
                    {
                        return true;
                    }

                    start = index + 1;
                }
            }

            return false;
        }

        private static bool MatchesTag(ReadOnlySpan<char> candidate, string etag)
        {
            candidate = candidate.Trim();

            if (candidate.SequenceEqual("*"))
            {
                return true;
            }

            if (candidate.StartsWith("W/", StringComparison.OrdinalIgnoreCase))
            {
                candidate = candidate[2..].TrimStart();
            }

            return candidate.SequenceEqual(etag.AsSpan());
        }
    }
}
