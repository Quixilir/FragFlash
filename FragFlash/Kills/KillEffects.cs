using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using CSGSI;
using CSGSI.Nodes;

namespace FragFlash
{
    /// <summary>Connects what happens in the game to the pictures, text, sounds and glow.</summary>
    public sealed class KillEffects : IDisposable
    {
        private const int FlashedLevel = 100;
        private const long QueueLimitMs = 5000;

        private sealed record Effect(
            IReadOnlyList<string> Folders, string Text, Color TextColor,
            string Sound, double SoundRate, double Scale, bool Important);

        private readonly KillTracker killTracker = new KillTracker();
        private readonly MomentTracker momentTracker = new MomentTracker();
        private readonly KillPictureLibrary pictures = new KillPictureLibrary();
        private readonly KillSoundPlayer sounds = new KillSoundPlayer();
        private readonly OverlayWindow overlay = new OverlayWindow();
        private readonly StaticOverlay glow = new StaticOverlay("FragFlash Glow");
        private readonly StaticOverlay statsOverlay = new StaticOverlay("FragFlash Stats");
        private readonly Timer ambientTimer = new Timer { Interval = 250 };

        private KillOverlaySettings settings = new KillOverlaySettings();
        private Size lastArea = Screen.PrimaryScreen?.Bounds.Size ?? new Size(1920, 1080);
        private int request;
        private bool importantShowing;
        private Effect queued;
        private long queuedAt;
        private bool muted;
        private bool flashed;
        private bool inMatch;
        private int health;
        private long previewUntil;
        private bool wasFreezeTime;
        private bool disposed;

        public KillEffects(string statsPath = null)
        {
            Stats = SessionStats.Load(statsPath);
            pictures.InUse = () => overlay.CurrentPicture;
            overlay.Finished += (_, _) => ShowQueued();
            ambientTimer.Tick += (_, _) => UpdateAmbient();
        }

        public SessionStats Stats { get; }

        /// <summary>Switches everything off for now, without changing the settings.</summary>
        public bool Muted
        {
            get => muted;
            set
            {
                muted = value;
                if (muted) StopPicture();
                UpdateAmbient();
            }
        }

        public void Apply(KillOverlaySettings newSettings)
        {
            settings = newSettings.Clone().Normalize();
            previewUntil = 0;
            UpdateAmbient();
            _ = RefreshAsync();
        }

        public void OnGameState(GameState gs)
        {
            // Keep counting while switched off, so turning it on does not replay old events.
            KillEvent kill = killTracker.Update(gs);
            List<Moment> moments = momentTracker.Update(gs);
            if (kill != null) Stats.Add(kill);
            if (moments.Contains(Moment.Death)) Stats.AddDeath();

            // Between rounds is a quiet moment to save, and to notice newly added pictures.
            bool freezeTime = gs.Round.Phase == RoundPhase.FreezeTime;
            if (freezeTime && !wasFreezeTime)
            {
                Stats.Save();
                if (settings.Enabled) _ = RefreshAsync();
            }
            wasFreezeTime = freezeTime;

            bool local = MomentTracker.IsLocalPlayer(gs);
            inMatch = gs.Map.JSON != "{}";
            health = local && inMatch ? gs.Player.State.Health : 0;
            bool nowFlashed = local && gs.Player.State.Flashed >= FlashedLevel;
            if (nowFlashed && !flashed && settings.HideWhileFlashed) StopPicture();
            flashed = nowFlashed;
            UpdateAmbient();

            if (muted || !settings.Enabled) return;
            bool showKill = kill != null && settings.ShouldShow(kill);
            // An MVP is also a won round. Show only the better one.
            if (moments.Contains(Moment.Mvp) && settings.Mvp.Enabled) moments.Remove(Moment.RoundWin);
            moments.RemoveAll(moment => !settings.Get(moment).Enabled);
            if (!showKill && moments.Count == 0) return;

            bool inGame = WinAPI.TryGetGameArea(out Rectangle area);
            if (!inGame)
            {
                if (settings.OnlyWhenGameFocused) return;
                area = Screen.PrimaryScreen.Bounds;
            }

            if (showKill)
            {
                Effect effect = CreateEffect(kill);
                Logger.LogEvent("Kill", $"RoundKills={kill.RoundKills}, Headshot={kill.Headshot}, Weapon={kill.SoundWeapon}, Ace={kill.Ace}, Sound={System.IO.Path.GetFileName(effect.Sound)}");
                _ = RunAsync(effect, area);
            }
            foreach (Moment moment in moments)
            {
                Logger.LogEvent("Moment", moment.ToString());
                Effect effect = CreateEffect(moment);
                // A round often ends with a kill. Let that picture finish first.
                if (importantShowing && !effect.Important)
                {
                    if (queued != null && moment == Moment.Assist) continue;
                    queued = effect;
                    queuedAt = Environment.TickCount64;
                }
                else
                {
                    _ = RunAsync(effect, area);
                }
            }
        }

        private Effect CreateEffect(KillEvent kill, bool forceRare = false)
        {
            bool rare = forceRare || (settings.RarePictures && pictures.HasPictures(OverlayFolders.Rare) &&
                Random.Shared.Next(100) < settings.RareChance);
            IEnumerable<string> folders = settings.GetFolders(kill);
            if (rare) folders = folders.Prepend(OverlayFolders.Rare);
            (string sound, double rate) = settings.GetSound(kill, rare);
            return new Effect(folders.ToList(), settings.GetText(kill),
                Color.FromArgb(kill.Headshot ? settings.HeadshotTextColor : settings.TextColor), sound, rate, 1, true);
        }

