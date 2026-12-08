using System.Globalization;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Providers;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.Providers;

namespace Jellyfin.Plugin.MediaBarPlus.Services
{
    /// <summary>
    /// Outcome of one missing-logo request.
    /// </summary>
    public enum LogoRequestOutcome
    {
        /// <summary>
        /// The request was made (or the remote source was queried). The attempt date is stored.
        /// </summary>
        Attempted,

        /// <summary>
        /// The item is gone, locked or invalid. Nothing was requested.
        /// </summary>
        Skipped,

        /// <summary>
        /// The request threw. The attempt date is not stored.
        /// </summary>
        Failed,
    }

    public interface ITrendingLogoService
    {
        bool HasLogo(string itemId);

        Task<LogoRequestOutcome> RequestLogoAsync(
            Guid itemId,
            CancellationToken cancellationToken);
    }

    /// <summary>
    /// Requests only the missing logo of an item, never asking Jellyfin to replace
    /// the images that already exist.
    /// </summary>
    public sealed class JellyfinTrendingLogoService : ITrendingLogoService
    {
        private readonly ILibraryManager _library;
        private readonly IProviderManager _providers;
        private readonly IDirectoryService _directoryService;

        public JellyfinTrendingLogoService(
            ILibraryManager library,
            IProviderManager providers,
            IDirectoryService directoryService)
        {
            _library = library;
            _providers = providers;
            _directoryService = directoryService;
        }

        public bool HasLogo(string itemId)
        {
            if (!Guid.TryParse(itemId, out Guid id))
            {
                return false;
            }

            BaseItem? item = _library.GetItemById(id);
            return item is not null && item.HasImage(ImageType.Logo, 0);
        }

        public async Task<LogoRequestOutcome> RequestLogoAsync(
            Guid itemId,
            CancellationToken cancellationToken)
        {
            BaseItem? item = _library.GetItemById(itemId);
            if (item is null || item.IsLocked)
            {
                return LogoRequestOutcome.Skipped;
            }

            try
            {
                if (item is Series)
                {
                    return await RequestSeriesLogoAsync(item, cancellationToken)
                        .ConfigureAwait(false);
                }

                var options = new MetadataRefreshOptions(_directoryService)
                {
                    MetadataRefreshMode = MetadataRefreshMode.None,
                    ImageRefreshMode = MetadataRefreshMode.FullRefresh,
                    ReplaceAllImages = false,
                    ReplaceImages = Array.Empty<ImageType>(),
                    RefreshPaths = new[]
                    {
                        string.IsNullOrWhiteSpace(item.Path)
                            ? item.Id.ToString("N", CultureInfo.InvariantCulture)
                            : item.Path,
                    },
                };

                _providers.QueueRefresh(itemId, options, RefreshPriority.Low);
                return LogoRequestOutcome.Attempted;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception)
            {
                return LogoRequestOutcome.Failed;
            }
        }

        private async Task<LogoRequestOutcome> RequestSeriesLogoAsync(
            BaseItem series,
            CancellationToken cancellationToken)
        {
            var query = new RemoteImageQuery(string.Empty)
            {
                ImageType = ImageType.Logo,
                IncludeAllLanguages = true,
                IncludeDisabledProviders = false,
            };

            IEnumerable<RemoteImageInfo> images =
                await _providers.GetAvailableRemoteImages(series, query, cancellationToken)
                    .ConfigureAwait(false);

            RemoteImageInfo? chosen = ChooseLogo(images, series.PreferredMetadataLanguage);
            if (chosen is null || string.IsNullOrWhiteSpace(chosen.Url))
            {
                return LogoRequestOutcome.Attempted;
            }

            await _providers.SaveImage(
                series,
                chosen.Url,
                ImageType.Logo,
                null,
                cancellationToken).ConfigureAwait(false);

            // SaveImage writes the file and sets the path in memory; the repository
            // update is what makes the logo survive a restart.
            await series.UpdateToRepositoryAsync(
                ItemUpdateType.ImageUpdate,
                cancellationToken).ConfigureAwait(false);

            return LogoRequestOutcome.Attempted;
        }

        private static RemoteImageInfo? ChooseLogo(
            IEnumerable<RemoteImageInfo>? images,
            string? preferredLanguage)
        {
            if (images is null)
            {
                return null;
            }

            List<RemoteImageInfo> usable = images
                .Where(image => image is not null && !string.IsNullOrWhiteSpace(image.Url))
                .ToList();

            if (usable.Count == 0)
            {
                return null;
            }

            string preferred = preferredLanguage?.Trim() ?? string.Empty;
            if (preferred.Length > 0)
            {
                RemoteImageInfo? translated = usable
                    .Where(image => string.Equals(
                        image.Language,
                        preferred,
                        StringComparison.OrdinalIgnoreCase))
                    .OrderByDescending(image => image.Width ?? 0)
                    .FirstOrDefault();

                if (translated is not null)
                {
                    return translated;
                }
            }

            return usable.OrderByDescending(image => image.Width ?? 0).First();
        }
    }
}
