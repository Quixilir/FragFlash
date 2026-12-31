using System;
using System.Collections.Generic;
using System.IO;
using System.Windows.Threading;
using CSGSI;
using CSGSI.Nodes;

namespace FragFlash
{
    public enum LinkState { NoGame, Waiting, Connected, Lost, PortBusy }

    /// <summary>Receives match data from CS2 and passes it to the overlay and the music.</summary>
    public sealed class GameLink : IDisposable
    {
        public const string ConfigName = "gamestate_integration_fragflash.cfg";
        // CS2 reports at least every 10 seconds.
        private static readonly TimeSpan Silence = TimeSpan.FromSeconds(25);

        private readonly Settings settings;
        private readonly KitStore kits;
        private readonly MusicPlayer player;
        private readonly KillEffects effects;
        private readonly MusicDirector director = new();
        private readonly Dispatcher dispatcher = Dispatcher.CurrentDispatcher;
        private readonly DispatcherTimer timer;
        private GameStateListener listener;
        private DateTime lastUpdate;
        private bool disposed;
        private bool muted;

        public GameLink(Settings settings, KitStore kits, MusicPlayer player, KillEffects effects)
        {
            this.settings = settings;
            this.kits = kits;
            this.player = player;
            this.effects = effects;
            timer = new DispatcherTimer(TimeSpan.FromMilliseconds(200), DispatcherPriority.Normal, (_, _) => Tick(), dispatcher);
        }

        /// <summary>Raised on the UI thread when there is something new to show.</summary>
        public event Action Changed;

        public bool Muted
        {
            get => muted;
            set
            {
                muted = value;
                if (muted) player.Stop();
            }
        }

        public GameState Latest { get; private set; }
        public LinkState State { get; private set; } = LinkState.Waiting;
        /// <summary>Why the game's configuration could not be written, or null.</summary>
        public string ConfigProblem { get; private set; }
        /// <summary>True when CS2 must be restarted to notice a new configuration.</summary>
        public bool ConfigChanged { get; private set; }

        /// <summary>Starts listening and installs the configuration. Uses another port if the chosen one is taken.</summary>
        public void Start()
        {
            listener?.Stop();
            listener = null;
            for (int port = settings.Port; listener == null && port < settings.Port + 10 && port <= 65535; port++)
            {
                var candidate = new GameStateListener(port);
                candidate.NewGameState += Receive;
                if (!candidate.Start()) continue;
                listener = candidate;
                if (port != settings.Port)
                {
                    Logger.Log($"Port {settings.Port} is in use, using {port}");
                    settings.Port = port;
                    settings.Save();
                }
            }
            InstallConfig();
            UpdateState();
            Changed?.Invoke();
        }

        public void InstallConfig()
        {
            ConfigProblem = null;
            if (GameInstallLocator.TryResolveGameDirectory(settings.GameFolder, out string folder)) settings.GameFolder = folder;
            else if (GameInstallLocator.AutoDetectCS2Path() is { } found) settings.GameFolder = found;
            else
            {
                settings.GameFolder = "";
                return;
            }
            settings.Save();

            try
            {
                using Stream resource = typeof(GameLink).Assembly.GetManifestResourceStream("FragFlash.gsi.cfg");
                using var reader = new StreamReader(resource);
                string config = reader.ReadToEnd().Replace("{PORT}", settings.Port.ToString());
                string path = Path.Combine(GameInstallLocator.GetConfigDirectory(settings.GameFolder), ConfigName);
                if (File.Exists(path) && File.ReadAllText(path) == config) return;
                Files.WriteAtomically(path, config);
                ConfigChanged = true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Logger.LogError("Game configuration could not be written", ex);
                ConfigProblem = ex.Message;
            }
        }

        private void Receive(GameState gs)
        {
            dispatcher.BeginInvoke(DispatcherPriority.Send, () =>
            {
                if (!disposed) Handle(gs);
            });
        }

        private void Handle(GameState gs)
        {
            Latest = gs;
            lastUpdate = DateTime.UtcNow;
            ConfigChanged = false;
            // Pictures first, because they must appear at once.
            effects.OnGameState(gs);
            Play(director.Update(gs, DateTime.UtcNow));
            UpdateState();
            UpdateVolume();
            Changed?.Invoke();
        }

        private void Tick()
        {
            Play(director.Tick(DateTime.UtcNow));
            UpdateVolume();
            LinkState before = State;
            UpdateState();
            if (State == before) return;
            if (State == LinkState.Lost)
            {
                Latest = null;
                player.Stop();
            }
            Changed?.Invoke();
        }

        private void Play(List<MusicEvent> cues)
        {
            if (director.Stop)
            {
                director.Stop = false;
                if (player.Preview == null) player.Stop();
            }
            MusicKit kit = kits.Find(settings.SelectedKit);
            // Do not talk over the kit editor.
            if (cues.Count == 0 || kit == null || muted || !settings.MusicEnabled || player.Preview != null) return;
            // Several things can happen in one update. The last one that has music wins.
            for (int i = cues.Count - 1; i >= 0; i--)
            {
                Track track = cues[i] == MusicEvent.Mvp ? kit.PickMvp(director.MvpKills) : kit.Pick(cues[i]);
                if (track == null)
                {
                    // Old music must not run on into a new round.
                    if (cues[i] == MusicEvent.RoundStart) player.Stop();
                    continue;
                }
                Logger.LogEvent("Music", $"{cues[i]}: {track.File}" + (cues[i] == MusicEvent.Mvp ? $", kills={director.MvpKills}" : ""));
                try { player.Play(kit.PathOf(track), track, cues[i] == MusicEvent.MainMenu, MusicEvents.DefaultLength(cues[i]), cues[i] == MusicEvent.Mvp); }
                catch (Exception ex) { Logger.LogError($"Track could not be played: {track.File}", ex); }
                return;
            }
        }

        /// <summary>Call when another kit was chosen, so that menu music changes right away.</summary>
        public void KitChanged()
        {
            if (player.Preview != null) return;
            player.Stop();
            if (director.InMenu && State == LinkState.Connected) Play(new List<MusicEvent> { MusicEvent.MainMenu });
        }

        private void UpdateVolume()
        {
            bool audible = !settings.MuteWhenInactive || WinAPI.GetActiveProcess() == "cs2";
            player.GameVolume = !audible ? 0 : director.Alive ? settings.AliveVolume / 100f : 1;
        }

        private void UpdateState()
        {
            if (listener == null) State = LinkState.PortBusy;
            else if (lastUpdate != default) State = DateTime.UtcNow - lastUpdate < Silence ? LinkState.Connected : LinkState.Lost;
            else State = settings.GameFolder == "" ? LinkState.NoGame : LinkState.Waiting;
        }

        public void Dispose()
        {
            disposed = true;
            timer.Stop();
            listener?.Stop();
        }
    }
}
