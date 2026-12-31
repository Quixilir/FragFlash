using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using Newtonsoft.Json;

namespace FragFlash
{
    /// <summary>Saves a profile with its pictures and sounds as one ZIP, and loads it again.</summary>
    public static class OverlayPackage
    {
        private const int MaximumFiles = 4000;
        private const string SettingsEntry = "overlay.json";
        private static readonly string[] SoundExtensions = { ".mp3", ".wav", ".m4a", ".aac", ".wma", ".ogg", ".flac" };

        public static void Export(KillOverlaySettings profile, string zipPath)
        {
            KillOverlaySettings copy = profile.Clone().Normalize();
            var files = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var pair in KillPictureLibrary.Scan(copy.PictureFolder))
            {
                string folder = pair.Key == OverlayFolders.Main ? "pictures/" : $"pictures/{pair.Key}/";
                foreach (string file in pair.Value) files[folder + Path.GetFileName(file)] = file;
            }

            var sounds = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            copy.MapSounds(path =>
            {
                if (path == "" || !File.Exists(path)) return "";
                if (!sounds.TryGetValue(path, out string name))
                {
                    // The number keeps files with the same name apart.
                    name = $"sounds/{sounds.Count + 1}_{Path.GetFileName(path)}";
                    sounds[path] = name;
                    files[name] = path;
                }
                return name;
            });
            if (files.Count >= MaximumFiles)
                throw new InvalidOperationException($"A shared profile can hold at most {MaximumFiles - 1} files.");

            // These only make sense on this computer.
            copy.PictureFolder = "";
            copy.LinkedKit = "";

            string temporary = zipPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                using (ZipArchive archive = ZipFile.Open(temporary, ZipArchiveMode.Create))
                {
                    foreach (var pair in files)
                        archive.CreateEntryFromFile(pair.Value, pair.Key, CompressionLevel.Fastest);
                    using var writer = new StreamWriter(archive.CreateEntry(SettingsEntry).Open());
                    writer.Write(JsonConvert.SerializeObject(copy, Formatting.Indented));
                }
                File.Move(temporary, zipPath, true);
            }
            finally
            {
                try { File.Delete(temporary); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            }
        }

        /// <summary>Unpacks a shared profile into a new folder below <paramref name="overlaysFolder"/>.</summary>
        public static KillOverlaySettings Import(string zipPath, string overlaysFolder, out string createdFolder)
        {
            KitStore.ValidateArchive(zipPath, MaximumFiles);
            using ZipArchive archive = ZipFile.OpenRead(zipPath);
            ZipArchiveEntry settingsEntry = archive.GetEntry(SettingsEntry)
                ?? throw new InvalidDataException("This is not an overlay profile. Music kits are imported on the Music kits page.");
            if (settingsEntry.Length > 1024 * 1024) throw new InvalidDataException("The profile settings are too large.");

            KillOverlaySettings profile;
            using (var reader = new StreamReader(settingsEntry.Open()))
                profile = JsonConvert.DeserializeObject<KillOverlaySettings>(reader.ReadToEnd());
            if (profile == null) throw new InvalidDataException("The profile settings are empty.");
            profile.Normalize();
            profile.LinkedKit = "";

            createdFolder = Path.Combine(overlaysFolder, Guid.NewGuid().ToString("N").Substring(0, 12));
            try
            {
                string pictures = Path.Combine(createdFolder, "pictures");
                Directory.CreateDirectory(pictures);
                var sounds = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

                // The ZIP may come from a stranger. Only expected folders and file types
                // are unpacked, and file names are never used as paths.
                foreach (ZipArchiveEntry entry in archive.Entries)
                {
                    string[] parts = entry.FullName.Split('/');
                    string name = parts[^1];
                    if (name == "" || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) continue;

                    string folder = null;
                    if (parts[0] == "pictures" && parts.Length is 2 or 3 && HasExtension(name, KillPictureLibrary.Extensions))
                    {
                        string special = parts.Length == 3 ? parts[1] : OverlayFolders.Main;
                        if (OverlayFolders.All.Contains(special)) folder = Path.Combine(pictures, special);
                    }
                    else if (parts[0] == "sounds" && parts.Length == 2 && HasExtension(name, SoundExtensions))
                    {
                        folder = Path.Combine(createdFolder, "sounds");
                        sounds[entry.FullName] = Path.Combine(folder, name);
                    }
                    if (folder == null) continue;

                    Directory.CreateDirectory(folder);
                    using Stream source = entry.Open();
                    using var target = new FileStream(Path.Combine(folder, name), FileMode.CreateNew, FileAccess.Write);
                    source.CopyTo(target);
                }

                profile.PictureFolder = pictures;
                // Anything not in the ZIP is cleared, including paths on someone else's computer.
                profile.MapSounds(path => sounds.TryGetValue(path, out string unpacked) ? unpacked : "");
                return profile;
            }
            catch
            {
                DeleteFolder(createdFolder);
                throw;
            }
        }

        public static void DeleteFolder(string folder)
        {
            try { Directory.Delete(folder, true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Logger.LogError("Unused profile folder could not be removed", ex);
            }
        }

        private static bool HasExtension(string name, string[] extensions)
        {
            return extensions.Contains(Path.GetExtension(name), StringComparer.OrdinalIgnoreCase);
        }
    }
}
