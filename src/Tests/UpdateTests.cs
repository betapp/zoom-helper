using System;
using System.IO;
using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace ZoomHelper.Tests
{
    internal static class UpdateTests
    {
        private const string Project = Program.UpdatePageUrl;
        private const string Tag = "v2.10.10.0";

        internal static void Run()
        {
            TestRunner.Run("Updates compare numeric versions and select the official EXE", LatestRelease);
            TestRunner.Run("Updates support the renamed release EXE and older releases", ReleaseAssetNames);
            TestRunner.Run("The update notice and manual check open the release notes before installing", UpdateDialogEntryPoints);
            TestRunner.Run("The update dialog keeps its release notes visible during download", DownloadProgress);
            TestRunner.Run("Installing an update waits only a limited time for a Zoom rename", RenameTimeout);
            TestRunner.Run("Update failures distinguish TLS, verification, and local Windows errors", UpdateFailureDetails);
            TestRunner.Run("Updates reject malformed metadata and unexpected download hosts", RejectUnexpectedRelease);
            TestRunner.Run("A verified update preserves a recoverable executable and its profile", ReplaceAndRestore);
            TestRunner.Run("A bad digest or locked EXE prevents an update replacement", RejectUnsafeReplacement);
        }

        private static void LatestRelease()
        {
            string release = ReleaseDocument(Project, new string('a', 64));
            var candidate = Read(release, new Version(2, 10, 9, 0)).Update;
            Assert.Equal(new Version(2, 10, 10, 0), candidate.Version, "Compare 10 numerically with 9.");
            Assert.Equal(new string('a', 64), candidate.Digest, "Read the expected digest.");
            Assert.True(!candidate.IsImportant, "A routine patch appears inline.");
            Assert.True(Read(release, new Version(2, 9, 0, 0)).Update.IsImportant, "A newer minor version is important.");
            string urgent = release.Replace("{\"tag_name\"", "{\"body\":\"<!-- zoom-helper:important -->\",\"tag_name\"");
            Assert.True(Read(urgent, new Version(2, 10, 9, 0)).Update.IsImportant, "The release can flag an urgent patch.");
            var latest = Read(urgent, candidate.Version);
            Assert.True(latest.Update == null, "Do not reinstall the same version.");
            Assert.True(latest.Notes.Contains("zoom-helper:important"), "Keep release notes even when the version is current.");
            Assert.True(Read(release, new Version(2, 11, 0, 0)).Update == null, "Do not downgrade.");
        }

        private static void ReleaseAssetNames()
        {
            var installed = new Version(2, 10, 9, 0);
            string digest = new string('a', 64);
            string legacyDigest = new string('b', 64);
            string both = ReleaseDocument(Project, digest, legacyDigest);
            Assert.Equal(digest, Read(both, installed).Update.Digest, "Prefer the renamed asset when both names are available.");

            string legacy = ReleaseDocument(Project, legacyDigest).Replace("Zoom-Phone-Helper.exe", "Zoom-Helper.exe");
            Assert.Equal(legacyDigest, Read(legacy, installed).Update.Digest, "Accept releases that use the legacy asset name.");

            string duplicate = both.Replace("Zoom-Helper.exe", "Zoom-Phone-Helper.exe");
            Assert.Throws<InvalidDataException>(() => Read(duplicate, installed), "Require a unique asset for the chosen name.");
        }

        private static void UpdateDialogEntryPoints()
        {
            Window window = Program.Load<Window>("Directory.xaml");
            try
            {
                var dialogs = new DialogHost(window);
                var notice = (Button)window.FindName("PatchUpdateNotice");
                var dialogContent = (ContentControl)window.FindName("DialogContent");
                string release = ReleaseDocument(Project, new string('a', 64));
                release = release.Replace("{\"tag_name\"", "{\"body\":\"### Changes\\n\\n- **Fixed** a bug.\",\"tag_name\"");
                var candidate = Read(release, new Version(2, 10, 9, 0));
                var prompt = new UpdatePrompt(window, dialogs, () => false, () => { },
                    () => { throw new InvalidOperationException("Startup must not install an update."); }, () => candidate);

                TestRunner.Wait(prompt.Check(false));
                Assert.Equal(Visibility.Visible, notice.Visibility, "A patch shows the inline action.");
                Assert.True(!dialogs.IsOpen, "A normal patch does not open a dialog.");

                notice.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                var patchDialog = (FrameworkElement)dialogContent.Content;
                Assert.True(patchDialog != null, "The patch notice opens a confirmation dialog.");
                Assert.Equal(Localize.Get("UpdateAvailableTitle"), ((TextBlock)patchDialog.FindName("ReleaseTitle")).Text,
                    "The patch dialog names the available update.");
                Assert.Equal("Update", ((Button)patchDialog.FindName("AcceptRelease")).Content,
                    "The primary action is labeled Update.");
                Assert.Equal(2, ((FlowDocumentScrollViewer)patchDialog.FindName("NotesBody")).Document.Blocks.Count,
                    "The dialog shows the patch notes before the download.");
                dialogs.Close();

                TestRunner.Wait(prompt.Check(true));
                Assert.True(dialogs.IsOpen, "Manually checking opens the patch dialog immediately.");
                dialogs.Close();

                candidate = Read(release, candidate.Version);
                TestRunner.Wait(prompt.Check(true));
                var currentDialog = (FrameworkElement)dialogContent.Content;
                Assert.Equal("Update", ((TextBlock)currentDialog.FindName("NoticeTitle")).Text,
                    "The update check result uses the short dialog title.");
                dialogs.Close();

                candidate = Read(release, new Version(2, 9, 0, 0));
                dialogs.Notify("Active dialog", "Complete the current action first.");
                object activeDialog = dialogContent.Content;
                TestRunner.Wait(prompt.Check(false));
                Assert.Equal(activeDialog, dialogContent.Content, "An active dialog stays in place.");
                dialogs.Close();
                TestRunner.Wait(window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle).Task);
                var updateDialog = (FrameworkElement)dialogContent.Content;
                Assert.True(updateDialog != null, "The important update opens after the active dialog closes.");
                Assert.Equal(Localize.Get("ImportantUpdateTitle"), ((TextBlock)updateDialog.FindName("ReleaseTitle")).Text,
                    "Important updates have a dedicated dialog.");
                Assert.Equal(2, ((FlowDocumentScrollViewer)updateDialog.FindName("NotesBody")).Document.Blocks.Count,
                    "The update dialogue formats the heading and list from GitHub.");
                Assert.Equal(Visibility.Collapsed, notice.Visibility, "The important update uses the dialog.");

                dialogs.Close();
                var picker = new Border();
                dialogs.Show(picker, null, allowsUpdate: true);
                TestRunner.Wait(prompt.Check(false));
                Assert.True(!ReferenceEquals(picker, dialogContent.Content), "The startup picker can show an important update.");
                dialogs.Close();
                Assert.Equal(picker, dialogContent.Content, "Dismissing the update restores the startup picker.");
            }
            finally { window.Close(); }
        }

        private static void DownloadProgress()
        {
            Window window = Program.Load<Window>("Directory.xaml");
            try
            {
                var dialogs = new DialogHost(window);
                var dialogContent = (ContentControl)window.FindName("DialogContent");
                var installation = new TaskCompletionSource<bool>();
                Action<string> showStatus = null;
                int installRequests = 0;
                var version = new Version(2, 11, 0, 3);
                string downloading = Localize.Format("UpdateDownloading", version);
                ReleaseInfoDialog.Show(dialogs, Localize.Get("UpdateAvailableTitle"), "", version, "- New release",
                    status =>
                    {
                        installRequests++;
                        showStatus = status;
                        status(downloading);
                        return installation.Task;
                    });

                var view = (FrameworkElement)dialogContent.Content;
                var accept = (Button)view.FindName("AcceptRelease");
                var cancel = (Button)view.FindName("CancelRelease");
                var progress = (FrameworkElement)view.FindName("UpdateProgress");
                var bar = (ProgressBar)view.FindName("DownloadProgressBar");
                var statusText = (TextBlock)view.FindName("UpdateProgressText");
                Assert.Equal(Visibility.Collapsed, progress.Visibility, "Progress is hidden before confirmation.");
                accept.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.Equal(Visibility.Visible, progress.Visibility, "Progress appears when the download starts.");
                Assert.True(bar.IsIndeterminate && !accept.IsEnabled && !cancel.IsEnabled,
                    "The download animates the bar and prevents duplicate actions.");
                accept.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.Equal(1, installRequests, "A repeated click cannot start a second download.");
                Assert.Equal(downloading, statusText.Text, "The dialog explains what the progress bar represents.");
                Assert.Equal(view, dialogContent.Content, "The release notes remain in the same dialog.");

                string restarting = Localize.Get("UpdateRestarting");
                showStatus(restarting);
                Assert.Equal(restarting, statusText.Text, "The progress status changes when preparing to restart.");
                installation.SetResult(true);
            }
            finally { window.Close(); }
        }

        private static void RenameTimeout()
        {
            int checks = 0;
            TestRunner.Wait(UpdatePrompt.WaitForZoomRename(() => checks++ == 0, TimeSpan.FromSeconds(2)));
            Assert.Equal(2, checks, "Proceed when the active rename finishes.");
            Assert.Throws<TimeoutException>(() =>
                TestRunner.Wait(UpdatePrompt.WaitForZoomRename(() => true, TimeSpan.Zero)),
                "Abort before replacing the app if Zoom keeps renaming past the deadline.");
        }

        private static void UpdateFailureDetails()
        {
            Assert.Equal(Localize.Get("UpdateTlsFailure"),
                UpdatePrompt.DescribeFailure(new WebException("TLS", WebExceptionStatus.SecureChannelFailure)),
                "Explain a TLS failure instead of reporting a bad download.");
            Assert.Equal(Localize.Get("UpdateVerificationFailure"),
                UpdatePrompt.DescribeFailure(new InvalidDataException()),
                "Report the failed verification.");
            Assert.Equal(Localize.Get("UpdateNetworkTimeout"),
                UpdatePrompt.DescribeFailure(new WebException("Timeout", WebExceptionStatus.Timeout)),
                "A stalled connection is reported as a download timeout.");
            Assert.Equal(Localize.Get("UpdateRenameTimeout"),
                UpdatePrompt.DescribeFailure(new TimeoutException()), "Explain that Zoom is still renaming.");
            Assert.Equal(Localize.Get("FileAccessDenied"),
                UpdatePrompt.DescribeFailure(new UnauthorizedAccessException()),
                "Explain a local permission error.");
        }

        private static void RejectUnexpectedRelease()
        {
            var installed = new Version(2, 10, 9, 0);
            string release = ReleaseDocument(Project, new string('a', 64));
            Assert.Throws<InvalidDataException>(() => Read(release.Replace("sha256:", ""), installed), "Require a SHA-256 digest.");
            Assert.Throws<InvalidDataException>(() => Read(ReleaseDocument("https://example.org", new string('a', 64)), installed),
                "Require a download belonging to the configured project.");
            Assert.Throws<InvalidDataException>(() => Read(release.Replace("false", "true"), installed), "Reject a prerelease.");
            Assert.True(!GitHubUpdate.IsDownloadHost(new Uri("http://release-assets.githubusercontent.com/asset")), "Do not allow HTTP.");
            Assert.True(!GitHubUpdate.IsDownloadHost(new Uri("https://github.com.example.org/asset")), "Do not allow lookalike hosts.");
        }

        private static void ReplaceAndRestore()
        {
            using (var folder = new TestFolder())
            {
                string executable = folder.File("Zoom-Phone-Helper.exe");
                string profile = folder.File("profile - sample.json");
                const string oldExe = "old executable fixture";
                const string profileData = "{ \"contacts\": [] }";
                File.WriteAllText(executable, oldExe);
                File.WriteAllText(profile, profileData);
                string candidate = CandidateFixture(folder);
                string digest = Digest(candidate);
                var installer = new UpdateInstaller(executable);

                installer.Replace(GitHubUpdate.FileVersion(candidate), digest);
                Assert.Equal(digest, Digest(executable), "Install only the verified executable.");
                Assert.Equal(profileData, File.ReadAllText(profile), "Keep profile data beside the executable.");

                installer.Restore();
                Assert.Equal(oldExe, File.ReadAllText(executable), "Restore the prior executable.");
                Assert.Equal(profileData, File.ReadAllText(profile), "Keep profile data when restoring the executable.");
            }
        }

        private static void RejectUnsafeReplacement()
        {
            using (var folder = new TestFolder())
            {
                string executable = folder.File("Zoom-Phone-Helper.exe");
                File.WriteAllText(executable, "unchanged");
                string candidate = CandidateFixture(folder);
                var installer = new UpdateInstaller(executable);
                var version = GitHubUpdate.FileVersion(candidate);
                Assert.Throws<InvalidDataException>(() => installer.Replace(version, new string('0', 64)), "Reject corrupt data.");
                using (File.Open(executable, FileMode.Open, FileAccess.Read, FileShare.Read))
                    Assert.Throws<IOException>(() => installer.Replace(version, Digest(candidate)), "Respect an open file lock.");
                Assert.Equal("unchanged", File.ReadAllText(executable), "Leave the original executable in place.");
            }
        }

        private static string CandidateFixture(TestFolder folder)
        {
            string candidate = folder.File(Path.Combine(".zoom-helper-update", "Pending.exe"));
            Directory.CreateDirectory(Path.GetDirectoryName(candidate));
            File.Copy(Assembly.GetExecutingAssembly().Location, candidate);
            return candidate;
        }

        private static GitHubRelease Read(string document, Version installed)
        {
            using (var stream = new MemoryStream(Encoding.UTF8.GetBytes(document)))
                return GitHubUpdate.ReadRelease(stream, new Uri(Project), installed);
        }

        private static string ReleaseDocument(string downloadProject, string digest, string legacyDigest = null)
        {
            string assets = ReleaseAsset(downloadProject, "Zoom-Phone-Helper.exe", digest);
            if (legacyDigest != null)
                assets += "," + ReleaseAsset(downloadProject, "Zoom-Helper.exe", legacyDigest);
            return "{\"tag_name\":\"" + Tag + "\",\"draft\":false,\"prerelease\":false,\"assets\":[" + assets + "]}";
        }

        private static string ReleaseAsset(string downloadProject, string name, string digest)
        {
            return "{\"name\":\"" + name + "\",\"size\":111104,\"digest\":\"sha256:" + digest + "\"," +
                "\"browser_download_url\":\"" + downloadProject + "/releases/download/" + Tag + "/" + name + "\"}";
        }

        private static string Digest(string file)
        {
            using (var stream = File.OpenRead(file))
            using (var sha256 = SHA256.Create())
                return BitConverter.ToString(sha256.ComputeHash(stream)).Replace("-", "");
        }
    }
}
