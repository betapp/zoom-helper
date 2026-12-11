using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Reflection;
using System.Threading;
using System.Windows;

namespace ZoomHelper
{
    internal sealed class UpdateInstaller
    {
        private const string StageName = ".zoom-helper-update";
        private const string ApplyArgument = "--apply-update";
        private const string RestartArgument = "--update-restart";
        private const int WaitMilliseconds = 30000;
        private readonly string executable;
        private readonly string directory;
        private string Candidate { get { return Path.Combine(directory, "Pending.exe"); } }
        private string Worker { get { return Path.Combine(directory, "Install.exe"); } }
        private string Backup { get { return Path.Combine(directory, "Previous.exe"); } }

        internal UpdateInstaller(string executable)
        {
            this.executable = executable;
            directory = Path.Combine(Path.GetDirectoryName(executable), StageName);
        }

        internal static string RunningExecutable
        {
            get { return Assembly.GetEntryAssembly().Location; }
        }

        internal void Stage(GitHubUpdate update)
        {
            Directory.CreateDirectory(directory);
            update.Download(Candidate);
            AtomicFile.Write(Worker, File.Exists(Worker), stream =>
            {
                using (var source = File.OpenRead(executable))
                    source.CopyTo(stream);
            });
        }

        internal void Start(GitHubUpdate update)
        {
            using (var current = Process.GetCurrentProcess())
            {
                var arguments = string.Join(" ", ApplyArgument, current.Id.ToString(CultureInfo.InvariantCulture),
                    current.StartTime.ToUniversalTime().Ticks.ToString(CultureInfo.InvariantCulture),
                    Quote(Path.GetFileName(executable)), update.Version.ToString(), update.Digest,
                    Localize.Language ?? "en");
                Launch(Worker, arguments).Dispose();
            }
        }

        internal static bool RunWorker(string[] args)
        {
            if (args.Length == 0 || args[0] != ApplyArgument)
                return false;

            int parentId;
            long parentStarted;
            Version version;
            if (args.Length != 7 || !int.TryParse(args[1], out parentId) || parentId <= 0 ||
                !long.TryParse(args[2], out parentStarted) || parentStarted <= 0 ||
                args[3].IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || !Path.GetExtension(args[3]).Equals(".exe", StringComparison.OrdinalIgnoreCase) ||
                !Version.TryParse(args[4], out version) || !GitHubUpdate.IsDigest(args[5]))
                return true;

            string stage = Path.GetDirectoryName(RunningExecutable);
            if (Path.GetFileName(stage) != StageName)
                return true;

            Localize.SetLanguage(args[6], new ResourceDictionary());
            var installer = new UpdateInstaller(Path.Combine(Path.GetDirectoryName(stage), args[3]));
            bool parentExited = false;
            bool replaced = false;
            try
            {
                WaitForParent(parentId, parentStarted);
                parentExited = true;
                string signal = Guid.NewGuid().ToString("N");
                using (var ready = new EventWaitHandle(false, EventResetMode.ManualReset, EventName(signal)))
                {
                    Process child = null;
                    WithInstanceLock(() =>
                    {
                        installer.Replace(version, args[5]);
                        replaced = true;
                        try { child = Launch(installer.executable, RestartArgument + " " + signal); }
                        catch (Win32Exception) { }
                        catch (InvalidOperationException) { }
                    });

                    if (child != null)
                    {
                        using (child)
                        {
                            if (WaitForStartup(child, ready))
                                return true;
                        }
                    }
                }

                WithInstanceLock(() =>
                {
                    GitHubUpdate.VerifyFile(installer.executable, version, args[5]);
                    installer.Restore();
                    Launch(installer.executable, RestartArgument).Dispose();
                });
                Report(Localize.Get("UpdateRestored"));
            }
            catch (Exception error)
            {
                if (!IsUpdateError(error))
                    throw;
                if (parentExited && !replaced && File.Exists(installer.executable))
                {
                    try { Launch(installer.executable, RestartArgument).Dispose(); }
                    catch (Win32Exception) { }
                }
                Report(replaced
                    ? Localize.Format("UpdateRestartFailed", installer.Backup)
                    : Localize.Get("UpdateInstallFailed"));
            }

            return true;
        }

        internal void Replace(Version version, string digest)
        {
            GitHubUpdate.VerifyFile(Candidate, version, digest);
            if (GitHubUpdate.FileVersion(executable) >= version)
                throw new InvalidDataException("A newer executable is already installed.");

            File.Delete(Backup);
            AtomicFile.ReplaceWithBackup(Candidate, executable, Backup);
        }

        internal void Restore()
        {
            AtomicFile.Write(executable, File.Exists(executable), stream =>
            {
                using (var source = File.OpenRead(Backup))
                    source.CopyTo(stream);
            });
        }

        internal static bool IsRestart(string[] args)
        {
            return args.Length > 0 && args[0] == RestartArgument;
        }

        internal static void SignalReady(string[] args)
        {
            Guid token;
            if (!IsRestart(args) || args.Length != 2 || !Guid.TryParseExact(args[1], "N", out token))
                return;

            EventWaitHandle ready;
            if (EventWaitHandle.TryOpenExisting(EventName(token.ToString("N")), out ready))
            {
                using (ready)
                    ready.Set();
            }
        }

        internal static bool WaitForMutex(Mutex instance)
        {
            try { return instance.WaitOne(WaitMilliseconds); }
            catch (AbandonedMutexException) { return true; }
        }

        internal static bool IsUpdateError(Exception error)
        {
            return Program.IsFileError(error) || error is InvalidDataException || error is WebException ||
                error is TimeoutException || error is Win32Exception || error is InvalidOperationException;
        }

        private static void WaitForParent(int id, long started)
        {
            Process parent;
            try { parent = Process.GetProcessById(id); }
            catch (ArgumentException) { return; }
            using (parent)
            {
                if (!parent.HasExited && parent.StartTime.ToUniversalTime().Ticks == started &&
                    !parent.WaitForExit(WaitMilliseconds))
                    throw new TimeoutException("The old app did not close in time.");
            }
        }

        private static void WithInstanceLock(Action action)
        {
            using (var instance = new Mutex(false, Program.InstanceMutex))
            {
                if (!WaitForMutex(instance))
                    throw new TimeoutException("The app is still running.");
                try { action(); }
                finally { instance.ReleaseMutex(); }
            }
        }

        private static bool WaitForStartup(Process child, EventWaitHandle ready)
        {
            var elapsed = Stopwatch.StartNew();
            while (!ready.WaitOne(100))
            {
                if (child.HasExited)
                    return false;
                if (elapsed.ElapsedMilliseconds >= WaitMilliseconds)
                    throw new TimeoutException("The updated app did not report readiness.");
            }
            return true;
        }

        private static Process Launch(string path, string arguments)
        {
            var process = Process.Start(new ProcessStartInfo(path, arguments)
            {
                UseShellExecute = false,
                WorkingDirectory = Path.GetDirectoryName(path)
            });
            if (process == null)
                throw new InvalidOperationException("The app process could not start.");
            return process;
        }

        private static void Report(string message)
        {
            MessageBox.Show(message, Localize.Get("UpdateDialogTitle"), MessageBoxButton.OK, MessageBoxImage.Warning);
        }

        private static string Quote(string value)
        {
            return "\"" + value + "\"";
        }

        private static string EventName(string token)
        {
            return @"Local\ZoomHelperUpdateReady-" + token;
        }
    }
}
