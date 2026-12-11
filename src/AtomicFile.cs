using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.AccessControl;

namespace ZoomHelper
{
    internal static class AtomicFile
    {
        private const int UnableToRemoveReplaced = unchecked((int)0x80070497);
        private const int ReplaceExisting = 0x1;
        private const int WriteThrough = 0x8;

        internal static void Write(string path, bool replace, Action<Stream> write)
        {
            string temporary = Path.Combine(Path.GetDirectoryName(path), Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    write(stream);
                    stream.Flush(true);
                }

                if (replace)
                    ReplaceAtomically(temporary, path);
                else
                    File.Move(temporary, path);
            }
            finally
            {
                TryDelete(temporary);
            }
        }

        private static void ReplaceAtomically(string temporary, string path)
        {
            string backup = Path.ChangeExtension(temporary, ".backup.tmp");
            ReplaceWithBackup(temporary, path, backup);
            TryDelete(backup);
        }

        internal static void ReplaceWithBackup(string temporary, string path, string backup)
        {
            try
            {
                File.Replace(temporary, path, backup);
            }
            catch (IOException error)
            {
                if (File.Exists(backup))
                {
                    if (!File.Exists(path))
                        File.Move(backup, path);
                    throw;
                }

                // Windows leaves both files in place for this error. A same-volume rename
                // can still succeed when a sync provider rejects the replacement operation.
                if (error.HResult != UnableToRemoveReplaced || !File.Exists(path))
                    throw;

                File.Copy(path, backup);
                var access = new FileSecurity();
                access.SetSecurityDescriptorBinaryForm(
                    File.GetAccessControl(path, AccessControlSections.Access).GetSecurityDescriptorBinaryForm(),
                    AccessControlSections.Access);
                File.SetAccessControl(temporary, access);
                if (!MoveFileEx(temporary, path, ReplaceExisting | WriteThrough))
                {
                    int nativeError = Marshal.GetLastWin32Error();
                    throw new IOException("Could not replace the file.", unchecked((int)0x80070000) | nativeError);
                }
            }
        }

        internal static void TryDelete(string path)
        {
            try { File.Delete(path); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        [DllImport("kernel32.dll", EntryPoint = "MoveFileExW", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool MoveFileEx(string from, string to, int flags);
    }
}
