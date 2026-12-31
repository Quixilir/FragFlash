using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Threading;

namespace FragFlash
{
    /// <summary>
    /// Notices music kits that arrive in the Downloads folder after the user went looking for one.
    /// Kits are shared through many websites, so this works with all of them.
    /// </summary>
    public sealed class DownloadWatcher
    {
        private static readonly Guid Downloads = new("374DE290-123F-4565-9164-39C4925E467B");
        private static readonly TimeSpan Limit = TimeSpan.FromMinutes(30);

        private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(1.5) };
        private readonly Dictionary<string, long> sizes = new(StringComparer.OrdinalIgnoreCase);
        private readonly string folder;
        private HashSet<string> known;
        private DateTime until;
        private bool busy;

        public DownloadWatcher(string folder = null)
        {
            this.folder = folder ?? Find();
            timer.Tick += (_, _) => Check();
        }

        public event Action<string> Found;
        public event Action Stopped;

        public bool Start()
        {
            if (!Directory.Exists(folder)) return false;
            known = new HashSet<string>(Snapshot());
            sizes.Clear();
            until = DateTime.UtcNow + Limit;
            timer.Start();
            return true;
        }

        public void Stop()
        {
            timer.Stop();
            Stopped?.Invoke();
        }

        // The time is part of the entry, so downloading the same name again also counts.
        private IEnumerable<string> Snapshot() => Directory.EnumerateFiles(folder, "*.zip").Select(Entry);
        private static string Entry(string path) => path + "|" + File.GetLastWriteTimeUtc(path).Ticks;

        private void Check()
        {
            if (busy) return;
            if (DateTime.UtcNow > until)
            {
                Stop();
                return;
            }
            busy = true;
            try
            {
                foreach (string path in Directory.GetFiles(folder, "*.zip"))
                {
                    if (known.Contains(Entry(path))) continue;
                    // Wait until the browser has finished writing.
                    long size = new FileInfo(path).Length;
                    bool steady = size > 0 && sizes.TryGetValue(path, out long before) && before == size;
                    sizes[path] = size;
                    if (!steady || !TryRead(path, out bool isKit)) continue;
                    known.Add(Entry(path));
                    if (isKit) Found?.Invoke(path);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Logger.LogError("Downloads could not be checked", ex);
            }
            finally { busy = false; }
        }

        /// <summary>False while the file is still in use.</summary>
        private static bool TryRead(string path, out bool isKit)
        {
            isKit = false;
            try
            {
                using ZipArchive archive = ZipFile.OpenRead(path);
                isKit = archive.GetEntry(KitStore.KitFile) != null;
                return true;
            }
            catch (InvalidDataException) { return true; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
        }

        private static string Find()
        {
            try { return SHGetKnownFolderPath(Downloads, 0, IntPtr.Zero); }
            catch (Exception) { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads"); }
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, PreserveSig = false)]
        private static extern string SHGetKnownFolderPath([MarshalAs(UnmanagedType.LPStruct)] Guid id, uint flags, IntPtr token);
    }
}
