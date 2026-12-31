using System;
using CSGSI;
using CSGSI.Nodes;

namespace FragFlash
{
    /// <summary>One or more kills reported by a single game state update.</summary>
    public sealed class KillEvent
    {
        public bool Headshot { get; init; }
        public bool Knife { get; init; }

        /// <summary>Picture folder name of the weapon in hand, or empty.</summary>
        public string Weapon { get; init; } = "";

        /// <summary>Name of the weapon in hand for the sounds per weapon, or empty.</summary>
        public string SoundWeapon { get; init; } = "";

        /// <summary>How many kills this update reported, usually one.</summary>
        public int NewKills { get; init; } = 1;
        public int NewHeadshots { get; init; }

        /// <summary>Kills in the current round, including this one.</summary>
        public int RoundKills { get; init; } = 1;

        /// <summary>True on the update in which the fifth kill of the round happened.</summary>
        public bool Ace { get; init; }
    }

    /// <summary>
    /// Turns the running kill counters sent by CS2 into separate kill events.
    /// It only compares numbers, so it never needs to look at the game itself.
    /// </summary>
    public sealed class KillTracker
    {
        private bool hasBaseline;
        private int lastRoundKills;
        private int lastRoundHeadshots;
        private int lastMatchKills;
        private string lastMap = "";

        public void Reset()
        {
            hasBaseline = false;
            lastMap = "";
        }

        /// <summary>Returns the kill in this update, or null if there was none.</summary>
        public KillEvent Update(GameState gs)
        {
            if (gs.Map.JSON == "{}")
            {
                Reset();
                return null;
            }

            // Kills of a spectated teammate must not count.
            if (!MomentTracker.IsLocalPlayer(gs)) return null;

            int kills = gs.Player.State.RoundKills;
            if (kills < 0) return null;
            int headshots = Math.Max(0, gs.Player.State.RoundKillHS);
            int matchKills = gs.Player.MatchStats.Kills;

            if (!string.Equals(lastMap, gs.Map.Name, StringComparison.OrdinalIgnoreCase))
            {
                hasBaseline = false;
                lastMap = gs.Map.Name;
            }

            int previousKills = lastRoundKills;
            int newKills = kills - lastRoundKills;
            int newHeadshots = headshots - lastRoundHeadshots;
            if (newKills < 0)
            {
                // The counter restarted for a new round. Any kills it already
                // shows are new only if the match total went up as well.
                previousKills = 0;
                newKills = Math.Min(kills, Math.Max(0, matchKills - lastMatchKills));
                newHeadshots = Math.Min(headshots, newKills);
            }

            bool counted = hasBaseline && newKills > 0;
            hasBaseline = true;
            lastRoundKills = kills;
            lastRoundHeadshots = headshots;
            if (matchKills >= 0) lastMatchKills = matchKills;
            if (!counted) return null;

            return new KillEvent
            {
                Headshot = newHeadshots > 0,
                // CS2 does not report the weapon of a kill, so use the one in hand.
                // Knife kills are never headshots, which rules out quick switches.
                Knife = newHeadshots <= 0 && gs.Player.Weapons.ActiveWeapon.Type == WeaponType.Knife,
                Weapon = OverlayFolders.FromWeapon(gs.Player.Weapons.ActiveWeapon),
                SoundWeapon = OverlayFolders.SoundWeapon(gs.Player.Weapons.ActiveWeapon),
                NewKills = newKills,
                NewHeadshots = Math.Clamp(newHeadshots, 0, newKills),
                RoundKills = kills,
                Ace = previousKills < 5 && kills >= 5
            };
        }
    }
}
