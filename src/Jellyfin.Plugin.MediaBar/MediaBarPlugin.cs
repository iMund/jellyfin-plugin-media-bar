using System.Text;
using System.Xml;
using System.Xml.Serialization;
using Jellyfin.Plugin.MediaBarPlus.Configuration;
using Jellyfin.Plugin.MediaBarPlus.Services;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Common.Plugins;
using MediaBrowser.Model.Plugins;
using MediaBrowser.Model.Serialization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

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

        private readonly ISeerrApiKeyStore? _secrets;

        private readonly ILogger<MediaBarPlugin> _logger;

        private bool _loadedFromBackup;

        public MediaBarPlugin(IApplicationPaths applicationPaths, IXmlSerializer xmlSerializer, IServiceProvider serviceProvider) : base(applicationPaths, xmlSerializer)
        {
            // Carrega a configuração com um serializador próprio. O MyXmlSerializer do Jellyfin
            // cacheia por nome completo do tipo; com duas cópias do mesmo assembly carregadas,
            // o segundo plugin recebe o serializador do primeiro e o cast do BasePlugin falha,
            // truncando o XML. Preencher o campo aqui evita esse caminho.
            Configuration = LoadConfigurationFromFile();
            Instance = this;
            ServiceProvider = serviceProvider;
            _secrets = serviceProvider.GetService<ISeerrApiKeyStore>();
            _logger = serviceProvider.GetService<ILogger<MediaBarPlugin>>()
                ?? NullLogger<MediaBarPlugin>.Instance;
            MigrateSecrets();
        }

        public bool DiscardLegacySeerrApiKey()
        {
            lock (ConfigurationSaveLock)
            {
                try
                {
                    Configuration.TrendingApiKey = string.Empty;

                    foreach (string path in new[] { ConfigurationFilePath, ConfigurationFilePath + ".bak" })
                    {
                        if (!File.Exists(path))
                        {
                            continue;
                        }

                        if (!TryLoadConfiguration(path, out PluginConfiguration loaded))
                        {
                            _logger.LogWarning(
                                "Media Bar Plus: could not read the configuration file to remove the Seerr API key.");
                            return false;
                        }

                        if (string.IsNullOrEmpty(loaded.TrendingApiKey))
                        {
                            continue;
                        }

                        loaded.TrendingApiKey = string.Empty;
                        WriteConfigurationFile(path, loaded);
                    }

                    return true;
                }
                catch (IOException)
                {
                    _logger.LogWarning(
                        "Media Bar Plus: could not remove the Seerr API key from the configuration files.");
                    return false;
                }
                catch (UnauthorizedAccessException)
                {
                    _logger.LogWarning(
                        "Media Bar Plus: could not remove the Seerr API key from the configuration files.");
                    return false;
                }
            }
        }

        private void MigrateSecrets()
        {
            try
            {
                string legacy = Configuration.TrendingApiKey?.Trim() ?? string.Empty;
                Configuration.TrendingApiKey = string.Empty;

                if (_secrets is null)
                {
                    return;
                }

                SeerrApiKeySnapshot snapshot = _secrets.Read();
                bool canSanitize = snapshot.Status == SeerrApiKeyStatus.Present;

                if (legacy.Length > 0)
                {
                    if (snapshot.Status == SeerrApiKeyStatus.Absent)
                    {
                        try
                        {
                            _secrets.SetKey(legacy);
                            canSanitize = true;
                        }
                        catch (Exception ex) when (
                            ex is IOException or UnauthorizedAccessException or ArgumentException)
                        {
                            _logger.LogWarning(
                                "Media Bar Plus: could not move the Seerr API key out of the configuration file.");
                            canSanitize = false;
                        }
                    }
                    else if (snapshot.Status == SeerrApiKeyStatus.Unreadable)
                    {
                        _logger.LogWarning(
                            "Media Bar Plus: could not read the Seerr API key file; the legacy key was kept in the configuration file.");
                        canSanitize = false;
                    }
                }

                if (!canSanitize)
                {
                    return;
                }

                if (_loadedFromBackup)
                {
                    try
                    {
                        WriteConfigurationFile(ConfigurationFilePath, Configuration.WithoutSecrets());
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        _logger.LogWarning(
                            "Media Bar Plus: could not rewrite the main configuration file from the backup.");
                    }
                }

                SanitizeConfigurationFile(ConfigurationFilePath);
                SanitizeConfigurationFile(ConfigurationFilePath + ".bak");
            }
            catch (Exception ex) when (
                ex is IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                _logger.LogWarning(
                    "Media Bar Plus: could not finish the Seerr API key migration.");
            }
        }

        private void SanitizeConfigurationFile(string path)
        {
            try
            {
                if (!File.Exists(path))
                {
                    return;
                }

                if (!TryLoadConfiguration(path, out PluginConfiguration loaded))
                {
                    _logger.LogWarning(
                        "Media Bar Plus: could not read the configuration file to remove the Seerr API key.");
                    return;
                }

                if (string.IsNullOrEmpty(loaded.TrendingApiKey))
                {
                    return;
                }

                loaded.TrendingApiKey = string.Empty;
                WriteConfigurationFile(path, loaded);
            }
            catch (IOException)
            {
                _logger.LogWarning(
                    "Media Bar Plus: could not remove the Seerr API key from the configuration file.");
            }
            catch (UnauthorizedAccessException)
            {
                _logger.LogWarning(
                    "Media Bar Plus: could not remove the Seerr API key from the configuration file.");
            }
        }

        private static void WriteConfigurationFile(string path, PluginConfiguration configuration)
        {
            string? folder = Path.GetDirectoryName(path);
            if (string.IsNullOrEmpty(folder))
            {
                throw new InvalidOperationException(
                    "Media Bar Plus: configuration path has no folder.");
            }

            Directory.CreateDirectory(folder);
            string temporary = path + ".tmp";
            try
            {
                var serializer = new XmlSerializer(typeof(PluginConfiguration));
                var settings = new XmlWriterSettings
                {
                    Indent = true,
                    Encoding = new UTF8Encoding(false),
                };
                using (FileStream stream = new FileStream(
                    temporary,
                    FileMode.Create,
                    FileAccess.Write,
                    FileShare.None))
                using (XmlWriter writer = XmlWriter.Create(stream, settings))
                {
                    serializer.Serialize(writer, configuration);
                }

                File.Move(temporary, path, overwrite: true);
            }
            finally
            {
                if (File.Exists(temporary))
                {
                    File.Delete(temporary);
                }
            }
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
            PluginConfiguration sanitized;
            lock (ConfigurationSaveLock)
            {
                sanitized = SaveConfigurationToFile(typed);
                Configuration = sanitized;
            }

            ConfigurationChanged?.Invoke(this, sanitized);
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
                _loadedFromBackup = false;
                configuration.WebConfig ??= new WebConfig();
                return configuration;
            }

            if (TryLoadConfiguration(path + ".bak", out configuration))
            {
                _loadedFromBackup = true;
                configuration.WebConfig ??= new WebConfig();
                return configuration;
            }

            _loadedFromBackup = false;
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

        private PluginConfiguration SaveConfigurationToFile(PluginConfiguration configuration)
        {
            lock (ConfigurationSaveLock)
            {
                string path = ConfigurationFilePath;
                string? folder = Path.GetDirectoryName(path);
                if (string.IsNullOrEmpty(folder))
                {
                    throw new InvalidOperationException(
                        "Media Bar Plus: configuration path has no folder.");
                }

                Directory.CreateDirectory(folder);

                PluginConfiguration? source = null;
                if (TryLoadConfiguration(path, out PluginConfiguration principal))
                {
                    source = principal;
                }
                else if (TryLoadConfiguration(path + ".bak", out PluginConfiguration backup))
                {
                    source = backup;
                }

                if (source is not null)
                {
                    string legacy = source.TrendingApiKey?.Trim() ?? string.Empty;
                    if (legacy.Length > 0)
                    {
                        if (_secrets is null)
                        {
                            throw new InvalidOperationException(
                                "Media Bar Plus: the Seerr API key store is not available.");
                        }

                        SeerrApiKeySnapshot snapshot = _secrets.Read();
                        if (snapshot.Status == SeerrApiKeyStatus.Absent)
                        {
                            try
                            {
                                _secrets.SetKey(legacy);
                            }
                            catch (Exception ex) when (
                                ex is IOException or UnauthorizedAccessException or ArgumentException)
                            {
                                throw new InvalidOperationException(
                                    "Media Bar Plus: could not save the Seerr API key.",
                                    ex);
                            }
                        }
                        else if (snapshot.Status == SeerrApiKeyStatus.Unreadable)
                        {
                            throw new InvalidOperationException(
                                "Media Bar Plus: could not read the Seerr API key file.");
                        }
                    }
                }

                PluginConfiguration sanitized = configuration.WithoutSecrets();
                if (source is not null)
                {
                    WriteConfigurationFile(path + ".bak", source.WithoutSecrets());
                }

                WriteConfigurationFile(path, sanitized);
                return sanitized;
            }
        }

        private static void CopyConfigurationBackup(MediaBarPlugin plugin)
        {
            lock (ConfigurationSaveLock)
            {
                string path = plugin.ConfigurationFilePath;
                try
                {
                    if (!TryLoadConfiguration(path, out PluginConfiguration source))
                    {
                        plugin._logger.LogWarning(
                            "Media Bar Plus: could not read the configuration file to copy the backup.");
                        return;
                    }

                    string legacy = source.TrendingApiKey?.Trim() ?? string.Empty;
                    bool hasLegacy = legacy.Length > 0;
                    if (hasLegacy)
                    {
                        if (plugin._secrets is null)
                        {
                            plugin._logger.LogWarning(
                                "Media Bar Plus: the Seerr API key store is not available; the backup was not copied.");
                            return;
                        }

                        SeerrApiKeySnapshot snapshot = plugin._secrets.Read();
                        if (snapshot.Status == SeerrApiKeyStatus.Absent)
                        {
                            try
                            {
                                plugin._secrets.SetKey(legacy);
                            }
                            catch (Exception ex) when (
                                ex is IOException or UnauthorizedAccessException or ArgumentException)
                            {
                                plugin._logger.LogWarning(
                                    "Media Bar Plus: could not move the Seerr API key; the backup was not copied.");
                                return;
                            }
                        }
                        else if (snapshot.Status == SeerrApiKeyStatus.Unreadable)
                        {
                            plugin._logger.LogWarning(
                                "Media Bar Plus: could not read the Seerr API key file; the backup was not copied.");
                            return;
                        }
                    }

                    PluginConfiguration sanitized = source.WithoutSecrets();
                    WriteConfigurationFile(path + ".bak", sanitized);
                    if (hasLegacy)
                    {
                        WriteConfigurationFile(path, sanitized);
                    }
                }
                catch (IOException)
                {
                    plugin._logger.LogWarning(
                        "Media Bar Plus: could not copy the configuration backup.");
                }
                catch (UnauthorizedAccessException)
                {
                    plugin._logger.LogWarning(
                        "Media Bar Plus: could not copy the configuration backup.");
                }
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
