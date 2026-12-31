using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;

namespace FragFlash
{
    public enum MusicEvent
    {
        MainMenu, FreezeTime, RoundStart, BombPlanted, BombTenSeconds, RoundTenSeconds, Mvp, RoundWon, RoundLost, PlayerDeath
    }

    /// <summary>One piece of music: a file, and which part of it to play.</summary>
    public sealed class Track
    {
        // Only a file name. The file is always inside the kit's own folder.
        public string File { get; set; } = "";
        public int Volume { get; set; } = 100;
        /// <summary>Seconds into the file.</summary>
        public double Start { get; set; }
        /// <summary>Seconds to play. Zero plays to the end of the file.</summary>
        public double Length { get; set; }

        public Track Normalize()
        {
            File = Path.GetFileName(File ?? "");
            Volume = Math.Clamp(Volume, 0, 100);
            Start = double.IsFinite(Start) ? Math.Clamp(Start, 0, 36000) : 0;
            Length = double.IsFinite(Length) ? Math.Clamp(Length, 0, 36000) : 0;
            return this;
        }
    }

    /// <summary>Music for each moment of a match. An event can have several tracks, picked at random.</summary>
    public sealed class MusicKit
    {
        public string Name { get; set; } = "";
        public string Artwork { get; set; } = "";
        public Dictionary<MusicEvent, List<Track>> Tracks { get; set; } = new();

        [JsonIgnore]
        public string Folder { get; set; } = "";

        [JsonIgnore]
        public IEnumerable<Track> AllTracks => Tracks.Values.SelectMany(tracks => tracks);

        [JsonIgnore]
        public string ArtworkPath => string.IsNullOrEmpty(Artwork) ? null : Path.Combine(Folder, Artwork);

        public string PathOf(Track track) => Path.Combine(Folder, track.File);

        public List<Track> For(MusicEvent musicEvent)
        {
            if (!Tracks.TryGetValue(musicEvent, out List<Track> tracks)) Tracks[musicEvent] = tracks = new List<Track>();
            return tracks;
        }

        public Track Pick(MusicEvent musicEvent)
        {
            List<Track> usable = For(musicEvent).Where(track => track.File != "" && File.Exists(PathOf(track))).ToList();
            return usable.Count == 0 ? null : usable[Random.Shared.Next(usable.Count)];
        }

        public MusicKit Normalize()
        {
            Name = (Name ?? "").Trim();
            Artwork = Path.GetFileName(Artwork ?? "");
            Tracks ??= new();
            foreach (MusicEvent key in Tracks.Keys.ToList())
                Tracks[key] = (Tracks[key] ?? new()).Where(track => track != null).Select(track => track.Normalize()).ToList();
            return this;
        }
    }

    public static class MusicEvents
    {
        public static readonly IReadOnlyList<(MusicEvent Event, string Name, string Tag, string Hint)> All = new[]
        {
            (MusicEvent.MainMenu, "Main menu", "MENU", "Loops while you are in the menu"),
            (MusicEvent.FreezeTime, "Freeze time", "FREEZE", "While you buy, 15 to 20 seconds"),
            (MusicEvent.RoundStart, "Round start", "START", "The first seconds of a round"),
            (MusicEvent.BombPlanted, "Bomb planted", "PLANT", "The first 30 seconds after the plant"),
            (MusicEvent.BombTenSeconds, "Bomb, 10 seconds", "BOMB 10", "The last 10 seconds before it explodes"),
            (MusicEvent.RoundTenSeconds, "Round, 10 seconds", "TIME 10", "The last 10 seconds of the round"),
            (MusicEvent.Mvp, "MVP", "MVP", "When you are the MVP"),
            (MusicEvent.RoundWon, "Round won", "WIN", "When your team wins"),
            (MusicEvent.RoundLost, "Round lost", "LOSS", "When your team loses"),
            (MusicEvent.PlayerDeath, "Death", "DEATH", "When you die, unless the bomb is planted")
        };

        /// <summary>How long a track may play when it has no length of its own. Zero means no limit.</summary>
        public static double DefaultLength(MusicEvent musicEvent) => musicEvent switch
        {
            MusicEvent.RoundStart => 10,
            MusicEvent.PlayerDeath => 5,
            _ => 0
        };
    }
}