        private Effect CreateEffect(Moment moment)
        {
            return new Effect(new[] { OverlayFolders.FromMoment(moment) }, KillOverlaySettings.GetText(moment),
                Color.FromArgb(settings.TextColor), settings.Get(moment).Sound, 1,
                moment == Moment.Assist ? 0.6 : 1, moment == Moment.Death);
        }

        private async Task RunAsync(Effect effect, Rectangle area, bool test = false)
        {
            try
            {
                int current = ++request;
                KillOverlaySettings used = settings;
                importantShowing = effect.Important;
                if (used.SoundsEnabled) _ = sounds.PlayAsync(effect.Sound, used.SoundVolume, effect.SoundRate);

                bool blind = flashed && used.HideWhileFlashed && !test;
                PreparedPicture picture = null;
                // If a file is damaged, try another one instead of showing nothing.
                for (int attempt = 0; !blind && picture == null && attempt < 3; attempt++)
                {
                    string path = pictures.Pick(effect.Folders, used.Order);
                    if (path == null) break;
                    picture = await pictures.PrepareAsync(path, area.Size, used, effect.Scale);
                }
                // Something newer happened while this picture was loading.
                if (disposed || current != request) return;

                blind = flashed && used.HideWhileFlashed && !test;
                overlay.Show(blind ? null : picture, used.ShowText && !blind ? effect.Text : null, effect.TextColor, used, area);
                if (!overlay.IsShowing) ShowQueued();

                if (area.Size != lastArea)
                {
                    lastArea = area.Size;
                    await pictures.PreloadAsync(lastArea, used);
                }
            }
            catch (Exception ex)
            {
                importantShowing = false;
                Logger.LogError("Overlay effect failed", ex);
            }
        }

        private void ShowQueued()
        {
            importantShowing = false;
            Effect next = queued;
            queued = null;
            if (next == null || muted || Environment.TickCount64 - queuedAt > QueueLimitMs) return;
            if (!WinAPI.TryGetGameArea(out Rectangle area))
            {
                if (settings.OnlyWhenGameFocused) return;
                area = Screen.PrimaryScreen.Bounds;
            }
            _ = RunAsync(next, area);
        }

        private void StopPicture()
        {
            // Also cancels a picture that is still loading.
            request++;
            queued = null;
            importantShowing = false;
            overlay.Hide();
        }

        /// <summary>Shows or hides the glow and stats. Also notices when the user leaves the game.</summary>
        private void UpdateAmbient()
        {
            if (disposed || Environment.TickCount64 < previewUntil) return;

            bool on = settings.Enabled && !muted && inMatch;
            bool wantGlow = on && settings.LowHealthGlow && health > 0 && health <= settings.LowHealthLevel;
            bool wantStats = on && settings.ShowStats;
            Rectangle area = Rectangle.Empty;
            bool visible = (wantGlow || wantStats) && WinAPI.TryGetGameArea(out area);

            if (visible && wantGlow) glow.ShowGlow(area, Color.FromArgb(settings.LowHealthColor), settings.LowHealthStrength);
            else glow.FadeAway();
            if (visible && wantStats) statsOverlay.ShowText(area, Stats.ToString(), settings.StatsSize, settings.StatsPosition);
            else statsOverlay.FadeAway();

            ambientTimer.Enabled = wantGlow || wantStats;
        }

        /// <summary>Shows a pretend kill, even when the game is closed.</summary>
        public Task TestAsync(KillOverlaySettings testSettings, KillEvent kill, Rectangle area, bool rare = false)
        {
            return TestAsync(testSettings, () => CreateEffect(kill, rare), area);
        }

        public Task TestAsync(KillOverlaySettings testSettings, Moment moment, Rectangle area)
        {
            return TestAsync(testSettings, () => CreateEffect(moment), area);
        }

        private async Task TestAsync(KillOverlaySettings testSettings, Func<Effect> create, Rectangle area)
        {
            KillOverlaySettings used = settings = testSettings;
            var found = await Task.Run(() => KillPictureLibrary.Scan(used.PictureFolder));
            // Another test was started, or the settings window was closed.
            if (disposed || used != settings) return;
            pictures.SetFiles(found);
            queued = null;
            await RunAsync(create(), area, true);
        }

        public Task PlaySoundAsync(string path, int volume) => sounds.PlayAsync(path, volume);

        /// <summary>Shows the glow and stats for a few seconds.</summary>
        public async Task TestAmbientAsync(KillOverlaySettings testSettings, Rectangle area)
        {
            const int duration = 2500;
            long until = Environment.TickCount64 + duration;
            previewUntil = until;
            glow.ShowGlow(area, Color.FromArgb(testSettings.LowHealthColor), testSettings.LowHealthStrength);
            statsOverlay.ShowText(area, Stats.ToString(), testSettings.StatsSize, testSettings.StatsPosition);
            await Task.Delay(duration);
            if (disposed || previewUntil != until) return;
            previewUntil = 0;
            UpdateAmbient();
        }

        /// <summary>Looks for new pictures and loads them before they are needed.</summary>
        public async Task RefreshAsync()
        {
            try
            {
                KillOverlaySettings used = settings;
                var found = await Task.Run(() => KillPictureLibrary.Scan(used.PictureFolder));
                if (disposed || used != settings) return;
                pictures.SetFiles(found);
                await sounds.PreloadAsync(used.GetSounds());
                if (disposed || used != settings) return;
                await pictures.PreloadAsync(lastArea, used);
            }
            catch (Exception ex)
            {
                Logger.LogError("Pictures could not be refreshed", ex);
            }
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            Stats.Save();
            ambientTimer.Dispose();
            overlay.Dispose();
            glow.Dispose();
            statsOverlay.Dispose();
            pictures.Dispose();
            sounds.Dispose();
        }
    }
}
