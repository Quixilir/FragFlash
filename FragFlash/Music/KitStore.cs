using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using Microsoft.VisualBasic.FileIO;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace FragFlash
{
    /// <summary>
    /// The music kits on disk. Each kit is a folder with kit.json, its audio and its artwork,
    /// so a kit keeps working when the original files are moved.
    /// </summary>
    public sealed class KitStore
    {
        public static readonly string[] AudioExtensions = { ".mp3", ".wav", ".m4a", ".aac", ".wma", ".flac" };
        public static readonly string[] ImageExtensions = { ".png", ".jpg", ".jpeg", ".bmp" };

        public const string KitFile = "kit.json";
        private const int MaximumFiles = 512;

        private readonly string root;

        public KitStore(string root)
        {
            this.root = root;
            Directory.CreateDirectory(root);
            foreach (string folder in Directory.GetDirectories(root).OrderBy(path => path, StringComparer.CurrentCultureIgnoreCase))
            {
                string file = Path.Combine(folder, KitFile);
                if (!File.Exists(file)) continue;
                try
                {
                    MusicKit kit = Parse(File.ReadAllText(file));
                    kit.Folder = folder;
                    kit.Name = Path.GetFileName(folder);
                    Kits.Add(kit);
                }
                catch (Exception ex)
                {
                    Logger.LogError($"Kit skipped: {folder}", ex);
                    Skipped.Add(Path.GetFileName(folder));
                }
            }
        }

        public List<MusicKit> Kits { get; } = new();
        public List<string> Skipped { get; } = new();

        public MusicKit Find(string name)
        {
            return Kits.Find(kit => string.Equals(kit.Name, name, StringComparison.OrdinalIgnoreCase));
        }

        public MusicKit Create(string name)
        {
            var kit = new MusicKit { Name = FreeName(name) };
            kit.Folder = Path.Combine(root, kit.Name);
            Directory.CreateDirectory(kit.Folder);
            Save(kit);
            Kits.Add(kit);
            return kit;
        }

        public void Save(MusicKit kit)
        {
            Files.WriteAtomically(Path.Combine(kit.Folder, KitFile), JsonConvert.SerializeObject(kit, Formatting.Indented));
        }

        public void Rename(MusicKit kit, string name)
        {
            name = CleanName(name);
            if (name == kit.Name) return;
            if (!string.Equals(name, kit.Name, StringComparison.OrdinalIgnoreCase)) name = FreeName(name);
            string target = Path.Combine(root, name);
            Directory.Move(kit.Folder, target);
            kit.Folder = target;
            kit.Name = name;
            Save(kit);
        }

        /// <summary>Moves the kit to the Recycle Bin.</summary>
        public void Delete(MusicKit kit)
        {
            FileSystem.DeleteDirectory(kit.Folder, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin);
            Kits.Remove(kit);
        }

        /// <summary>Copies a file into the kit and returns its name there.</summary>
        public static string AddFile(MusicKit kit, string source)
        {
            string name = Path.GetFileName(source);
            string target = Path.Combine(kit.Folder, name);
            if (string.Equals(Path.GetFullPath(source), Path.GetFullPath(target), StringComparison.OrdinalIgnoreCase)) return name;
            // The same file is often used for several events.
            if (File.Exists(target) && SameContent(source, target)) return name;
            target = FreePath(kit.Folder, name);
            File.Copy(source, target);
            return Path.GetFileName(target);
        }

        /// <summary>Removes audio and artwork that the kit no longer uses.</summary>
        public static void RemoveUnusedFiles(MusicKit kit)
        {
            var used = kit.AllTracks.Select(track => track.File).Append(kit.Artwork).ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (string file in Directory.GetFiles(kit.Folder))
            {
                string extension = Path.GetExtension(file).ToLowerInvariant();
                if (used.Contains(Path.GetFileName(file)) || !(AudioExtensions.Contains(extension) || ImageExtensions.Contains(extension))) continue;
                // A file that is still playing stays until next time.
                try { File.Delete(file); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            }
        }

        public static void Export(MusicKit kit, string zipPath)
        {
            string temporary = zipPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                using (ZipArchive archive = ZipFile.Open(temporary, ZipArchiveMode.Create))
                {
                    foreach (string name in kit.AllTracks.Select(track => track.File).Append(kit.Artwork)
                        .Where(name => !string.IsNullOrEmpty(name)).Distinct(StringComparer.OrdinalIgnoreCase))
                    {
                        string file = Path.Combine(kit.Folder, name);
                        if (File.Exists(file)) archive.CreateEntryFromFile(file, "audio/" + name, CompressionLevel.Fastest);
                    }
                    using var writer = new StreamWriter(archive.CreateEntry(KitFile).Open());
                    writer.Write(JsonConvert.SerializeObject(kit, Formatting.Indented));
                }
                File.Move(temporary, zipPath, true);
            }
            finally
            {
                try { File.Delete(temporary); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            }
        }

        /// <summary>Imports a kit saved by FragFlash or by CS-Jukebox V2. Slow: does not touch the list of kits.</summary>
        public MusicKit ReadPackage(string zipPath)
        {
            ValidateArchive(zipPath, MaximumFiles);
            using ZipArchive archive = ZipFile.OpenRead(zipPath);
            ZipArchiveEntry json = archive.GetEntry(KitFile)
                ?? throw new InvalidDataException("This ZIP is not a music kit. Overlay profiles are imported on the Kill overlay page.");
            if (json.Length > 4 * 1024 * 1024) throw new InvalidDataException("The kit description is too large.");
            MusicKit kit;
            using (var reader = new StreamReader(json.Open())) kit = Parse(reader.ReadToEnd());

            kit.Name = FreeName(string.IsNullOrWhiteSpace(kit.Name) ? Path.GetFileNameWithoutExtension(zipPath) : kit.Name);
            kit.Folder = Path.Combine(root, kit.Name);
            Directory.CreateDirectory(kit.Folder);
            try
            {
                // The ZIP may come from a stranger, so only known file types are unpacked,
                // and only by their bare names, straight into the kit's folder.
                foreach (ZipArchiveEntry entry in archive.Entries)
                {
                    string name = entry.FullName.Split('/', '\\')[^1];
                    string extension = Path.GetExtension(name).ToLowerInvariant();
                    if (!IsSafeName(name) || !(AudioExtensions.Contains(extension) || ImageExtensions.Contains(extension))) continue;
                    string target = Path.Combine(kit.Folder, name);
                    if (File.Exists(target)) continue;
                    using Stream source = entry.Open();
                    using var destination = new FileStream(target, FileMode.CreateNew, FileAccess.Write);
                    source.CopyTo(destination);
                }
                foreach (List<Track> tracks in kit.Tracks.Values)
                    tracks.RemoveAll(track => !IsSafeName(track.File) || !File.Exists(kit.PathOf(track)));
                if (!IsSafeName(kit.Artwork) || !File.Exists(Path.Combine(kit.Folder, kit.Artwork))) kit.Artwork = "";
                Save(kit);
                return kit;
            }
            catch
            {
                try { Directory.Delete(kit.Folder, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
                throw;
            }
        }

        /// <summary>Reads a kit in the current format, or in the format of CS-Jukebox V2.</summary>
        public static MusicKit Parse(string json)
        {
            JObject data = JObject.Parse(json);
            if (data["Tracks"] != null) return data.ToObject<MusicKit>().Normalize();

            var kit = new MusicKit { Name = (string)data["Name"] ?? "" };
            foreach ((string key, MusicEvent musicEvent) in new[]
            {
                ("mainMenuSong", MusicEvent.MainMenu), ("freezeSong", MusicEvent.FreezeTime), ("startSong", MusicEvent.RoundStart),
                ("bombSong", MusicEvent.BombPlanted), ("bombTenSecSong", MusicEvent.BombTenSeconds),
                ("roundTenSecSong", MusicEvent.RoundTenSeconds), ("MVPSong", MusicEvent.Mvp), ("winSong", MusicEvent.RoundWon),
                ("loseSong", MusicEvent.RoundLost), ("deathSong", MusicEvent.PlayerDeath)
            })
            {
                IEnumerable<JToken> songs = new[] { data[key] }.Concat(data[key + "s"] as JArray ?? new JArray());
                foreach (JObject song in songs.OfType<JObject>())
                {
                    string path = (string)song["Path"];
                    if (string.IsNullOrWhiteSpace(path)) continue;
                    kit.For(musicEvent).Add(new Track
                    {
                        File = path,
                        Volume = (int?)song["Volume"] ?? 100,
                        Start = (double?)song["Start"] ?? 0
                    });
                }
            }
            return kit.Normalize();
        }

        public static void ValidateArchive(string zipPath, int maximumFiles)
        {
            const long maximumFileBytes = 512L * 1024 * 1024;
            const long maximumTotalBytes = 1024L * 1024 * 1024;
            using ZipArchive archive = ZipFile.OpenRead(zipPath);
            if (archive.Entries.Count > maximumFiles) throw new InvalidDataException("The ZIP contains too many files.");
            long total = 0;
            foreach (ZipArchiveEntry entry in archive.Entries)
            {
                if (entry.Length > maximumFileBytes) throw new InvalidDataException("A file in the ZIP is larger than 512 MB.");
                total += entry.Length;
                if (total > maximumTotalBytes) throw new InvalidDataException("The ZIP unpacks to more than 1 GB.");
            }
        }

        public string FreeName(string name)
        {
            string clean = CleanName(name);
            string free = clean;
            for (int number = 2; Directory.Exists(Path.Combine(root, free)); number++) free = $"{clean} ({number})";
            return free;
        }

        /// <summary>Turns any text into a name that Windows accepts for a folder.</summary>
        public static string CleanName(string name)
        {
            char[] invalid = Path.GetInvalidFileNameChars();
            string clean = string.Concat((name ?? "").Select(c => invalid.Contains(c) ? ' ' : c));
            clean = string.Join(' ', clean.Split(' ', StringSplitOptions.RemoveEmptyEntries));
            if (clean.Length > 60) clean = clean.Substring(0, 60);
            clean = clean.Trim(' ', '.');
            string[] reserved = { "CON", "PRN", "AUX", "NUL" };
            string stem = clean.Split('.')[0].ToUpperInvariant();
            if (reserved.Contains(stem) || (stem.Length == 4 && (stem.StartsWith("COM") || stem.StartsWith("LPT")) && char.IsDigit(stem[3])))
                clean = "Kit " + clean;
            return clean == "" ? "My kit" : clean;
        }

        private static bool IsSafeName(string name)
        {
            return !string.IsNullOrWhiteSpace(name) && name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0 && name == name.Trim(' ', '.');
        }

        private static string FreePath(string folder, string name)
        {
            string path = Path.Combine(folder, name);
            for (int number = 2; File.Exists(path); number++)
                path = Path.Combine(folder, $"{Path.GetFileNameWithoutExtension(name)} ({number}){Path.GetExtension(name)}");
            return path;
        }

        private static bool SameContent(string first, string second)
        {
            using FileStream a = File.OpenRead(first), b = File.OpenRead(second);
            if (a.Length != b.Length) return false;
            byte[] bufferA = new byte[81920], bufferB = new byte[81920];
            int read;
            while ((read = a.ReadAtLeast(bufferA, bufferA.Length, false)) > 0)
            {
                b.ReadExactly(bufferB, 0, read);
                if (!bufferA.AsSpan(0, read).SequenceEqual(bufferB.AsSpan(0, read))) return false;
            }
            return true;
        }
    }
}
