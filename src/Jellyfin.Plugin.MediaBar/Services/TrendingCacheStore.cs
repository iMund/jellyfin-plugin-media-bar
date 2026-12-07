using System.Text.Json;
using Jellyfin.Plugin.MediaBarPlus.Model;
using MediaBrowser.Common.Configuration;

namespace Jellyfin.Plugin.MediaBarPlus.Services
{
    public interface ITrendingCacheStore
    {
        TrendingCache? Load();

        void Save(TrendingCache cache);
    }

    public sealed class FileTrendingCacheStore : ITrendingCacheStore
    {
        private static readonly JsonSerializerOptions SerializerOptions = new JsonSerializerOptions
        {
            WriteIndented = false,
        };

        private readonly string _path;

        public FileTrendingCacheStore(IApplicationPaths applicationPaths)
        {
            _path = Path.Combine(applicationPaths.DataPath, "MediaBarPlus", "trending.json");
        }

        public TrendingCache? Load()
        {
            if (!File.Exists(_path))
            {
                return null;
            }

            return JsonSerializer.Deserialize<TrendingCache>(File.ReadAllText(_path));
        }

        public void Save(TrendingCache cache)
        {
            string directory = Path.GetDirectoryName(_path) ?? string.Empty;
            if (directory.Length > 0)
            {
                Directory.CreateDirectory(directory);
            }

            string temp = _path + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(cache, SerializerOptions));
            File.Move(temp, _path, true);
        }
    }
}
