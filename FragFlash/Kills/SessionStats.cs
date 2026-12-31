using System;
using System.IO;
using Newtonsoft.Json;

namespace FragFlash
{
    /// <summary>Counts today's kills. Starts again on a new day, or when the user resets it.</summary>
    public sealed class SessionStats
    {
        public DateTime Day = DateTime.Today;
        public int Kills;
        public int Headshots;
        public int Deaths;
        public int BestStreak;

        private string path;

        public static SessionStats Load(string path)
        {
            SessionStats stats = null;
            try
            {
                if (path != null && File.Exists(path))
                    stats = JsonConvert.DeserializeObject<SessionStats>(File.ReadAllText(path));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            {
                Logger.LogError("Session stats could not be loaded", ex);
            }
            stats ??= new SessionStats();
            stats.path = path;
            stats.StartNewDayIfNeeded();
            return stats;
        }

        public void Add(KillEvent kill)
        {
            StartNewDayIfNeeded();
            Kills += kill.NewKills;
            Headshots += kill.NewHeadshots;
            BestStreak = Math.Max(BestStreak, kill.RoundKills);
        }

        public void AddDeath()
        {
            StartNewDayIfNeeded();
            Deaths++;
        }

        public void Reset()
        {
            Day = DateTime.Today;
            Kills = Headshots = Deaths = BestStreak = 0;
            Save();
        }

        // Runs during matches, so problems are only logged and never shown in a dialog.
        public void Save()
        {
            if (path == null) return;
            try { File.WriteAllText(path, JsonConvert.SerializeObject(this)); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Logger.LogError("Session stats could not be saved", ex);
            }
        }

        public override string ToString()
        {
            int percent = Kills == 0 ? 0 : (int)Math.Round(Headshots * 100.0 / Kills);
            return $"Kills {Kills}   Deaths {Deaths}   HS {percent}%   Best {BestStreak}";
        }

        private void StartNewDayIfNeeded()
        {
            if (Day.Date == DateTime.Today) return;
            Day = DateTime.Today;
            Kills = Headshots = Deaths = BestStreak = 0;
        }
    }
}
