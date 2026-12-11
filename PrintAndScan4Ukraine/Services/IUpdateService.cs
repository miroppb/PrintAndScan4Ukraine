using AutoUpdaterDotNET;
using miroppb;

namespace PrintAndScan4Ukraine.Services
{
    /// <summary>
    /// Thin seam over the auto-updater so view models do not depend on the
    /// updater library directly.
    /// </summary>
    public interface IUpdateService
    {
        /// <summary>Checks the AppCast URL and shows the standard update UI.</summary>
        void CheckForUpdates();

        /// <summary>
        /// Downloads and runs the update currently advertised by the server,
        /// even when the installed version is already the latest one. Used by
        /// the support menu (Shift at startup) to repair a broken install.
        /// </summary>
        void RedownloadCurrentUpdate();
    }

    public sealed class AutoUpdaterUpdateService : IUpdateService
    {
        private readonly object _gate = new();
        private UpdateInfoEventArgs? _lastUpdate;
        private bool _redownloadRequested;

        public AutoUpdaterUpdateService()
        {
            // The event fires for every successful check, including when no
            // newer version exists, so it gives us the current AppCast data.
            AutoUpdater.CheckForUpdateEvent += OnCheckForUpdate;
        }

        public void CheckForUpdates() => AutoUpdater.Start(AppSettingsManager.UpdateUrl);

        public void RedownloadCurrentUpdate()
        {
            UpdateInfoEventArgs? update;
            lock (_gate)
            {
                update = _lastUpdate;
                if (update == null || update.Error != null || string.IsNullOrWhiteSpace(update.DownloadURL))
                {
                    // No usable AppCast data yet. Ask for a check and download
                    // as soon as its data arrives.
                    _redownloadRequested = true;
                    update = null;
                }
            }

            if (update != null)
                Download(update);
            else
                CheckForUpdates();
        }

        private void OnCheckForUpdate(UpdateInfoEventArgs args)
        {
            bool download;
            lock (_gate)
            {
                _lastUpdate = args;
                download = _redownloadRequested;
                _redownloadRequested = false;
            }

            if (download)
                Download(args);
        }

        private static void Download(UpdateInfoEventArgs args)
        {
            if (args.Error != null)
            {
                Libmiroppb.Log(args.Error, "Update check failed before redownloading");
                return;
            }

            if (string.IsNullOrWhiteSpace(args.DownloadURL))
            {
                Libmiroppb.Log("Update has no download URL; cannot redownload", Libmiroppb.LogType.Error);
                return;
            }

            Libmiroppb.Log($"Redownloading update {args.CurrentVersion} from {args.DownloadURL}");
            AutoUpdater.DownloadUpdate(args);
        }
    }
}
