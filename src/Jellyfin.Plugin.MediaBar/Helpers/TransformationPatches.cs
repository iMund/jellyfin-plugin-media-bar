using System.Net;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Jellyfin.Extensions;
using Jellyfin.Plugin.MediaBarPlus.Attributes;
using Jellyfin.Plugin.MediaBarPlus.Configuration;
using Jellyfin.Plugin.MediaBarPlus.JellyfinVersionSpecific;
using Jellyfin.Plugin.MediaBarPlus.Model;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Playlists;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.MediaBarPlus.Helpers
{
    public static class TransformationPatches
    {
        public static string AvatarsList(PatchRequestPayload payload)
        {
            IPlaylistManager playlistManager = MediaBarPlugin.Instance.ServiceProvider.GetRequiredService<IPlaylistManager>();
            IUserManager userManager = MediaBarPlugin.Instance.ServiceProvider.GetRequiredService<IUserManager>();

            return AvatarsList(payload, playlistManager, userManager) ?? "";
        }
        
        private static string? AvatarsList(PatchRequestPayload payload, IPlaylistManager playlistManager, IUserManager userManager)
        {
            PluginConfiguration config = MediaBarPlugin.GetConfiguration();
            if (config.UseAvatarsFile)
            {
                return payload.Contents;
            }
            
            IEnumerable<Guid> allUserIds = userManager.GetAllUserIds();

            Playlist? playlist = null;
            Guid? userIdToUse = null;

            foreach (Guid userId in allUserIds)
            {
                playlist = playlistManager.GetPlaylists(userId)
                    .FirstOrDefault(x => x.Name == config.AvatarsPlaylist);

                if (playlist != null)
                {
                    userIdToUse = userId;
                    break;
                }
            }

            if (playlist == null || userIdToUse == null)
            {
                return payload.Contents;
            }

            IEnumerable<Tuple<LinkedChild, BaseItem>> itemsRaw = playlist.GetManageableItems()
                .Where(i => i.Item2.IsVisible(userManager.GetUserById(userIdToUse.Value)));

            StringWriter stringWriter = new StringWriter();

            stringWriter.WriteLine(config.AvatarsPlaylist);
                
            List<Guid> idsWritten = new List<Guid>();
                
            foreach (Tuple<LinkedChild, BaseItem> item in itemsRaw)
            {
                BaseItem itemToUse = item.Item2;
                if (item.Item2 is Episode episode)
                {
                    itemToUse = episode.Series;
                }

                if (!idsWritten.Contains(itemToUse.Id))
                {
                    idsWritten.Add(itemToUse.Id);
                }
            }

            idsWritten.Shuffle();

            foreach (Guid id in idsWritten)
            {
                // For some reason the JF api doesn't treat GUIDs correctly
                stringWriter.WriteLine(id.ToString().Replace("-", ""));
            }
            
            return stringWriter.ToString();
        }
        
        public static string IndexHtml(PatchRequestPayload payload)
        {
            PluginConfiguration config = MediaBarPlugin.GetConfiguration();
            
            Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream($"{typeof(MediaBarPlugin).Namespace}.Inject.index.html")!;
            using TextReader reader = new StreamReader(stream);

            string template = reader.ReadToEnd();
            string jellyfinVersion = JellyfinVersionAttribute.GetVersion() ?? "12.0.0";

            if (jellyfinVersion.StartsWith("12.", StringComparison.Ordinal) &&
                !PluginConfiguration.UsesEmbeddedAssets(config.VersionString, config.AllowUnpinnedRefs))
            {
                LogWarning("Media Bar: the configured CDN version is ignored on Jellyfin 12; using the embedded assets.");
            }
            else if (!jellyfinVersion.StartsWith("12.", StringComparison.Ordinal) &&
                     !PluginConfiguration.UsesEmbeddedAssets(config.VersionString, config.AllowUnpinnedRefs) &&
                     !PluginConfiguration.IsSafeVersionRef(config.VersionString))
            {
                LogWarning("Media Bar: the configured CDN version is invalid; using the embedded assets.");
            }

            string assetBaseUrl = ResolveAssetBaseUrl(config, jellyfinVersion);
            string assetVersion =
                Assembly.GetExecutingAssembly().GetName().Version?.ToString() ?? "0.0.0.0";

            return BuildIndexHtml(
                payload.Contents ?? string.Empty,
                template,
                config,
                assetBaseUrl,
                assetVersion);
        }

        public static string BuildIndexHtml(
            string contents,
            string template,
            PluginConfiguration config,
            string assetBaseUrl,
            string assetVersion)
        {
            string safeAssetBaseUrl = WebUtility.HtmlEncode(assetBaseUrl) ?? string.Empty;
            string safeAssetVersion = WebUtility.HtmlEncode(assetVersion) ?? string.Empty;

            string html = template
                .Replace("{{AssetBaseUrl}}", safeAssetBaseUrl)
                .Replace("{{AssetVersion}}", safeAssetVersion);

            // The stylesheet changes the home layout; only load it when the bar can appear.
            // The script is always loaded so the configuration page keeps working while disabled.
            string cssLink = config.Enabled == MediaBarState.Enabled
                ? $"<link rel=\"stylesheet\" href=\"{safeAssetBaseUrl}/slideshowpure.css?v={safeAssetVersion}\" />"
                : string.Empty;
            html = html.Replace("{{CssLink}}", cssLink);

            WebConfig web = config.WebConfig ?? new WebConfig();
            JsonObject webConfig = JsonSerializer
                .SerializeToNode(web)!
                .AsObject();

            // The browser keeps a saved layout per device. When the admin turns
            // user choice off, the lock makes the injected default win without
            // deleting the saved choice.
            if (!web.AllowUserLayout)
            {
                webConfig["lock"] = new JsonArray("layout");
            }

            webConfig["Enabled"] = config.Enabled.ToString();
            html = html.Replace("{{WebConfigJson}}", webConfig.ToJsonString());

            int headEnd = contents.IndexOf("</head>", StringComparison.OrdinalIgnoreCase);
            if (headEnd < 0)
            {
                return contents;
            }

            return contents.Insert(headEnd, html);
        }

        public static string ResolveAssetBaseUrl(PluginConfiguration config, string jellyfinVersion)
        {
            if (jellyfinVersion.StartsWith("12.", StringComparison.Ordinal))
            {
                // Jellyfin 12 always serves the copy embedded in the plugin DLL.
                return "../MediaBarPlus";
            }

            string version = config.VersionString?.Trim() ?? string.Empty;

            if (PluginConfiguration.UsesEmbeddedAssets(version, config.AllowUnpinnedRefs))
            {
                // Relative to /web/ so it resolves when Jellyfin is hosted under a base path
                return "../MediaBarPlus";
            }

            if (string.Equals(version, "latest", StringComparison.OrdinalIgnoreCase))
            {
                // "latest" is not a git ref; it has always meant the main branch
                version = "main";
            }

            if (!PluginConfiguration.IsSafeVersionRef(version))
            {
                return "../MediaBarPlus";
            }

            return $"https://cdn.jsdelivr.net/gh/IAmParadox27/jellyfin-plugin-media-bar@{version}";
        }

        private static void LogWarning(string message)
        {
            try
            {
                MediaBarPlugin.Instance.ServiceProvider
                    .GetService<ILogger<MediaBarPlugin>>()
                    ?.LogWarning("{Message}", message);
            }
            catch
            {
                // Logging must never break the page injection.
            }
        }

        public static string HomeHtmlChunk(PatchRequestPayload payload)
        {
            Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream($"{typeof(MediaBarPlugin).Namespace}.Inject.home-html.chunk.js")!;
            using TextReader reader = new StreamReader(stream);

            string regex = Regex.Replace(payload.Contents!, "(id=\"homeTab\" data-index=\"0\">)", $"$1{reader.ReadToEnd()}");
            
            return regex;
        }

        public static string MainBundle(PatchRequestPayload payload)
        {
            string replacementText =
                "window.PlaybackManager=this.playbackManager;console.log(\"PlaybackManager is now globally available:\",window.PlaybackManager);";
            
            string regex = Regex.Replace(payload.Contents!, @"(this\.playbackManager=e,)", $"$1{replacementText}");

            return regex;
        }
    }
}