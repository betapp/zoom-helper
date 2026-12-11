using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;

namespace ZoomHelper.Tests
{
    internal static class TestRunner
    {
        private static int passed;
        private static int failed;

        [STAThread]
        private static int Main()
        {
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            Localize.SetLanguage("en", app.Resources);
            app.Resources.MergedDictionaries.Add(Program.Load<ResourceDictionary>("Theme.xaml"));

            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());

            ContactTests.Run();
            ProfileTests.Run();
            ZoomTests.Run();
            WindowTests.Run();
            UpdateTests.Run();

            app.Shutdown();
            Console.WriteLine("{0} passed, {1} failed.", passed, failed);
            return failed == 0 ? 0 : 1;
        }

        internal static void Run(string name, Action test)
        {
            try
            {
                test();
                Console.WriteLine("PASS  " + name);
                passed++;
            }
            catch (Exception error)
            {
                Console.Error.WriteLine("FAIL  " + name + Environment.NewLine + error);
                failed++;
            }
        }

        internal static void Wait(Task task)
        {
            if (!task.IsCompleted)
            {
                var dispatcher = Dispatcher.CurrentDispatcher;
                var frame = new DispatcherFrame();
                var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
                timer.Tick += delegate { frame.Continue = false; };
                task.ContinueWith(_ => dispatcher.BeginInvoke(new Action(() => frame.Continue = false)));
                timer.Start();
                try { Dispatcher.PushFrame(frame); }
                finally { timer.Stop(); }
            }

            Assert.True(task.IsCompleted, "The dispatcher operation must finish within five seconds.");
            task.GetAwaiter().GetResult();
        }
    }

    internal static class Assert
    {
        internal static void True(bool condition, string message)
        {
            if (!condition)
                throw new InvalidOperationException(message);
        }

        internal static void Equal<T>(T expected, T actual, string message)
        {
            if (!EqualityComparer<T>.Default.Equals(expected, actual))
                throw new InvalidOperationException(string.Format("{0} Expected {1}; got {2}.", message, expected, actual));
        }

        internal static void Sequence<T>(IEnumerable<T> expected, IEnumerable<T> actual, string message)
        {
            if (!expected.SequenceEqual(actual))
                throw new InvalidOperationException(message + " Got: " + string.Join(", ", actual));
        }

        internal static void Throws<T>(Action action, string message) where T : Exception
        {
            try { action(); }
            catch (T) { return; }
            throw new InvalidOperationException(message + " Expected " + typeof(T).Name + ".");
        }
    }

    internal sealed class TestFolder : IDisposable
    {
        internal readonly string Path;

        internal TestFolder()
        {
            Path = Directory.CreateDirectory(System.IO.Path.Combine(System.IO.Path.GetTempPath(),
                "zoom-helper-tests-" + Guid.NewGuid().ToString("N"))).FullName;
        }

        internal string File(string name)
        {
            return System.IO.Path.Combine(Path, name);
        }

        public void Dispose()
        {
            Directory.Delete(Path, true);
        }
    }
}
