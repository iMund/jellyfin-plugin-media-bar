using System;
using System.Net;
using Jellyfin.Plugin.MediaBarPlus.Services;
using MediaBrowser.Controller;
using MediaBrowser.Controller.Plugins;
using Microsoft.Extensions.DependencyInjection;

namespace Jellyfin.Plugin.MediaBarPlus
{
    public class PluginServiceRegistrator : IPluginServiceRegistrator
    {
        public static void ConfigureSeerrClient(IServiceCollection serviceCollection)
        {
            serviceCollection
                .AddHttpClient("MediaBarSeerr", client =>
                {
                    client.MaxResponseContentBufferSize = 2 * 1024 * 1024;
                    client.Timeout = TimeSpan.FromSeconds(10);
                })
                .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler
                {
                    AllowAutoRedirect = false,
                    AutomaticDecompression = DecompressionMethods.All,
                });
        }

        public void RegisterServices(IServiceCollection serviceCollection, IServerApplicationHost applicationHost)
        {
            ConfigureSeerrClient(serviceCollection);
            serviceCollection.AddSingleton<ISeerrClient, SeerrClient>();
            serviceCollection.AddSingleton<ITrendingConfigurationProvider, PluginTrendingConfigurationProvider>();
            serviceCollection.AddSingleton<ITrendingLibraryLookup, JellyfinTrendingLibraryLookup>();
            serviceCollection.AddSingleton<ITrendingCacheStore, FileTrendingCacheStore>();
            serviceCollection.AddSingleton<ISeerrApiKeyStore, SeerrApiKeyStore>();
            serviceCollection.AddSingleton(TimeProvider.System);
            serviceCollection.AddSingleton<ITrendingLogoService, JellyfinTrendingLogoService>();
            serviceCollection.AddSingleton<ITrendingService, TrendingService>();
        }
    }
}