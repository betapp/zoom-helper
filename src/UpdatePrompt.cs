using System;
using System.ComponentModel;
using System.IO;
using System.Net;
using System.Runtime.Serialization;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace ZoomHelper
{
    internal sealed class UpdatePrompt
    {
        private readonly DialogHost dialogs;
        private readonly Button hint;
        private readonly Func<bool> zoomIsRenaming;
        private readonly Action saveWindow;
        private readonly Action restart;
        private readonly Func<GitHubRelease> findRelease;
        private GitHubRelease latest;
        private GitHubUpdate Available { get { return latest == null ? null : latest.Update; } }
        private bool checking;
        private bool interactiveCheck;
        private bool announcing;
        private bool installing;
        private bool closed;

        internal UpdatePrompt(Window window, DialogHost dialogs, Func<bool> zoomIsRenaming,
            Action saveWindow, Action restart, Func<GitHubRelease> findRelease = null)
        {
            this.dialogs = dialogs;
            this.zoomIsRenaming = zoomIsRenaming;
            this.saveWindow = saveWindow;
            this.restart = restart;
            this.findRelease = findRelease ?? FindRelease;
            hint = (Button)window.FindName("PatchUpdateNotice");
            hint.Click += async delegate { await InstallAvailable(); };
            dialogs.Changed += delegate { window.Dispatcher.BeginInvoke(new Action(ShowImportantWhenReady)); };
            window.Closed += delegate { closed = true; };
        }

        internal async Task Check(bool interactive)
        {
            if (closed || installing)
                return;
            interactiveCheck |= interactive;
            if (checking)
                return;

            checking = true;
            try
            {
                var release = await Task.Run(findRelease);
                if (closed || installing)
                    return;

                latest = release;
                var update = Available;
                announcing = update != null && update.IsImportant;
                RefreshText();
                ShowImportantWhenReady();
                if (update == null && interactiveCheck && !dialogs.IsOpen)
                    Notify("UpdateCurrent", Program.AppVersion);
            }
            catch (Exception error)
            {
                if (!UpdateInstaller.IsUpdateError(error))
                    throw;
                string detail = DescribeFailure(error);
                if (!closed && !installing && interactiveCheck && !dialogs.IsOpen)
                    Notify("UpdateUnavailable", Localize.Get("UpdateCheckFailure"), detail, Program.UpdatePageUrl);
            }
            finally
            {
                interactiveCheck = false;
                checking = false;
            }
        }

        internal void RefreshText()
        {
            var available = Available;
            hint.Visibility = available != null && !available.IsImportant ? Visibility.Visible : Visibility.Collapsed;
            if (hint.Visibility == Visibility.Visible)
                hint.Content = Localize.Format("PatchUpdateHint", available.Version);
        }

        internal void ShowImportantWhenReady()
        {
            if (closed || !announcing || installing || !dialogs.CanOfferUpdate || zoomIsRenaming())
                return;

            announcing = false;
            ReleaseInfoDialog.Show(dialogs, Localize.Get("ImportantUpdateTitle"),
                Localize.Format("ImportantUpdateMessage", latest.Version), latest.Version, latest.Notes,
                Localize.Get("UpdateInstallRestart"), async delegate { await InstallAvailable(); });
        }

        private async Task InstallAvailable()
        {
            var update = Available;
            if (closed || update == null || installing || !dialogs.CanOfferUpdate)
                return;

            installing = true;
            var progress = Program.Load<Border>("Notice.xaml");
            var message = (TextBlock)progress.FindName("NoticeText");
            ((TextBlock)progress.FindName("NoticeTitle")).Text = Localize.Get("CheckUpdates");
            ((Button)progress.FindName("CancelNotice")).Visibility = Visibility.Collapsed;
            ((Button)progress.FindName("AcceptNotice")).Visibility = Visibility.Collapsed;
            message.Text = Localize.Format("UpdateDownloading", update.Version);
            dialogs.IsBusy = true;
            dialogs.Show(progress, null);

            try
            {
                var installer = new UpdateInstaller(UpdateInstaller.RunningExecutable);
                await Task.Run(() => installer.Stage(update));
                message.Text = Localize.Get("UpdateRestarting");
                while (zoomIsRenaming())
                    await Task.Delay(150);

                saveWindow();
                installer.Start(update);
                dialogs.IsBusy = false;
                restart();
            }
            catch (Exception error)
            {
                if (!UpdateInstaller.IsUpdateError(error))
                    throw;
                dialogs.IsBusy = false;
                dialogs.Close();
                Notify("UpdateUnavailable", Localize.Get("UpdatePreparationFailure"), DescribeFailure(error), Program.UpdatePageUrl);
            }
            finally
            {
                installing = false;
                dialogs.IsBusy = false;
            }
        }

        internal void ShowAbout()
        {
            bool hasReleaseNotes = latest != null && !string.IsNullOrWhiteSpace(latest.Notes);
            string summary = Localize.Format("VersionLabel", Program.AppVersion) + "\n\n" + Localize.Get("AboutDetails");
            ReleaseInfoDialog.Show(dialogs, Localize.Get("About"), summary,
                hasReleaseNotes ? latest.Version : Program.AppVersion,
                hasReleaseNotes ? latest.Notes : Localize.Get("EmbeddedReleaseNotes"), includeLicense: true);
        }

        private void Notify(string key, params object[] values)
        {
            dialogs.Notify(Localize.Get("CheckUpdates"), Localize.Format(key, values));
        }

        internal static string DescribeFailure(Exception error)
        {
            var network = error as WebException;
            if (network != null)
            {
                using (var response = network.Response as HttpWebResponse)
                {
                    if (response != null)
                        return response.StatusCode == HttpStatusCode.NotFound
                            ? Localize.Get("UpdateReleaseNotReachable")
                            : Localize.Format("UpdateHttpFailure", (int)response.StatusCode);
                }
                if (network.Status == WebExceptionStatus.SecureChannelFailure || network.Status == WebExceptionStatus.TrustFailure)
                    return Localize.Get("UpdateTlsFailure");
                if (network.Status == WebExceptionStatus.Timeout)
                    return Localize.Get("UpdateNetworkTimeout");
                return Localize.Get("UpdateNetworkFailure");
            }
            if (error is InvalidDataException || error is SerializationException)
                return Localize.Get("UpdateVerificationFailure");
            if (Program.IsFileError(error))
                return Program.DescribeFileError(error);
            var windowsError = error as Win32Exception;
            return windowsError != null
                ? Localize.Format("UpdateProcessFailure", windowsError.NativeErrorCode)
                : Localize.Get("UpdateInstallFailed");
        }

        private static GitHubRelease FindRelease()
        {
            return GitHubUpdate.Check(Program.UpdatePageUrl, Program.AppVersion);
        }
    }
}
