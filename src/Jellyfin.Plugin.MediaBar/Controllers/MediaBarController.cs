using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using Jellyfin.Extensions;
using Jellyfin.Plugin.MediaBar.Configuration;
using Jellyfin.Plugin.MediaBar.Helpers;
using Jellyfin.Plugin.MediaBar.Model;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Playlists;
using Microsoft.AspNetCore.Mvc;
using MediaBrowser.Controller.Entities.TV;

namespace Jellyfin.Plugin.MediaBar.Controllers
{
    [Route("[controller]")]
    public class MediaBarController : ControllerBase
    {
        [HttpGet("{file}")]
        public ActionResult GetFile([FromRoute] string file)
        {
            if (file != "slideshowpure.js" && file != "slideshowpure.css")
            {
                return NotFound();
            }

            Stream? fileStream = Assembly.GetExecutingAssembly().GetManifestResourceStream("Jellyfin.Plugin.MediaBar.Inject." + file);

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

            if (Request.Headers.IfNoneMatch.Any(value => value == etag))
            {
                return StatusCode(304);
            }

            return Content(fileContents, contentType);
        }

        [HttpPost("Avatar/List")]
        public ActionResult GetAvatarsList([FromBody] PatchRequestPayload payload)
        {
            string? content = TransformationPatches.AvatarsList(payload);

            if (content == null)
            {
                return NotFound();
            }
            
            return Content(content, "text/plain");
        }

        [HttpGet("WebConfig")]
        public ActionResult<WebConfig> GetWebConfig()
        {
            return Ok(MediaBarPlugin.Instance.Configuration.WebConfig);
        }
    }
}