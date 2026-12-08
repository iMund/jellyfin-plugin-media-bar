using System.Globalization;
using Jellyfin.Data.Enums;
using Jellyfin.Database.Implementations.Entities;
using Jellyfin.Plugin.MediaBarPlus.Model;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;
using MediaBrowser.Model.Entities;

namespace Jellyfin.Plugin.MediaBarPlus.Services
{
    public sealed class JellyfinTrendingLibraryLookup : ITrendingLibraryLookup
    {
        private readonly ILibraryManager _libraryManager;
        private readonly IUserManager _userManager;

        public JellyfinTrendingLibraryLookup(
            ILibraryManager libraryManager,
            IUserManager userManager)
        {
            _libraryManager = libraryManager;
            _userManager = userManager;
        }

        public string? FindItemId(TrendingCandidate candidate)
        {
            if (candidate is null || candidate.TmdbId <= 0)
            {
                return null;
            }

            BaseItem? item = Find(candidate.MediaType, candidate.TmdbId, null);
            return item?.Id.ToString("N");
        }

        public TrendingResolution Resolve(TrendingItem cached, Guid userId)
        {
            if (cached is null ||
                cached.TmdbId <= 0 ||
                string.IsNullOrWhiteSpace(cached.ItemId))
            {
                return TrendingResolution.MissingItem();
            }

            if (userId == Guid.Empty)
            {
                // API keys have no user; never touch the shared cache for them.
                return TrendingResolution.HiddenItem();
            }

            User? user = _userManager.GetUserById(userId);
            if (user is null)
            {
                return TrendingResolution.HiddenItem();
            }

            BaseItemKind kind = KindFor(cached.MediaType);

            if (Guid.TryParse(cached.ItemId, out Guid itemGuid))
            {
                BaseItem? item = _libraryManager.GetItemById(itemGuid);
                if (item is not null && Matches(item, kind, cached.TmdbId))
                {
                    BaseItem? visible = _libraryManager.GetItemById<BaseItem>(itemGuid, user);
                    if (visible is null)
                    {
                        return TrendingResolution.HiddenItem();
                    }

                    string resolvedId = visible.Id.ToString("N");
                    return TrendingResolution.VisibleItem(
                        new TrendingItem
                        {
                            MediaType = cached.MediaType,
                            TmdbId = cached.TmdbId,
                            ItemId = resolvedId,
                        },
                        !string.Equals(
                            resolvedId,
                            cached.ItemId,
                            StringComparison.OrdinalIgnoreCase));
                }
            }

            BaseItem? found = Find(cached.MediaType, cached.TmdbId, user);
            if (found is not null)
            {
                // The TMDb search only filters libraries; re-check the full user policy
                // before returning or persisting this GUID.
                BaseItem? visible = _libraryManager.GetItemById<BaseItem>(found.Id, user);
                if (visible is null)
                {
                    return TrendingResolution.HiddenItem();
                }

                return TrendingResolution.VisibleItem(
                    new TrendingItem
                    {
                        MediaType = cached.MediaType,
                        TmdbId = cached.TmdbId,
                        ItemId = visible.Id.ToString("N"),
                    },
                    !string.Equals(
                        visible.Id.ToString("N"),
                        cached.ItemId,
                        StringComparison.OrdinalIgnoreCase));
            }

            BaseItem? global = Find(cached.MediaType, cached.TmdbId, null);
            return global is null
                ? TrendingResolution.MissingItem()
                : TrendingResolution.HiddenItem();
        }

        private BaseItem? Find(string mediaType, int tmdbId, User? user)
        {
            BaseItemKind kind = KindFor(mediaType);
            string tmdb = tmdbId.ToString(CultureInfo.InvariantCulture);

            var query = new InternalItemsQuery
            {
                IncludeItemTypes = new[] { kind },
                HasAnyProviderId = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["Tmdb"] = tmdb,
                },
                IsVirtualItem = false,
                Limit = 10,
            };

            if (user is not null)
            {
                query.User = user;
            }

            foreach (BaseItem item in _libraryManager.GetItemList(query))
            {
                if (Matches(item, kind, tmdbId))
                {
                    return item;
                }
            }

            return null;
        }

        private static BaseItemKind KindFor(string mediaType)
        {
            return mediaType == "movie" ? BaseItemKind.Movie : BaseItemKind.Series;
        }

        private static bool Matches(BaseItem? item, BaseItemKind kind, int tmdbId)
        {
            if (item is null || item.IsVirtualItem || item.ChannelId != Guid.Empty)
            {
                return false;
            }

            if (kind == BaseItemKind.Movie && item is not Movie)
            {
                return false;
            }

            if (kind == BaseItemKind.Series && item is not Series)
            {
                return false;
            }

            return item.ProviderIds.TryGetValue("Tmdb", out string? value) &&
                int.TryParse(
                    value,
                    NumberStyles.Integer,
                    CultureInfo.InvariantCulture,
                    out int parsed) &&
                parsed == tmdbId;
        }
    }
}
