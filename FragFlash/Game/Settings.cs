using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;

namespace FragFlash
{
    /// <summary>Everything the user can choose, except the contents of music kits.</summary>
    public sealed class Settings
    {
        public const int DefaultPort = 3017;

        public string GameFolder { get; set; } = "";
        public int Port { get; set; } = DefaultPort;

        public bool MusicEnabled { get; set; } = true;
        public string SelectedKit { get; set; } = "";
        public int MusicVolume { get; set; } = 60;
        /// <summary>Music volume, in percent, while the player is alive in a round.</summary>
        public int AliveVolume { get; set; } = 100;
        public int FadeOutMs { get; set; } = 800;
        public bool MuteWhenInactive { get; set; } = true;

        /// <summary>Sends the microphone and MVP music to a virtual microphone for teammates.</summary>
        public bool ShareEnabled { get; set; }
        /// <summary>A device id, or empty for the standard one.</summary>
        public string ShareMicrophone { get; set; } = "";
        public string ShareCable { get; set; } = "";
        public bool ShareVoice { get; set; } = true;
        public bool ShareMusic { get; set; } = true;
        /// <summary>Holds the talk key during MVP music. Off for players whose microphone is always on.</summary>
        public bool ShareHoldKey { get; set; } = true;
        public string ShareKey { get; set; } = TalkKey.Default;
        public int ShareVoiceVolume { get; set; } = 100;
        public int ShareMusicVolume { get; set; } = 35;

        public bool MinimizeToTray { get; set; } = true;
        public bool CheckForUpdates { get; set; } = true;

        public List<KillOverlaySettings> Profiles { get; set; } = new();
        public string ActiveProfile { get; set; } = "";

        private string path;

        [JsonIgnore]
        public KillOverlaySettings Profile => Profiles.Find(profile => profile.Name == ActiveProfile) ?? Profiles[0];

        /// <summary>True when an unreadable file was set aside and defaults are used.</summary>
        [JsonIgnore]
        public bool WasDamaged { get; private set; }

        public static Settings Load(string path)
        {
            Settings settings = null;
            bool damaged = false;
            try
            {
                if (File.Exists(path))
                {
                    settings = JsonConvert.DeserializeObject<Settings>(File.ReadAllText(path),
                        new JsonSerializerSettings { ObjectCreationHandling = ObjectCreationHandling.Replace })
                        ?? throw new JsonSerializationException("The file is empty.");
                }
            }
            catch (JsonException ex)
            {
                Logger.LogError("Settings are damaged", ex);
                damaged = true;
                File.Copy(path, path + ".damaged", true);
            }
            settings ??= new Settings();
            settings.path = path;
            settings.WasDamaged = damaged;
            settings.Normalize();
            return settings;
        }

        public void Save()
        {
            try { Files.WriteAtomically(path, JsonConvert.SerializeObject(this, Formatting.Indented)); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Logger.LogError("Settings could not be saved", ex);
            }
        }

        private void Normalize()
        {
            GameFolder ??= "";
            SelectedKit ??= "";
            ShareMicrophone ??= "";
            ShareCable ??= "";
            if (ShareKey == null || !TalkKey.IsValid(ShareKey)) ShareKey = TalkKey.Default;
            ShareVoiceVolume = Math.Clamp(ShareVoiceVolume, 0, 200);
            ShareMusicVolume = Math.Clamp(ShareMusicVolume, 0, 100);
            if (Port is < 1024 or > 65535) Port = DefaultPort;
            MusicVolume = Math.Clamp(MusicVolume, 0, 100);
            AliveVolume = Math.Clamp(AliveVolume, 0, 100);
            FadeOutMs = Math.Clamp(FadeOutMs, 0, 3000);

            List<KillOverlaySettings> loaded = Profiles ?? new();
            Profiles = new();
            foreach (KillOverlaySettings profile in loaded.Where(profile => profile != null))
            {
                profile.Normalize();
                profile.Name = FreeProfileName(profile.Name);
                Profiles.Add(profile);
            }
            if (Profiles.Count == 0) Profiles.Add(new KillOverlaySettings());
            ActiveProfile = Profile.Name;
        }

        public string FreeProfileName(string name, KillOverlaySettings except = null)
        {
            string free = name;
            for (int number = 2; Profiles.Any(other => other != except && string.Equals(other.Name, free, StringComparison.OrdinalIgnoreCase)); number++)
                free = $"{name} ({number})";
            return free;
        }

        /// <summary>Keeps profiles linked when a kit is renamed. An empty name unlinks a deleted kit.</summary>
        public void UpdateLinkedKit(string oldName, string newName)
        {
            foreach (KillOverlaySettings profile in Profiles.Where(profile =>
                profile.LinkedKit != "" && string.Equals(profile.LinkedKit, oldName, StringComparison.OrdinalIgnoreCase)))
                profile.LinkedKit = newName;
            if (string.Equals(SelectedKit, oldName, StringComparison.OrdinalIgnoreCase)) SelectedKit = newName;
        }
    }
}
