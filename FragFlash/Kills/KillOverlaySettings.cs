using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using Newtonsoft.Json;

namespace FragFlash
{
    public enum PictureOrder { Random, InOrder }

    public enum OverlayAnimation { None, Pop, SlideUp, Shake }

    public enum StatsPosition { TopLeft, TopRight, MiddleLeft, MiddleRight, BottomLeft, BottomRight }

    /// <summary>Kinds of kill that can have their own sound per weapon.</summary>
    public enum KillKind { Any, Headshot, Double, Triple, Quad, Ace }

    public static class KillKinds
    {
        public static string Name(KillKind kind) => kind switch
        {
            KillKind.Any => "Any kill",
            KillKind.Double => "Double kill",
            KillKind.Triple => "Triple kill",
            KillKind.Quad => "Quad kill",
            _ => kind.ToString()
        };

        /// <summary>Knives, the Zeus and grenades cannot get headshots.</summary>
        public static IEnumerable<KillKind> For(string weapon) => Enum.GetValues<KillKind>()
            .Where(kind => kind != KillKind.Headshot || weapon is not ("knife" or "taser" or "hegrenade" or "molotov" or "incgrenade"));
    }

    public sealed class MomentSettings
    {
        public bool Enabled { get; set; }
        public string Sound { get; set; } = "";
    }

    /// <summary>One overlay profile: everything the user can choose for pictures, text and sounds.</summary>
    public sealed class KillOverlaySettings
    {
        public string Name { get; set; } = "Default";
        // Selecting this music kit also selects this profile.
        public string LinkedKit { get; set; } = "";

        public bool Enabled { get; set; } = true;
        public bool OnlyWhenGameFocused { get; set; } = true;
        public bool HideWhileFlashed { get; set; } = true;

        public string PictureFolder { get; set; } = "";
        public PictureOrder Order { get; set; } = PictureOrder.Random;

        public bool NormalKills { get; set; } = true;
        public bool Headshots { get; set; } = true;
        public bool Streaks { get; set; } = true;
        public bool KnifeKills { get; set; } = true;
        public bool WeaponPictures { get; set; } = true;
        public bool RarePictures { get; set; } = true;
        public int RareChance { get; set; } = 5;

        // Centre of the picture, in percent of the game window.
        public int PositionX { get; set; } = 50;
        public int PositionY { get; set; } = 75;
        // Picture height, in percent of the game window height.
        public int Size { get; set; } = 25;
        public int Opacity { get; set; } = 100;
        public int FadeInMs { get; set; } = 80;
        public int StayMs { get; set; } = 900;
        public int FadeOutMs { get; set; } = 500;
        public OverlayAnimation Animation { get; set; } = OverlayAnimation.Pop;
        public bool AnimateGifs { get; set; } = true;

        public bool ShowText { get; set; } = false;
        public int TextSize { get; set; } = 4;
        public int TextColor { get; set; } = Color.White.ToArgb();
        public int HeadshotTextColor { get; set; } = Color.Gold.ToArgb();

        public bool SoundsEnabled { get; set; } = true;
        public int SoundVolume { get; set; } = 60;
        public string KillSound { get; set; } = "";
        public string HeadshotSound { get; set; } = "";
        public string DoubleSound { get; set; } = "";
        public string TripleSound { get; set; } = "";
        public string QuadSound { get; set; } = "";
        public string AceSound { get; set; } = "";
        public string RareSound { get; set; } = "";
        public bool RisingPitch { get; set; } = true;

        /// <summary>Shows and uses the sounds per weapon below.</summary>
        public bool AdvancedSounds { get; set; } = false;
        /// <summary>Weapon name, then kind of kill, then sound file.</summary>
        public Dictionary<string, Dictionary<KillKind, string>> WeaponSounds { get; set; } = new();

        public MomentSettings Death { get; set; } = new MomentSettings();
        public MomentSettings Mvp { get; set; } = new MomentSettings();
        public MomentSettings RoundWin { get; set; } = new MomentSettings();
        public MomentSettings RoundLoss { get; set; } = new MomentSettings();
        public MomentSettings Assist { get; set; } = new MomentSettings();

