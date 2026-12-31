using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using Forms = System.Windows.Forms;

namespace FragFlash
{
    public partial class MainWindow : Window
    {
        private readonly Dictionary<RadioButton, UserControl> pages = new();
        private readonly Forms.NotifyIcon tray = new();
        private bool exiting;

        public MainWindow()
        {
            InitializeComponent();
            SetupTray();
            Hub.Link.Changed += ShowLink;
            StateChanged += (_, _) => OnStateChanged();
            ShowLink();
            NavHome.IsChecked = true;
            if (Hub.Settings.CheckForUpdates) _ = CheckForUpdateAsync();
            Loaded += (_, _) => ReportProblems();
        }

        public void OpenHome() => NavHome.IsChecked = true;
        public void OpenOverlay() => NavOverlay.IsChecked = true;
        public void OpenKits() => NavKits.IsChecked = true;

        public void OpenCreator(MusicKit kit)
        {
            NavCreator.IsChecked = true;
            ((CreatorPage)pages[NavCreator]).Open(kit);
        }

        private void Navigate(object sender, RoutedEventArgs e)
        {
            var button = (RadioButton)sender;
            if (!pages.TryGetValue(button, out UserControl page))
            {
                page = button == NavHome ? new HomePage()
                    : button == NavOverlay ? new OverlayPage()
                    : button == NavKits ? new KitsPage()
                    : button == NavCreator ? new CreatorPage()
                    : button == NavCommunity ? new CommunityPage()
                    : new SettingsPage();
                pages[button] = page;
            }
            // A page only listens for news while it is shown.
            (PageHost.Content as IPage)?.Leave();
            PageHost.Content = page;
            (page as IPage)?.Enter();
        }

        private void ReportProblems()
        {
            if (Hub.Settings.WasDamaged)
                Dialog.Show("Your settings could not be read", "FragFlash started with default settings. The old file was kept as settings.json.damaged.");
            if (Hub.Kits.Skipped.Count > 0)
                Dialog.Show("Some music kits could not be read", string.Join("\n", Hub.Kits.Skipped));
        }

        private void ShowLink()
        {
            (string text, string color) = Hub.Link.State switch
            {
                LinkState.Connected => ("Connected to CS2", "Good"),
                LinkState.NoGame => ("CS2 not found", "Bad"),
                LinkState.PortBusy => ("Port is in use", "Bad"),
                LinkState.Lost => ("CS2 was closed", "Muted"),
                _ => ("Waiting for CS2", "Accent")
            };
            LinkText.Text = text;
            LinkDot.Fill = Ui.Brush(color);
        }

        private void ToggleMute(object sender, RoutedEventArgs e) => SetMuted(MuteBox.IsChecked == true);

        private void SetMuted(bool muted)
        {
            MuteBox.IsChecked = muted;
            Hub.Effects.Muted = muted;
            Hub.Link.Muted = muted;
        }

        private async System.Threading.Tasks.Task CheckForUpdateAsync()
        {
            try
            {
                if (await Updates.FindAsync() == null) return;
                UpdateButton.Visibility = Visibility.Visible;
            }
            catch (Exception ex) { Logger.LogError("Update check failed", ex); }
        }

        private void OpenUpdate(object sender, RoutedEventArgs e) => Ui.Launch(Updates.Page + "/releases/latest");

        private void SetupTray()
        {
            var menu = new Forms.ContextMenuStrip();
            var mute = new Forms.ToolStripMenuItem("Mute everything", null, (_, _) => SetMuted(!Hub.Effects.Muted));
            var kits = new Forms.ToolStripMenuItem("Music kit");
            var profiles = new Forms.ToolStripMenuItem("Overlay profile");
            menu.Items.AddRange(new Forms.ToolStripItem[]
            {
                new Forms.ToolStripMenuItem("Open FragFlash", null, (_, _) => Restore()), new Forms.ToolStripSeparator(),
                mute, kits, profiles, new Forms.ToolStripSeparator(),
                new Forms.ToolStripMenuItem("Exit", null, (_, _) => Exit())
            });
            // Without a first entry a submenu would not get an arrow.
            kits.DropDownItems.Add("");
            profiles.DropDownItems.Add("");
            menu.Opening += (_, _) =>
            {
                mute.Checked = Hub.Effects.Muted;
                Fill(kits, Hub.Kits.Kits.Select(kit => (kit.Name, kit == Hub.SelectedKit, (Action)(() => Hub.SelectKit(kit)))));
                Fill(profiles, Hub.Settings.Profiles.Select(profile =>
                    (profile.Name, profile == Hub.Settings.Profile, (Action)(() => Hub.SelectProfile(profile)))));
            };

            using (System.IO.Stream icon = System.Windows.Application.GetResourceStream(new Uri("pack://application:,,,/Assets/fragflash.ico")).Stream)
                tray.Icon = new System.Drawing.Icon(icon, Forms.SystemInformation.SmallIconSize);
            tray.Text = "FragFlash";
            tray.ContextMenuStrip = menu;
            tray.MouseClick += (_, e) => { if (e.Button == Forms.MouseButtons.Left) Restore(); };
            tray.Visible = true;
        }

        private static void Fill(Forms.ToolStripMenuItem menu, IEnumerable<(string Name, bool Selected, Action Select)> items)
        {
            menu.DropDownItems.Clear();
            foreach (var item in items)
                menu.DropDownItems.Add(new Forms.ToolStripMenuItem(item.Name.Replace("&", "&&"), null, (_, _) => item.Select()) { Checked = item.Selected });
            menu.Enabled = menu.DropDownItems.Count > 0;
        }

        public void Restore()
        {
            Show();
            if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
            Activate();
        }

        private void OnStateChanged()
        {
            // A maximized window without a border would lose its edges off screen.
            Root.Margin = WindowState == WindowState.Maximized ? new Thickness(7) : default;
            MaximizeButton.Content = WindowState == WindowState.Maximized ? "\uE923" : "\uE922";
            if (WindowState == WindowState.Minimized && Hub.Settings.MinimizeToTray) Hide();
        }

        private void Minimize(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
        private void ToggleMaximize(object sender, RoutedEventArgs e) =>
            WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
        private void CloseWindow(object sender, RoutedEventArgs e) => Close();

        private void Exit()
        {
            exiting = true;
            Close();
        }

        protected override void OnClosing(CancelEventArgs e)
        {
            // Pages save text that is still being typed.
            (PageHost.Content as IPage)?.Leave();
            if (!exiting && pages.TryGetValue(NavCreator, out UserControl creator) && ((CreatorPage)creator).IsBusy &&
                !Dialog.Confirm("A kit is still being made", "Closing FragFlash now stops it.", "Close anyway", true)) e.Cancel = true;
            base.OnClosing(e);
        }

        protected override void OnClosed(EventArgs e)
        {
            tray.Dispose();
            base.OnClosed(e);
            System.Windows.Application.Current.Shutdown();
        }
    }

    /// <summary>A page that wants to know when it is shown and hidden.</summary>
    public interface IPage
    {
        void Enter();
        void Leave();
    }
}
