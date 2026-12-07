using MediaBrowser.Controller.Library;

namespace Jellyfin.Plugin.MediaBarPlus.JellyfinVersionSpecific
{
    public static class UserHelper
    {
        public static IEnumerable<Guid> GetAllUserIds(this IUserManager userManager) => userManager.GetUsersIds();
    }
}