        public bool LowHealthGlow { get; set; } = false;
        public int LowHealthLevel { get; set; } = 25;
        public int LowHealthStrength { get; set; } = 60;
        public int LowHealthColor { get; set; } = Color.Red.ToArgb();

        public bool ShowStats { get; set; } = false;
        public StatsPosition StatsPosition { get; set; } = StatsPosition.MiddleLeft;
        public int StatsSize { get; set; } = 2;

        public KillOverlaySettings Clone()
        {
            return JsonConvert.DeserializeObject<KillOverlaySettings>(JsonConvert.SerializeObject(this));
        }

        /// <summary>Brings hand-edited or damaged values back into a usable range.</summary>
        public KillOverlaySettings Normalize()
        {
            Name = string.IsNullOrWhiteSpace(Name) ? "Default" : Name.Trim();
            LinkedKit ??= "";
            PictureFolder ??= "";
            Death ??= new MomentSettings();
            Mvp ??= new MomentSettings();
            RoundWin ??= new MomentSettings();
            RoundLoss ??= new MomentSettings();
            Assist ??= new MomentSettings();
            WeaponSounds = (WeaponSounds ?? new())
                .Where(pair => pair.Value != null && OverlayFolders.SoundWeapons.ContainsKey(pair.Key))
                .ToDictionary(pair => pair.Key, pair => pair.Value);
            MapSounds(path => path ?? "");
            RareChance = Math.Clamp(RareChance, 1, 100);
            PositionX = Math.Clamp(PositionX, 0, 100);
            PositionY = Math.Clamp(PositionY, 0, 100);
            Size = Math.Clamp(Size, 3, 100);
            Opacity = Math.Clamp(Opacity, 5, 100);
            FadeInMs = Math.Clamp(FadeInMs, 0, 3000);
            StayMs = Math.Clamp(StayMs, 0, 10000);
            FadeOutMs = Math.Clamp(FadeOutMs, 0, 5000);
            TextSize = Math.Clamp(TextSize, 1, 15);
            SoundVolume = Math.Clamp(SoundVolume, 0, 100);
            LowHealthLevel = Math.Clamp(LowHealthLevel, 1, 99);
            LowHealthStrength = Math.Clamp(LowHealthStrength, 5, 100);
            StatsSize = Math.Clamp(StatsSize, 1, 10);
            if (!Enum.IsDefined(Order)) Order = PictureOrder.Random;
            if (!Enum.IsDefined(Animation)) Animation = OverlayAnimation.Pop;
            if (!Enum.IsDefined(StatsPosition)) StatsPosition = StatsPosition.MiddleLeft;
            return this;
        }

        public MomentSettings Get(Moment moment) => moment switch
        {
            Moment.Death => Death,
            Moment.Mvp => Mvp,
            Moment.RoundWin => RoundWin,
            Moment.RoundLoss => RoundLoss,
            _ => Assist
        };

        /// <summary>Replaces every sound path, for loading, checking and sharing profiles.</summary>
        public void MapSounds(Func<string, string> change)
        {
            KillSound = change(KillSound);
            HeadshotSound = change(HeadshotSound);
            DoubleSound = change(DoubleSound);
            TripleSound = change(TripleSound);
            QuadSound = change(QuadSound);
            AceSound = change(AceSound);
            RareSound = change(RareSound);
            foreach (Moment moment in Enum.GetValues<Moment>())
                Get(moment).Sound = change(Get(moment).Sound);
            foreach (Dictionary<KillKind, string> sounds in WeaponSounds.Values)
                foreach (KillKind kind in sounds.Keys.ToList())
                    sounds[kind] = change(sounds[kind]);
        }

        public string GetWeaponSound(string weapon, KillKind kind)
        {
            return WeaponSounds.TryGetValue(weapon, out var sounds) && sounds.TryGetValue(kind, out string path) ? path : "";
        }

