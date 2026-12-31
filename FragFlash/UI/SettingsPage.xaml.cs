using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Threading;

namespace FragFlash
{
    public partial class SettingsPage : UserControl, IPage
    {
        private readonly DispatcherTimer levelTimer = new() { Interval = TimeSpan.FromMilliseconds(50) };
        private bool filling, pickingKey;

        public SettingsPage()
        {
            InitializeComponent();
            AboutTitle.Text = "FragFlash " + Updates.Current.ToString(3);
            levelTimer.Tick += (_, _) => LevelBar.Width = LevelBack.ActualWidth * Math.Sqrt(Hub.VoiceMix.VoiceLevel);
        }

        public void Enter()
        {
            Hub.Link.Changed += ShowGame;
            DataContext = null;
            DataContext = Hub.Settings;
            PortBox.Text = Hub.Settings.Port.ToString();
            AutostartBox.IsChecked = Autostart.Enabled;
            ShowGame();
            Hub.VoiceMix.Changed += ShareChanged;
            FillDevices();
            ShowShare();
        }

        public void Leave()
        {
            Hub.Link.Changed -= ShowGame;
            Hub.VoiceMix.Changed -= ShareChanged;
            levelTimer.Stop();
        }

        private void ShareChanged() => Dispatcher.BeginInvoke(ShowShare);

        private void FillDevices()
        {
            filling = true;
            Fill(MicrophoneBox, VoiceMix.Microphones(), Hub.Settings.ShareMicrophone, "Standard microphone");
            List<AudioDevice> cables = VoiceMix.Cables();
            Fill(CableBox, cables, Hub.Settings.ShareCable, null);
            NoCable.Visibility = cables.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            filling = false;
        }

        /// <summary>Keeps a chosen device in the list while it is unplugged.</summary>
        private static void Fill(ComboBox box, List<AudioDevice> devices, string chosen, string standard)
        {
            if (standard != null) devices.Insert(0, new AudioDevice("", standard));
            if (chosen != "" && !devices.Exists(device => device.Id == chosen)) devices.Add(new AudioDevice(chosen, "Not connected"));
            box.ItemsSource = devices;
            box.SelectedItem = devices.Find(device => device.Id == chosen) ?? (devices.Count > 0 ? devices[0] : null);
        }

        private void ShowShare()
        {
            bool on = Hub.Settings.ShareEnabled;
            KeyRow.Visibility = Hub.Settings.ShareHoldKey ? Visibility.Visible : Visibility.Collapsed;
            KeyButton.Content = pickingKey ? "Press a key..." : TalkKey.Display(Hub.Settings.ShareKey);
            KeyDefault.Content = "Use default (" + TalkKey.Display(TalkKey.Default) + ")";
            KeyDefault.IsEnabled = Hub.Settings.ShareKey != TalkKey.Default;
            ShareOptions.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
            if (on && !levelTimer.IsEnabled && IsVisible) levelTimer.Start();
            else if (!on) levelTimer.Stop();
            ShareStatus.Text = Hub.VoiceMix.Problem
                ?? (!Hub.VoiceMix.Running ? "Starting…"
                    : CableBox.SelectedItem is AudioDevice cable
                        ? $"Working. In CS2, open Settings, Audio, and choose \"{VoiceMix.MicrophoneNameOf(cable)}\" as the voice input device."
                        : "Working.");
        }

        private void ChooseMicrophone(object sender, SelectionChangedEventArgs e)
        {
            if (filling || MicrophoneBox.SelectedItem is not AudioDevice device) return;
            Hub.Settings.ShareMicrophone = device.Id;
            Hub.ApplyVoiceMix();
            Hub.SaveSoon();
        }

        private void ChooseCable(object sender, SelectionChangedEventArgs e)
        {
            if (filling || CableBox.SelectedItem is not AudioDevice device) return;
            Hub.Settings.ShareCable = device.Id;
            Hub.ApplyVoiceMix();
            Hub.SaveSoon();
            ShowShare();
        }

        private void ChangeKey(object sender, RoutedEventArgs e)
        {
            pickingKey = true;
            KeyButton.Focus();
            ShowShare();
        }

        private void PickKey(object sender, KeyEventArgs e)
        {
            if (!pickingKey) return;
            e.Handled = true;
            SetKey(e.Key == Key.Escape ? null : TalkKey.NameOf(e.Key == Key.System ? e.SystemKey : e.Key));
        }

        private void PickMouse(object sender, MouseButtonEventArgs e)
        {
            if (!pickingKey || TalkKey.NameOf(e.ChangedButton) is not { } name) return;
            e.Handled = true;
            SetKey(name);
        }

        private void StopKeyChange(object sender, KeyboardFocusChangedEventArgs e) => SetKey(null);
        private void ResetKey(object sender, RoutedEventArgs e) => SetKey(TalkKey.Default);

        private void SetKey(string name)
        {
            pickingKey = false;
            if (name != null && TalkKey.IsValid(name))
            {
                Hub.Settings.ShareKey = name;
                Hub.SaveSoon();
            }
            ShowShare();
        }

        private void GetCable(object sender, RoutedEventArgs e) => Ui.Launch(VoiceMix.CableWebsite);

        private void ShowGame() => GameText.Text = Hub.Settings.GameFolder == "" ? "CS2 was not found" : Hub.Settings.GameFolder;

        private void OnEdited(object sender, DataTransferEventArgs e)
        {
            Hub.ApplySound();
            Hub.ApplyVoiceMix();
            ShowShare();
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
