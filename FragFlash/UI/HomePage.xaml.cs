using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using CSGSI;

namespace FragFlash
{
    public partial class HomePage : UserControl, IPage
    {
        private bool filling;

        public HomePage()
        {
            InitializeComponent();
            VolumeRow.ValueChanged += () =>
            {
                if (filling) return;
                Hub.Settings.MusicVolume = VolumeRow.Value;
                Hub.ApplySound();
                Hub.SaveSoon();
            };
        }

        public void Enter()
        {
            Hub.Changed += Fill;
            Hub.Link.Changed += ShowGame;
            Fill();
            ShowGame();
        }

        public void Leave()
        {
            Hub.Changed -= Fill;
            Hub.Link.Changed -= ShowGame;
        }

        private void Fill()
        {
            filling = true;
            KillOverlaySettings profile = Hub.Settings.Profile;
            OverlayOn.IsChecked = profile.Enabled;
            ProfileBox.ItemsSource = Hub.Settings.Profiles.ToList();
            ProfileBox.SelectedItem = profile;
            string picture = KillPictureLibrary.Scan(profile.PictureFolder).Values.SelectMany(files => files).FirstOrDefault();
            OverlayPreview.Source = Ui.LoadImage(picture, 400);
            OverlayEmpty.Visibility = OverlayPreview.Source == null ? Visibility.Visible : Visibility.Collapsed;

            MusicKit kit = Hub.SelectedKit;
            MusicOn.IsChecked = Hub.Settings.MusicEnabled;
            KitBox.ItemsSource = Hub.Kits.Kits.ToList();
            KitBox.SelectedItem = kit;
            KitBox.IsEnabled = Hub.Kits.Kits.Count > 0;
            KitArtwork.Source = Ui.LoadImage(kit?.ArtworkPath, 400);
            KitEmpty.Visibility = KitArtwork.Source == null ? Visibility.Visible : Visibility.Collapsed;
            KitEmptyText.Text = kit == null ? "Make your first kit from a song on the Kit creator page." : "This kit has no artwork yet.";
            VolumeRow.Value = Hub.Settings.MusicVolume;
            filling = false;
        }

        private void ShowGame()
        {
            GameLink link = Hub.Link;
            (string icon, string color, string title, string text) = link.State switch
            {
                LinkState.Connected => ("\uE73E", "Good", "Connected to CS2", "FragFlash is receiving match data."),
                LinkState.NoGame => ("\uE783", "Bad", "CS2 was not found", "Choose the folder where Counter-Strike 2 is installed."),
                LinkState.PortBusy => ("\uE783", "Bad", "FragFlash cannot listen for match data",
                    $"Port {Hub.Settings.Port} and the ones after it are in use. Choose another port in Settings."),
                LinkState.Lost => ("\uE823", "Muted", "CS2 was closed", "Everything starts again when you open the game."),
                _ => ("\uE823", "Accent", "Waiting for CS2", link.ConfigChanged
                    ? "Setup is done. If CS2 is already open, restart it once."
                    : "Start the game. In its video settings, choose Fullscreen Windowed so that pictures can appear above it.")
            };
            if (link.ConfigProblem != null)
                (icon, color, title, text) = ("\uE783", "Bad", "The game could not be set up", link.ConfigProblem);
            StatusIcon.Text = icon;
            StatusIcon.Foreground = Ui.Brush(color);
            StatusTitle.Text = title;
            StatusText.Text = text;
            StatusButton.Visibility = link.State == LinkState.NoGame ? Visibility.Visible : Visibility.Collapsed;

            GameState gs = link.Latest;
            bool playing = gs != null && gs.Map.JSON != "{}";
            MatchEmpty.Visibility = playing ? Visibility.Collapsed : Visibility.Visible;
            MatchMap.Visibility = MatchGrid.Visibility = playing ? Visibility.Visible : Visibility.Collapsed;
            if (playing)
            {
                MatchMap.Text = $"{gs.Map.Name}   CT {gs.Map.TeamCT.Score} : {gs.Map.TeamT.Score} T";
                // While dead, the numbers belong to the watched player, so keep the last own ones.
                if (MomentTracker.IsLocalPlayer(gs) && gs.Player.MatchStats.Kills >= 0)
                {
                    ShowNumbers(MatchGrid, ("Kills", gs.Player.MatchStats.Kills.ToString()), ("Assists", gs.Player.MatchStats.Assists.ToString()),
                        ("Deaths", gs.Player.MatchStats.Deaths.ToString()), ("MVPs", gs.Player.MatchStats.MVPs.ToString()));
                }
            }

            SessionStats today = Hub.Effects.Stats;
            int percent = today.Kills == 0 ? 0 : today.Headshots * 100 / today.Kills;
            ShowNumbers(TodayGrid, ("Kills", today.Kills.ToString()), ("Deaths", today.Deaths.ToString()),
                ("Headshots", percent + "%"), ("Best round", today.BestStreak.ToString()));
        }

        private static void ShowNumbers(UniformGrid grid, params (string Name, string Value)[] numbers)
        {
            while (grid.Children.Count < numbers.Length)
            {
                var panel = new StackPanel();
                panel.Children.Add(new TextBlock { FontSize = 24, FontWeight = FontWeights.SemiBold });
                panel.Children.Add(new TextBlock { Style = (Style)Ui.Find("Hint") });
                grid.Children.Add(panel);
            }
            for (int i = 0; i < numbers.Length; i++)
            {
                UIElementCollection texts = ((StackPanel)grid.Children[i]).Children;
                ((TextBlock)texts[0]).Text = numbers[i].Value;
                ((TextBlock)texts[1]).Text = numbers[i].Name;
            }
        }

        private void ChooseGame(object sender, RoutedEventArgs e) => SettingsPage.ChooseGameFolder();

        private void ToggleOverlay(object sender, RoutedEventArgs e)
        {
            Hub.Settings.Profile.Enabled = OverlayOn.IsChecked == true;
            Hub.NotifyChanged();
        }

        private void ToggleMusic(object sender, RoutedEventArgs e)
        {
            Hub.Settings.MusicEnabled = MusicOn.IsChecked == true;
            Hub.ApplySound();
            Hub.SaveSoon();
        }

        private void ChooseProfile(object sender, SelectionChangedEventArgs e)
        {
            if (!filling && ProfileBox.SelectedItem is KillOverlaySettings profile) Hub.SelectProfile(profile);
        }

        private void ChooseKit(object sender, SelectionChangedEventArgs e)
        {
            if (!filling && KitBox.SelectedItem is MusicKit kit) Hub.SelectKit(kit);
        }

        private void TestOverlay(object sender, RoutedEventArgs e)
        {
            _ = Hub.Effects.TestAsync(Hub.Settings.Profile.Clone(), new KillEvent { Headshot = true }, Ui.TestArea);
        }

        private void OpenOverlay(object sender, RoutedEventArgs e) => ((MainWindow)Window.GetWindow(this)).OpenOverlay();

        private void ResetStats(object sender, RoutedEventArgs e)
        {
            if (!Dialog.Confirm("Reset today's stats?", "Kills, deaths and headshots start again from zero.", "Reset")) return;
            Hub.Effects.Stats.Reset();
            ShowGame();
        }
    }
}
