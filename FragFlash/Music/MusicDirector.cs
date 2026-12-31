using System;
using System.Collections.Generic;
using CSGSI;
using CSGSI.Nodes;

namespace FragFlash
{
    /// <summary>Decides which music fits what is happening in the match. It does not play anything itself.</summary>
    public sealed class MusicDirector
    {
        private const double BombSeconds = 40;
        private const double Warning = 10;

        private readonly MomentTracker moments = new();
        private RoundPhase phase;
        private bool inMenu;
        private bool bombPlanted;
        private bool bombWarned;
        private bool roundWarned;
        private bool mvpPlayed;
        private int kills;
        private int lastRoundKills;
        private DateTime? bombWarningAt;
        private DateTime? roundWarningAt;

        public bool InMenu => inMenu;

        /// <summary>True while the player is alive in a running round.</summary>
        public bool Alive { get; private set; }

        /// <summary>Kills of the player in the round that the MVP music is for.</summary>
        public int MvpKills => phase == RoundPhase.FreezeTime ? lastRoundKills : kills;

        /// <summary>Call for every update from the game. Returns music to start, in order.</summary>
        public List<MusicEvent> Update(GameState gs, DateTime now)
        {
            var cues = new List<MusicEvent>();
            if (gs.Map.JSON == "{}")
            {
                moments.Update(gs);
                if (!inMenu)
                {
                    Reset();
                    inMenu = true;
                    cues.Add(MusicEvent.MainMenu);
                }
                return cues;
            }
            if (inMenu)
            {
                inMenu = false;
                Stop = true;
            }

            List<Moment> happened = moments.Update(gs);
            RoundPhase newPhase = gs.Round.Phase;
            RoundPhase oldPhase = phase;
            if (newPhase != RoundPhase.Undefined) phase = newPhase;
            Alive = phase == RoundPhase.Live && gs.Player.State.Health > 0 && MomentTracker.IsLocalPlayer(gs);

            if (newPhase == RoundPhase.FreezeTime && oldPhase != RoundPhase.FreezeTime)
            {
                lastRoundKills = kills;
                NewRound();
                cues.Add(MusicEvent.FreezeTime);
            }
            else if (newPhase == RoundPhase.Live && oldPhase != RoundPhase.Live)
            {
                NewRound();
                // The round clock is only known when its start was seen.
                if (oldPhase == RoundPhase.FreezeTime && RoundSeconds(gs) is { } seconds)
                    roundWarningAt = now.AddSeconds(seconds - Warning);
                if (oldPhase != RoundPhase.Undefined) cues.Add(MusicEvent.RoundStart);
            }

            // While watching a teammate, the number is theirs.
            if (MomentTracker.IsLocalPlayer(gs) && gs.Player.State.RoundKills >= 0) kills = gs.Player.State.RoundKills;

            if (phase == RoundPhase.Live && gs.Round.Bomb == BombState.Planted && !bombPlanted)
            {
                bombPlanted = true;
                bombWarningAt = now.AddSeconds(BombSeconds - Warning);
                cues.Add(MusicEvent.BombPlanted);
            }
            // Music about the bomb matters more than the player's own death.
            if (happened.Contains(Moment.Death) && phase == RoundPhase.Live && !bombPlanted) cues.Add(MusicEvent.PlayerDeath);

            // The exact clock is only sent while watching a match.
            float left = gs.PhaseCountdowns.PhaseEndsIn;
            if (left > 0 && left <= Warning)
            {
                if (gs.PhaseCountdowns.Phase == PhaseCountdownsPhase.Bomb) bombWarningAt = now;
                if (gs.PhaseCountdowns.Phase == PhaseCountdownsPhase.Live) roundWarningAt = now;
            }
            cues.AddRange(Tick(now));

            if (happened.Contains(Moment.Mvp) && !mvpPlayed)
            {
                // Can arrive a moment after the result, and then replaces that music.
                mvpPlayed = true;
                cues.Add(MusicEvent.Mvp);
            }
            else if (happened.Contains(Moment.RoundWin)) cues.Add(MusicEvent.RoundWon);
            else if (happened.Contains(Moment.RoundLoss)) cues.Add(MusicEvent.RoundLost);
            return cues;
        }

        /// <summary>Set when music must fade out. The caller resets it.</summary>
        public bool Stop { get; set; }

        /// <summary>Call regularly, because the game sends nothing when only time passes.</summary>
        public List<MusicEvent> Tick(DateTime now)
        {
            var cues = new List<MusicEvent>();
            if (phase != RoundPhase.Live || inMenu) return cues;
            if (bombPlanted)
            {
                if (!bombWarned && now >= bombWarningAt)
                {
                    bombWarned = true;
                    cues.Add(MusicEvent.BombTenSeconds);
                }
            }
            else if (!roundWarned && now >= roundWarningAt)
            {
                roundWarned = true;
                cues.Add(MusicEvent.RoundTenSeconds);
            }
            return cues;
        }

        private static double? RoundSeconds(GameState gs)
        {
            if (gs.Map.Phase == MapPhase.Warmup) return null;
            return gs.Map.Mode switch
            {
                MapMode.Competitive => 115,
                MapMode.ScrimComp2v2 => 90,
                MapMode.Casual => 135,
                _ => null
            };
        }

        private void NewRound()
        {
            kills = 0;
            bombPlanted = bombWarned = roundWarned = mvpPlayed = false;
            bombWarningAt = roundWarningAt = null;
        }

        private void Reset()
        {
            NewRound();
            phase = RoundPhase.Undefined;
            Alive = false;
        }
    }
}
