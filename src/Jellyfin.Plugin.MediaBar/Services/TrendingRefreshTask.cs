using MediaBrowser.Model.Tasks;

namespace Jellyfin.Plugin.MediaBarPlus.Services
{
    public sealed class TrendingRefreshTask : IScheduledTask
    {
        private static readonly TimeSpan RefreshInterval = TimeSpan.FromHours(3);

        private readonly ITrendingService _trendingService;

        public TrendingRefreshTask(ITrendingService trendingService)
        {
            _trendingService = trendingService;
        }

        public string Name => "Media Bar Plus Trending";

        public string Key => "Jellyfin.Plugin.MediaBarPlus.Trending";

        public string Description => "Refreshes the Media Bar Plus trending list from Seerr.";

        public string Category => "Startup Services";

        public Task ExecuteAsync(IProgress<double> progress, CancellationToken cancellationToken)
        {
            return _trendingService.RefreshAsync(false, cancellationToken);
        }

        public IEnumerable<TaskTriggerInfo> GetDefaultTriggers()
        {
            yield return new TaskTriggerInfo
            {
                Type = TaskTriggerInfoType.StartupTrigger,
            };
            yield return new TaskTriggerInfo
            {
                Type = TaskTriggerInfoType.IntervalTrigger,
                IntervalTicks = RefreshInterval.Ticks,
            };
        }
    }
}
