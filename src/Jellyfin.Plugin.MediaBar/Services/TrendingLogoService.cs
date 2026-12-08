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
            if (item is null || item.IsLocked || item.HasImage(ImageType.Logo, 0))
            {
                return LogoRequestOutcome.Skipped;
            }

            try
            {
                var query = new RemoteImageQuery(string.Empty)
                {
                    ImageType = ImageType.Logo,
                    IncludeAllLanguages = true,
                    IncludeDisabledProviders = false,
                };

                IEnumerable<RemoteImageInfo> images =
                    await _providers.GetAvailableRemoteImages(
                        item,
                        query,
                        cancellationToken).ConfigureAwait(false);

                // A logo may have been chosen manually or by another request while
                // the remote sources were being queried. Never overwrite it.
                if (item.HasImage(ImageType.Logo, 0))
                {
                    return LogoRequestOutcome.Skipped;
                }

                RemoteImageInfo? chosen = ChooseLogo(
                    images,
                    item.GetPreferredMetadataLanguage());

                if (chosen is not null && !string.IsNullOrWhiteSpace(chosen.Url))
                {
                    await _providers.SaveImage(
                        item,
                        chosen.Url,
                        ImageType.Logo,
                        null,
                        cancellationToken).ConfigureAwait(false);

                    // SaveImage writes the file and sets the path in memory; the
                    // repository update is what makes the logo survive a restart.
                    await item.UpdateToRepositoryAsync(
                        ItemUpdateType.ImageUpdate,
                        cancellationToken).ConfigureAwait(false);

                    return LogoRequestOutcome.Attempted;
                }

                // Series have seasons and episodes of their own; a refresh here
                // would reconcile the whole tree just to look for a logo.
                if (item is Series)
                {
                    return LogoRequestOutcome.Attempted;
                }

                QueueRefreshFallback(itemId, item);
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

        private void QueueRefreshFallback(Guid itemId, BaseItem item)
        {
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
            string preferredPrefix = preferred.Length >= 2
                ? preferred[..2]
                : preferred;

            return usable
                .OrderBy(image => LanguageRank(image, preferred, preferredPrefix))
                .ThenByDescending(image => image.CommunityRating ?? 0)
                .ThenByDescending(image => image.Width ?? 0)
                .ThenBy(image => image.Url, StringComparer.Ordinal)
                .First();
        }

        private static int LanguageRank(
            RemoteImageInfo image,
            string preferred,
            string preferredPrefix)
        {
            string language = image.Language?.Trim() ?? string.Empty;

            if (preferred.Length > 0 &&
                (string.Equals(language, preferred, StringComparison.OrdinalIgnoreCase) ||
                 (preferredPrefix.Length == 2 &&
                  language.Length >= 2 &&
                  string.Equals(
                      language[..2],
                      preferredPrefix,
                      StringComparison.OrdinalIgnoreCase))))
            {
                return 0;
            }

            if (language.Length == 0)
            {
                return 1;
            }

            if (string.Equals(language, "en", StringComparison.OrdinalIgnoreCase))
            {
                return 2;
            }

            return 3;
        }
    }
}
