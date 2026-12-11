using System;
using System.IO;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Runtime.Serialization;
using System.Threading;
using System.Text;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Markup;

[assembly: System.Reflection.AssemblyTitle("Zoom Phone Helper")]
[assembly: System.Reflection.AssemblyProduct("Zoom Phone Helper")]
[assembly: System.Reflection.AssemblyDescription("Match Zoom dial-in participants by their last four available phone digits")]
[assembly: System.Reflection.AssemblyVersion("2.11.0.1")]
[assembly: System.Reflection.AssemblyFileVersion("2.11.0.1")]
[assembly: System.Reflection.AssemblyCopyright("© 2026 @mullewapp")]


namespace ZoomHelper
{
    internal static class Program
    {
        internal static readonly Version AppVersion = typeof(Program).Assembly.GetName().Version;
        internal const string UpdatePageUrl = "https://github.com/betapp/zoom-phone-helper";
        // Share the lock with earlier V2 builds.
        internal const string InstanceMutex = @"Local\ZoomPhoneHelperV2";

        [STAThread]
        private static void Main(string[] args)
        {
            if (UpdateInstaller.RunWorker(args))
                return;

            bool first;
            using (var instance = new Mutex(true, InstanceMutex, out first))
            {
                if (!first && (!UpdateInstaller.IsRestart(args) || !UpdateInstaller.WaitForMutex(instance)))
                {
                    ActivateExisting();
                    return;
                }

                try
                {
                    Run(args);
                }
                finally
                {
                    instance.ReleaseMutex();
                }
            }
        }

        private static void Run(string[] args)
        {
            string folder = AppDomain.CurrentDomain.BaseDirectory;
            var store = new ContactStore(folder);
            var app = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
            Localize.SetLanguage("en", app.Resources);
            app.Resources.MergedDictionaries.Add(Load<ResourceDictionary>("Theme.xaml"));

            var main = new DirectoryWindow(store);

            main.Window.Loaded += async delegate
            {
                main.Start(folder);
                await main.CheckForUpdatesOnStartup();
            };
            if (UpdateInstaller.IsRestart(args))
                main.Window.ContentRendered += delegate { UpdateInstaller.SignalReady(args); };
            app.MainWindow = main.Window;
            app.Run(main.Window);
        }

        private static void ActivateExisting()
        {
            using (Process current = Process.GetCurrentProcess())
            {
                foreach (Process process in Process.GetProcessesByName(current.ProcessName))
                {
                    using (process)
                    {
                        if (process.Id == current.Id || process.SessionId != current.SessionId)
                            continue;
                        IntPtr handle = process.MainWindowHandle;
                        if (handle == IntPtr.Zero)
                            continue;
                        if (IsIconic(handle))
                            ShowWindowAsync(handle, 9);
                        SetForegroundWindow(handle);
                    }
                }
            }
        }

        [DllImport("user32.dll")]
        private static extern bool ShowWindowAsync(IntPtr window, int command);

        [DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(IntPtr window);

        [DllImport("user32.dll")]
        private static extern bool IsIconic(IntPtr window);

        internal static bool IsFileError(Exception error)
        {
            return error is IOException || error is UnauthorizedAccessException || error is SerializationException ||
                error is FormatException || error is DecoderFallbackException;
        }

        internal static string DescribeFileError(Exception error)
        {
            if (error is UnauthorizedAccessException)
                return Localize.Get("FileAccessDenied");
            if (error is FileNotFoundException || error is DirectoryNotFoundException)
                return Localize.Get("FileOrFolderMissing");
            if (error is IOException)
                return Localize.Format("FileIoError", error.HResult.ToString("X8", CultureInfo.InvariantCulture));
            return Localize.Get("InvalidFileContents");
        }

        internal static T Load<T>(string resource)
        {
            using (var stream = typeof(Program).Assembly.GetManifestResourceStream(resource))
                return (T)XamlReader.Load(stream);
        }

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr handle, int attribute, ref int value, int size);

        internal static void UseDarkCaption(Window window)
        {
            window.SourceInitialized += delegate
            {
                var handle = new WindowInteropHelper(window).Handle;
                int enabled = 1;
                DwmSetWindowAttribute(handle, 20, ref enabled, sizeof(int));
            };
        }
    }
}
