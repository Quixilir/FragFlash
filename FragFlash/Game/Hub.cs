using System;
using System.IO;
using System.Windows.Threading;

namespace FragFlash
{
    /// <summary>Holds the parts of the program and the actions that several pages share.</summary>
    public static class Hub
    {
        private static DispatcherTimer saveTimer;
        private static TalkKey talkKey;

        public static string DataFolder { get; private set; }
        public static Settings Settings { get; private set; }
        public static KitStore Kits { get; private set; }
        public static MusicPlayer Player { get; private set; }
        public static VoiceMix VoiceMix { get; private set; }
        public static KillEffects Effects { get; private set; }
        public static GameLink Link { get; private set; }
        public static LinkImporter Importer { get; private set; }

        /// <summary>Sounds cut from longer ones.</summary>
        public static string SoundsFolder => Path.Combine(DataFolder, "sounds");
        public static string OverlaysFolder => Path.Combine(DataFolder, "overlays");

        /// <summary>Raised when the kits, the selected kit or the profiles change.</summary>
        public static event Action Changed;

        public static MusicKit SelectedKit => Kits.Find(Settings.SelectedKit);

        public static void Start(string dataFolder)
        {
            DataFolder = dataFolder;
            Logger.Start(Path.Combine(dataFolder, "debug_log.txt"));
            Settings = Settings.Load(Path.Combine(dataFolder, "settings.json"));
            Kits = new KitStore(Path.Combine(dataFolder, "kits"));
            if (SelectedKit == null) Settings.SelectedKit = Kits.Kits.Count > 0 ? Kits.Kits[0].Name : "";
            Importer = new LinkImporter(Path.Combine(dataFolder, "tools"));
            Player = new MusicPlayer();
            Effects = new KillEffects(Path.Combine(dataFolder, "session_stats.json"));
            Effects.Apply(Settings.Profile);
            VoiceMix = new VoiceMix();
            Player.Listener = VoiceMix.AddMusic;
            talkKey = new TalkKey(() => VoiceMix.Running && Player.IsSharing, () => Settings.ShareKey);
            ApplyVoiceMix();
            Link = new GameLink(Settings, Kits, Player, Effects);
            ApplySound();
            Link.Start();

            saveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
            saveTimer.Tick += (_, _) => SaveNow();
        }

        public static void ApplySound()
        {
            Player.MasterVolume = Settings.MusicVolume / 100f;
            Player.FadeOutMs = Settings.FadeOutMs;
            if (!Settings.MusicEnabled && Player.Preview == null) Player.Stop();
        }

        public static void ApplyVoiceMix()
        {
            VoiceMix.Apply(new VoiceMixOptions(Settings.ShareEnabled, Settings.ShareMicrophone,
            Settings.ShareCable, Settings.ShareVoice, Settings.ShareMusic,
            Settings.ShareVoiceVolume, Settings.ShareMusicVolume));
            talkKey.Enabled = Settings.ShareEnabled && Settings.ShareMusic && Settings.ShareHoldKey;
        }

        /// <summary>Saves the settings shortly after the last of several quick changes.</summary>
        public static void SaveSoon()
        {
            saveTimer.Stop();
            saveTimer.Start();
        }

        private static void SaveNow()
        {
            saveTimer.Stop();
            Settings.Profile.Normalize();
            Effects.Apply(Settings.Profile);
            Settings.Save();
        }

        public static void SelectKit(MusicKit kit)
        {
            if (kit?.Name == Settings.SelectedKit) return;
            Settings.SelectedKit = kit?.Name ?? "";
            KillOverlaySettings linked = kit == null ? null : Settings.Profiles.Find(profile =>
                string.Equals(profile.LinkedKit, kit.Name, StringComparison.OrdinalIgnoreCase));
            if (linked != null) Settings.ActiveProfile = linked.Name;
            Link.KitChanged();
            SaveNow();
            Changed?.Invoke();
        }

        public static void SelectProfile(KillOverlaySettings profile)
        {
            if (profile.Name == Settings.ActiveProfile) return;
            SaveNow();
            Settings.ActiveProfile = profile.Name;
            SaveNow();
            Changed?.Invoke();
        }

        /// <summary>Call after adding, renaming or removing kits or profiles.</summary>
        public static void NotifyChanged()
        {
            SaveNow();
            Changed?.Invoke();
        }

        public static void Stop()
        {
            if (Link == null) return;
            if (saveTimer?.IsEnabled == true) SaveNow();
            Link.Dispose();
            talkKey.Dispose();
            Effects.Dispose();
            Player.Dispose();
            VoiceMix.Dispose();
            Settings.Save();
        }
    }
}
