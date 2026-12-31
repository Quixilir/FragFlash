using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;

namespace FragFlash
{
    public partial class SettingsPage : UserControl, IPage
    {
        public SettingsPage()
        {
            InitializeComponent();
            AboutTitle.Text = "FragFlash " + Updates.Current.ToString(3);
        }

        public void Enter()
        {
            Hub.Link.Changed += ShowGame;
            DataContext = null;
            DataContext = Hub.Settings;
            PortBox.Text = Hub.Settings.Port.ToString();
            AutostartBox.IsChecked = Autostart.Enabled;
            ShowGame();
        }

        public void Leave() => Hub.Link.Changed -= ShowGame;

        private void ShowGame() => GameText.Text = Hub.Settings.GameFolder == "" ? "CS2 was not found" : Hub.Settings.GameFolder;

        private void OnEdited(object sender, DataTransferEventArgs e)
        {
            Hub.ApplySound();
            Hub.SaveSoon();
        }

        public static void ChooseGameFolder()
        {
            if (Ui.OpenFolder("Choose the Counter-Strike 2 folder", Hub.Settings.GameFolder) is not { } folder) return;
            if (!GameInstallLocator.TryResolveGameDirectory(folder, out string resolved))
            {
                Dialog.Show("CS2 is not in this folder", "It is usually called \"Counter-Strike Global Offensive\", inside steamapps\\common.");
                return;
            }
            Hub.Settings.GameFolder = resolved;
            Hub.Link.Start();
        }

        private void ChooseGame(object sender, RoutedEventArgs e) => ChooseGameFolder();

        private void ApplyPort(object sender, RoutedEventArgs e)
        {
            if (!int.TryParse(PortBox.Text, out int port) || port is < 1024 or > 65535)
            {
                Dialog.Show("This port cannot be used", "Choose a number from 1024 to 65535.");
                return;
            }
            Hub.Settings.Port = port;
            Hub.Link.Start();
            PortBox.Text = Hub.Settings.Port.ToString();
            if (Hub.Link.State == LinkState.PortBusy) Dialog.Show("This port is in use", "Choose a different one.");
            else Dialog.Show($"FragFlash now uses port {Hub.Settings.Port}", "If CS2 is open, restart it once.");
        }

        private void ToggleAutostart(object sender, RoutedEventArgs e)
        {
            try { Autostart.Enabled = AutostartBox.IsChecked == true; }
            catch (Exception ex)
            {
                AutostartBox.IsChecked = Autostart.Enabled;
                Dialog.Show("This could not be changed", ex.Message);
            }
        }

        private void OpenData(object sender, RoutedEventArgs e) => Ui.Launch(Hub.DataFolder);
        private void OpenProject(object sender, RoutedEventArgs e) => Ui.Launch(Updates.Page);
        private void OpenChickBeat(object sender, RoutedEventArgs e) => Ui.Launch("https://github.com/TYFALY/ChickBeat");
        private void OpenJukebox(object sender, RoutedEventArgs e) => Ui.Launch("https://github.com/TYFALY/CS-Jukebox-V2");
    }
}
