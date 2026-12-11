using System;
using System.IO;
using System.IO.Compression;
using System.Reflection;

namespace ZoomHelper
{
    internal static class Launcher
    {
        [STAThread]
        private static void Main(string[] args)
        {
            // The raw Framework compiler otherwise keeps the legacy TLS defaults.
            AppContext.SetSwitch("Switch.System.Net.DontEnableSchUseStrongCrypto", false);
            AppContext.SetSwitch("Switch.System.Net.DontEnableSystemDefaultTlsVersions", false);

            Assembly app;
            using (var buffer = new MemoryStream())
            using (var payload = typeof(Launcher).Assembly.GetManifestResourceStream("ZoomHelper.Payload"))
            using (var decompressed = new GZipStream(payload, CompressionMode.Decompress))
            {
                decompressed.CopyTo(buffer);
                app = Assembly.Load(buffer.ToArray());
            }

            var start = (Action<string[]>)Delegate.CreateDelegate(typeof(Action<string[]>), app.EntryPoint);
            start(args);
        }
    }
}