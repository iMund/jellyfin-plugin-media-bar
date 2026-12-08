using System.Text;
using System.Xml;
using System.Xml.Serialization;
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

        private static readonly object ConfigurationSaveLock = new();

        private static int _originalWarningLogged;

        public override Guid Id => Guid.Parse("9d98372c-f86d-4053-b058-403201e4484b");

        public override string Name => "Media Bar Plus";

        public static MediaBarPlugin Instance { get; private set; } = null!;

        public IServiceProvider ServiceProvider { get; }

        public MediaBarPlugin(IApplicationPaths applicationPaths, IXmlSerializer xmlSerializer, IServiceProvider serviceProvider) : base(applicationPaths, xmlSerializer)
        {
            // Carrega a configuração com um serializador próprio. O MyXmlSerializer do Jellyfin
            // cacheia por nome completo do tipo; com duas cópias do mesmo assembly carregadas,
            // o segundo plugin recebe o serializador do primeiro e o cast do BasePlugin falha,
            // truncando o XML. Preencher o campo aqui evita esse caminho.
            Configuration = LoadConfigurationFromFile();
            Instance = this;
            ServiceProvider = serviceProvider;
        }

        public static bool IsOriginalMediaBarInstalled(IPluginManager? pluginManager)
        {
            return pluginManager is not null &&
                pluginManager.GetPlugin(OriginalMediaBarPluginId) is not null;
        }

        public static PluginConfiguration GetConfiguration()
        {
            MediaBarPlugin? plugin = Instance;
            if (plugin is null)
            {
                return new PluginConfiguration();
            }

            PluginConfiguration configuration = plugin.Configuration;
            configuration.WebConfig ??= new WebConfig();
            return configuration;
        }

        public void RefreshOriginalWarning(IPluginManager? pluginManager)
        {
            GetConfiguration().WebConfig.OriginalMediaBarInstalled =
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
                "Media Bar Plus: the original Media Bar plugin ({PluginId}) is installed. Uninstall it before using Media Bar Plus; both plugins change the Jellyfin home screen.",
                OriginalMediaBarPluginId);
        }

        public static void RemoveOlderVersions(IPluginManager? pluginManager, ILogger? logger)
        {
            MediaBarPlugin? plugin = Instance;
            if (plugin is null || pluginManager is null)
            {
                return;
            }

            Version ownVersion = NormalizeVersion(plugin.Version);
            Guid ownId = plugin.Id;
            string ownPath = Path.GetFullPath(
                Path.GetDirectoryName(plugin.AssemblyFilePath) ?? string.Empty);
            bool removedAny = false;

            // Preserva a última configuração boa antes de mexer nas pastas.
            CopyConfigurationBackup(plugin);

            foreach (LocalPlugin entry in pluginManager.Plugins.ToList())
            {
                if (entry.Id != ownId)
                {
                    continue;
                }

                string entryPath = Path.GetFullPath(entry.Path);
                if (ReferenceEquals(entry.Instance, plugin) ||
                    string.Equals(entryPath, ownPath, StringComparison.Ordinal))
                {
                    continue;
                }

                if (!TryNormalizeVersion(entry.Manifest.Version, out Version entryVersion))
                {
                    logger?.LogWarning(
                        "Media Bar Plus: could not read the version of the plugin at {Path}. Remove the folder with Jellyfin stopped if it is an older Media Bar Plus.",
                        entry.Path);
                    continue;
                }

                if (entryVersion >= ownVersion)
                {
                    continue;
                }

                PluginStatus originalStatus = entry.Manifest.Status;
                try
                {
                    // O ProcessAlternative do Jellyfin marca a outra versão como Superseded
                    // quando a removida está Active. A antiga já vai sair; este status em
                    // memória evita que a versão nova seja gravada como Superseded no meta.
                    if (originalStatus == PluginStatus.Active)
                    {
                        entry.Manifest.Status = PluginStatus.Superseded;
                    }

                    bool removed = pluginManager.RemovePlugin(entry);
                    if (!removed)
                    {
                        entry.Manifest.Status = originalStatus;
                        logger?.LogError(
                            "Media Bar Plus: could not remove older version {Version} from {Path}. Remove the folder with Jellyfin stopped and restart.",
                            entry.Version,
                            entry.Path);
                        continue;
                    }

                    removedAny = true;
                    bool gone = !pluginManager.Plugins.Contains(entry);
                    logger?.LogWarning(
                        gone
                            ? "Media Bar Plus: removed older version {Version} from {Path}. Restart Jellyfin to finish the update."
                            : "Media Bar Plus: older version {Version} at {Path} was marked for removal. Restart Jellyfin to finish the update.",
                        entry.Version,
                        entry.Path);
                }
                catch (Exception ex)
                {
                    entry.Manifest.Status = originalStatus;
                    logger?.LogError(
                        ex,
                        "Media Bar Plus: could not remove older version {Version} from {Path}. Remove the folder with Jellyfin stopped and restart.",
                        entry.Version,
                        entry.Path);
                }
            }

            if (removedAny)
            {
                LocalPlugin? ownEntry = pluginManager.Plugins.FirstOrDefault(entry =>
                    entry.Id == ownId &&
                    (ReferenceEquals(entry.Instance, plugin) ||
                     string.Equals(Path.GetFullPath(entry.Path), ownPath, StringComparison.Ordinal)));
                if (ownEntry is not null)
                {
                    ownEntry.RestartRequired = true;
                }
            }

            WarnAboutFoldersWithoutManifest(plugin, logger);
        }

        public override void UpdateConfiguration(BasePluginConfiguration configuration)
        {
            ArgumentNullException.ThrowIfNull(configuration);

            if (configuration is not PluginConfiguration)
            {
                // Configuração de outra cópia carregada; não é desta versão.
                return;
            }

            PluginConfiguration typed = (PluginConfiguration)configuration;
            lock (ConfigurationSaveLock)
            {
                SaveConfigurationToFile(typed);
                Configuration = typed;
            }

            ConfigurationChanged?.Invoke(this, typed);
            RefreshOriginalWarning(ServiceProvider.GetService<IPluginManager>());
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

        private PluginConfiguration LoadConfigurationFromFile()
        {
            string path = ConfigurationFilePath;
            if (TryLoadConfiguration(path, out PluginConfiguration configuration))
            {
                configuration.WebConfig ??= new WebConfig();
                return configuration;
            }

            if (TryLoadConfiguration(path + ".bak", out configuration))
            {
                configuration.WebConfig ??= new WebConfig();
                return configuration;
            }

            return new PluginConfiguration();
        }

        private static bool TryLoadConfiguration(string path, out PluginConfiguration configuration)
        {
            configuration = null!;

            try
            {
                if (!File.Exists(path))
                {
                    return false;
                }

                var settings = new XmlReaderSettings
                {
                    DtdProcessing = DtdProcessing.Prohibit,
                    XmlResolver = null,
                };
                using FileStream stream = File.OpenRead(path);
                using XmlReader reader = XmlReader.Create(stream, settings);
                var serializer = new XmlSerializer(typeof(PluginConfiguration));
                if (serializer.Deserialize(reader) is PluginConfiguration loaded)
                {
                    configuration = loaded;
                    return true;
                }
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
            catch (InvalidOperationException)
            {
            }
            catch (XmlException)
            {
            }

            return false;
        }

        private void SaveConfigurationToFile(PluginConfiguration configuration)
        {
            string path = ConfigurationFilePath;
            string? folder = Path.GetDirectoryName(path);
            if (string.IsNullOrEmpty(folder))
            {
                throw new InvalidOperationException("Media Bar Plus: configuration path has no folder.");
            }

            lock (ConfigurationSaveLock)
            {
                Directory.CreateDirectory(folder);
                string temp = path + ".tmp";
                try
                {
                    var serializer = new XmlSerializer(typeof(PluginConfiguration));
                    var settings = new XmlWriterSettings
                    {
                        Indent = true,
                        Encoding = new UTF8Encoding(false),
                    };
                    using (FileStream stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
                    using (XmlWriter writer = XmlWriter.Create(stream, settings))
                    {
                        serializer.Serialize(writer, configuration);
                    }

                    if (TryLoadConfiguration(path, out _))
                    {
                        File.Copy(path, path + ".bak", overwrite: true);
                    }

                    File.Move(temp, path, overwrite: true);
                }
                finally
                {
                    if (File.Exists(temp))
                    {
                        File.Delete(temp);
                    }
                }
            }
        }

        private static void CopyConfigurationBackup(MediaBarPlugin plugin)
        {
            string path = plugin.ConfigurationFilePath;
            try
            {
                if (TryLoadConfiguration(path, out _))
                {
                    File.Copy(path, path + ".bak", overwrite: true);
                }
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }

        private static void WarnAboutFoldersWithoutManifest(MediaBarPlugin plugin, ILogger? logger)
        {
            string pluginsPath = plugin.ApplicationPaths.PluginsPath;
            if (string.IsNullOrEmpty(pluginsPath) || !Directory.Exists(pluginsPath))
            {
                return;
            }

            try
            {
                foreach (string folder in Directory.EnumerateDirectories(pluginsPath))
                {
                    if (!File.Exists(Path.Combine(folder, "Jellyfin.Plugin.MediaBarPlus.dll")) ||
                        File.Exists(Path.Combine(folder, "meta.json")))
                    {
                        continue;
                    }

                    logger?.LogWarning(
                        "Media Bar Plus: found the plugin DLL without meta.json at {Path}. Remove this folder with Jellyfin stopped.",
                        folder);
                }
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }

        private static Version NormalizeVersion(Version version)
        {
            return new Version(
                version.Major,
                version.Minor,
                Math.Max(version.Build, 0),
                Math.Max(version.Revision, 0));
        }

        private static bool TryNormalizeVersion(string? value, out Version version)
        {
            version = new Version(0, 0, 0, 0);
            if (!Version.TryParse(value, out Version? parsed))
            {
                return false;
            }

            version = NormalizeVersion(parsed);
            return true;
        }
    }
}