        public void SetWeaponSound(string weapon, KillKind kind, string path)
        {
            if (!WeaponSounds.TryGetValue(weapon, out var sounds)) WeaponSounds[weapon] = sounds = new();
            if (path == "") sounds.Remove(kind);
            else sounds[kind] = path;
            if (sounds.Count == 0) WeaponSounds.Remove(weapon);
        }

        public string[] GetSounds()
        {
            var paths = new List<string>();
            MapSounds(path =>
            {
                paths.Add(path);
                return path;
            });
            return paths.Where(path => !string.IsNullOrWhiteSpace(path)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        }

        public bool ShouldShow(KillEvent kill)
        {
            return (kill.Headshot ? Headshots : NormalKills) ||
                (Streaks && kill.RoundKills >= 2) ||
                (KnifeKills && kill.Knife);
        }

        /// <summary>Picture folders to try for a kill, best match first, ending with the main folder.</summary>
        public IEnumerable<string> GetFolders(KillEvent kill)
        {
            if (Streaks)
            {
                if (kill.Ace) yield return "ace";
                else if (kill.RoundKills is >= 2 and <= 4) yield return kill.RoundKills + "k";
            }
            if (KnifeKills && kill.Knife) yield return "knife";
            if (WeaponPictures && kill.Weapon != "") yield return kill.Weapon;
            if (kill.Headshot) yield return "headshot";
            yield return OverlayFolders.Main;
        }

        public string GetText(KillEvent kill)
        {
            string text = null;
            if (Streaks)
            {
                text = kill.Ace ? "ACE" : kill.RoundKills switch
                {
                    < 2 => null,
                    2 => "DOUBLE KILL",
                    3 => "TRIPLE KILL",
                    4 => "QUAD KILL",
                    _ => kill.RoundKills + " KILLS"
                };
            }

            if (KnifeKills && kill.Knife) return text == null ? "KNIFE KILL" : text + " - KNIFE";
            if (kill.Headshot) return text == null ? "HEADSHOT" : text + " - HEADSHOT";
            return text ?? "KILL";
        }

        public static string GetText(Moment moment) => moment switch
        {
            Moment.Death => "YOU DIED",
            Moment.Mvp => "MVP",
            Moment.RoundWin => "ROUND WON",
            Moment.RoundLoss => "ROUND LOST",
            _ => "ASSIST"
        };

        /// <summary>Picks the sound for a kill, and how much faster (higher) to play it.</summary>
        public (string Path, double Rate) GetSound(KillEvent kill, bool rare)
        {
            if (rare && RareSound != "") return (RareSound, 1);

            KillKind? streakKind = !Streaks ? null : kill.Ace ? KillKind.Ace : kill.RoundKills switch
            {
                2 => KillKind.Double,
                3 => KillKind.Triple,
                4 => KillKind.Quad,
                _ => null
            };
            string OfWeapon(KillKind kind) => AdvancedSounds ? GetWeaponSound(kill.SoundWeapon, kind) : "";
            // A weapon's own streak sound is the most specific choice.
            string weaponStreak = streakKind is { } own ? OfWeapon(own) : "";
            if (weaponStreak != "") return (weaponStreak, 1);

            string streak = !Streaks ? "" : kill.Ace ? AceSound : kill.RoundKills switch
            {
                2 => DoubleSound,
                3 => TripleSound,
                4 => QuadSound,
                _ => ""
            };
            if (streak != "") return (streak, 1);

            // Climbs a major scale: do, re, mi, fa, so.
            int[] semitones = { 0, 2, 4, 5, 7 };
            double rate = Streaks && RisingPitch
                ? Math.Pow(2, semitones[Math.Clamp(kill.RoundKills, 1, 5) - 1] / 12.0)
                : 1;
            string weaponSound = kill.Headshot ? OfWeapon(KillKind.Headshot) : "";
            if (weaponSound == "") weaponSound = OfWeapon(KillKind.Any);
            if (weaponSound != "") return (weaponSound, rate);
            return (kill.Headshot && HeadshotSound != "" ? HeadshotSound : KillSound, rate);
        }
    }
}
