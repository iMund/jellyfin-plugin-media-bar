using Jellyfin.Plugin.MediaBarPlus.Configuration;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Common.Plugins;
using MediaBrowser.Model.Plugins;
using MediaBrowser.Model.Serialization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.MediaBarPlus
{
    public class MediaBarPlugin : BasePlugin<PluginConfiguration>, IHasPluginConfiguration, IHasWebPages
    {
        public static readonly Guid OriginalMediaBarPluginId =
            Guid.Parse("08f615ea-2107-4f04-89cc-091035f54448");

        private static int _originalWarningLogged;

        public override Guid Id => Guid.Parse("9d98372c-f86d-4053-b058-403201e4484b");

        public override string Name => "Media Bar+";

        public static MediaBarPlugin Instance { get; private set; } = null!;
        
        public IServiceProvider ServiceProvider { get; }

        public static bool IsOriginalMediaBarInstalled(IPluginManager? pluginManager)
        {
            return pluginManager is not null &&
                pluginManager.GetPlugin(OriginalMediaBarPluginId) is not null;
        }

        public void RefreshOriginalWarning(IPluginManager? pluginManager)
        {
            Configuration.WebConfig.OriginalMediaBarInstalled =
                IsOriginalMediaBarInstalled(pluginManager);
        }

        public static void WarnIfOriginalInstalled(IPluginManager? pluginManager, ILogger? logger)
        {
            Instance?.RefreshOriginalWarning(pluginManager);

            if (pluginManager is null ||
                logger is null ||
                !IsOriginalMediaBarInstalled(pluginManager) ||
                Interlocked.Exchange(ref _originalWarningLogged, 1) != 0)
            {
                return;
            }

            logger.LogWarning(
                "Media Bar+: the original Media Bar plugin ({PluginId}) is installed. Uninstall it before using Media Bar+; both plugins change the Jellyfin home screen.",
                OriginalMediaBarPluginId);
        }

        public override void UpdateConfiguration(BasePluginConfiguration configuration)
        {
            base.UpdateConfiguration(configuration);
            RefreshOriginalWarning(ServiceProvider.GetService<IPluginManager>());
        }
        
        public MediaBarPlugin(IApplicationPaths applicationPaths, IXmlSerializer xmlSerializer, IServiceProvider serviceProvider) : base(applicationPaths, xmlSerializer)
        {
            Instance = this;
            
            ServiceProvider = serviceProvider;
        }
        
        public IEnumerable<PluginPageInfo> GetPages()
        {
            string? prefix = GetType().Namespace;

            yield return new PluginPageInfo
            {
                Name = Name,
                EmbeddedResourcePath = $"{prefix}.Configuration.config.html"
            };
        }
    }
}