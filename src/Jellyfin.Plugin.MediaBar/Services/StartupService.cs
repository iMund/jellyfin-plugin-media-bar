using System.IO.Pipes;
using System.Net;
using System.Net.Http.Headers;
using System.Reflection;
using System.Runtime.Loader;
using System.Text;
using Jellyfin.Plugin.MediaBarPlus.Helpers;
using Jellyfin.Plugin.MediaBarPlus.JellyfinVersionSpecific;
using Jellyfin.Plugin.MediaBarPlus.Model;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Common.Plugins;
using MediaBrowser.Controller;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Playlists;
using MediaBrowser.Model.Tasks;
using Microsoft.Extensions.Logging;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Jellyfin.Plugin.MediaBarPlus.Services
{
    public class StartupService : IScheduledTask
    {
        public string Name => "Media Bar Plus Startup";

        public string Key => "Jellyfin.Plugin.MediaBarPlus.Startup";
        
        public string Description => "Startup Service for Media Bar Plus";
        
        public string Category => "Startup Services";
        
        private readonly IServerApplicationHost m_serverApplicationHost;
        private readonly ILogger<MediaBarPlugin> m_logger;
        private readonly IUserManager m_userManager;
        private readonly IPlaylistManager m_playlistManager;
        private readonly IPluginManager m_pluginManager;

        public StartupService(IServerApplicationHost serverApplicationHost, ILogger<MediaBarPlugin> logger,
            IUserManager userManager, IPlaylistManager playlistManager, IPluginManager pluginManager)
        {
            m_serverApplicationHost = serverApplicationHost;
            m_logger = logger;
            m_userManager = userManager;
            m_playlistManager = playlistManager;
            m_pluginManager = pluginManager;
        }

        public Task ExecuteAsync(IProgress<double> progress, CancellationToken cancellationToken)
        {
            MediaBarPlugin.RemoveOlderVersions(m_pluginManager, m_logger);
            MediaBarPlugin.WarnIfOriginalInstalled(m_pluginManager, m_logger);

            m_logger.LogInformation($"Media Bar Plus Startup. Registering file transformations.");
            
            List<JObject> payloads = new List<JObject>();

            {
                JObject payload = new JObject();
                payload.Add("id", "5a7c2e91-4b83-4d6f-9c05-1e8a3f7b2d64");
                payload.Add("fileNamePattern", "index.html");
                payload.Add("callbackAssembly", GetType().Assembly.FullName);
                payload.Add("callbackClass", typeof(TransformationPatches).FullName);
                payload.Add("callbackMethod", nameof(TransformationPatches.IndexHtml));
                
                payloads.Add(payload);
            }
            {
                JObject payload = new JObject();
                payload.Add("id", "c2f8b6a4-9d31-4e57-8b0c-7a5d1e9f3c28");
                payload.Add("fileNamePattern", "avatars/list.txt");
                payload.Add("callbackAssembly", GetType().Assembly.FullName);
                payload.Add("callbackClass", typeof(TransformationPatches).FullName);
                payload.Add("callbackMethod", nameof(TransformationPatches.AvatarsList));
                
                payloads.Add(payload);
            }

            Assembly? fileTransformationAssembly =
                AssemblyLoadContext.All.SelectMany(x => x.Assemblies).FirstOrDefault(x =>
                    x.FullName?.Contains(".FileTransformation") ?? false);

            if (fileTransformationAssembly == null)
            {
                m_logger.LogError(
                    "Media Bar Plus: the File Transformation plugin is not installed. Install File Transformation 3.0.3.0 or newer for Jellyfin 12; the bar will not appear without it.");
                return Task.CompletedTask;
            }

            Type? pluginInterfaceType = fileTransformationAssembly.GetType("Jellyfin.Plugin.FileTransformation.PluginInterface");
            MethodInfo? registerTransformation = pluginInterfaceType?.GetMethod("RegisterTransformation");

            if (registerTransformation == null)
            {
                m_logger.LogError(
                    "Media Bar Plus: the File Transformation plugin was found but its RegisterTransformation method is missing. Update File Transformation to 3.0.3.0 or newer.");
                return Task.CompletedTask;
            }

            foreach (JObject payload in payloads)
            {
                try
                {
                    registerTransformation.Invoke(null, new object?[] { payload });
                }
                catch (Exception ex)
                {
                    m_logger.LogError(ex, "Media Bar Plus: failed to register transformation {Id}.", payload["id"]);
                }
            }

            return Task.CompletedTask;
        }

        public IEnumerable<TaskTriggerInfo> GetDefaultTriggers() => StartupServiceHelper.GetDefaultTriggers();
    }
}