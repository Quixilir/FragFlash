using System;
using System.Collections.Generic;
using CSGSI;
using CSGSI.Nodes;

namespace FragFlash
{
    /// <summary>Things other than kills that can show a picture.</summary>
    public enum Moment { Death, Mvp, RoundWin, RoundLoss, Assist }

    /// <summary>Finds deaths, assists, MVPs and round results in the game state updates.</summary>
    public sealed class MomentTracker
    {
        private string map = "";
        private bool hasStats;
        private bool spectated;
        private int lastAssists;
        private int lastMvps;
        private int lastHealth = -1;
        private PlayerTeam team;
        private RoundPhase lastPhase;

        public void Reset()
        {
            map = "";
            hasStats = false;
            spectated = false;
            lastHealth = -1;
            team = PlayerTeam.Undefined;
            lastPhase = RoundPhase.Undefined;
        }

        /// <summary>After dying, "player" describes whoever is being spectated instead.</summary>
        public static bool IsLocalPlayer(GameState gs)
        {
            string me = gs.Provider.SteamID;
            string player = gs.Player.SteamID;
            return !string.IsNullOrWhiteSpace(player) &&
                (string.IsNullOrWhiteSpace(me) || string.Equals(me, player, StringComparison.OrdinalIgnoreCase));
        }

        public List<Moment> Update(GameState gs)
        {
            var moments = new List<Moment>();
            if (gs.Map.JSON == "{}")
            {
                Reset();
                return moments;
            }
            if (!string.Equals(map, gs.Map.Name, StringComparison.OrdinalIgnoreCase))
            {
                Reset();
                map = gs.Map.Name;
            }

            bool local = IsLocalPlayer(gs);
            if (local && gs.Player.Team != PlayerTeam.Undefined) team = gs.Player.Team;

            RoundPhase phase = gs.Round.Phase;
            if (phase == RoundPhase.Over && lastPhase != RoundPhase.Over)
            {
                RoundWinTeam winner = gs.Round.WinTeam;
                // Joining after the round ended is not a result worth showing.
                if (lastPhase != RoundPhase.Undefined && team != PlayerTeam.Undefined && winner != RoundWinTeam.Undefined)
                    moments.Add((winner == RoundWinTeam.T) == (team == PlayerTeam.T) ? Moment.RoundWin : Moment.RoundLoss);
                // Without a winner yet, wait for the next update.
                if (winner != RoundWinTeam.Undefined) lastPhase = phase;
            }
            else if (phase != RoundPhase.Undefined)
            {
                lastPhase = phase;
            }

            if (!local)
            {
                spectated = true;
                return moments;
            }

            int health = gs.Player.State.Health;
            if (health == 0 && lastHealth > 0) moments.Add(Moment.Death);
            if (health >= 0) lastHealth = health;

            int assists = gs.Player.MatchStats.Assists;
            int mvps = gs.Player.MatchStats.MVPs;
            if (assists < 0 || mvps < 0) return moments;
            if (hasStats)
            {
                // While spectating, the player's own numbers are hidden. Changes that
                // appear afterwards are old news, except an MVP while the round is over.
                if (assists > lastAssists && !spectated) moments.Add(Moment.Assist);
                if (mvps > lastMvps && (!spectated || phase == RoundPhase.Over)) moments.Add(Moment.Mvp);
            }
            hasStats = true;
            spectated = false;
            lastAssists = assists;
            lastMvps = mvps;
            return moments;
        }
    }
}
