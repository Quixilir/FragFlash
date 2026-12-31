using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;

namespace FragFlash
{
    public partial class OverlayPage : UserControl, IPage
    {
        private const string NoKit = "Any kit";
        private bool filling;

        public OverlayPage()
        {
            InitializeComponent();
            WeaponBox.ItemsSource = OverlayFolders.Weapons;
            WeaponBox.DisplayMemberPath = "Value";
            WeaponBox.SelectedValuePath = "Key";
            WeaponBox.SelectedValue = "awp";
            Picker.PositionChanged += ShowPosition;
            WeaponList.Edited += Hub.SaveSoon;

            Test("Kill", new KillEvent());
            Test("Headshot", new KillEvent { Headshot = true });
            Test("Knife", new KillEvent { Knife = true });
            Test("2K", new KillEvent { RoundKills = 2 });
            Test("3K", new KillEvent { RoundKills = 3 });
            Test("4K", new KillEvent { RoundKills = 4 });
            Test("Ace", new KillEvent { RoundKills = 5, Ace = true });
            Test("Rare", new KillEvent(), true);
            AddTest("Death", () => Hub.Effects.TestAsync(Copy(), Moment.Death, Ui.TestArea));
            AddTest("MVP", () => Hub.Effects.TestAsync(Copy(), Moment.Mvp, Ui.TestArea));
            AddTest("Win", () => Hub.Effects.TestAsync(Copy(), Moment.RoundWin, Ui.TestArea));
            AddTest("Loss", () => Hub.Effects.TestAsync(Copy(), Moment.RoundLoss, Ui.TestArea));
            AddTest("Assist", () => Hub.Effects.TestAsync(Copy(), Moment.Assist, Ui.TestArea));
            AddTest("Glow and stats", () => Hub.Effects.TestAmbientAsync(Copy(), Ui.TestArea));
        }

        private static KillOverlaySettings Profile => Hub.Settings.Profile;

        private static KillOverlaySettings Copy() => Profile.Clone().Normalize();

        private void Test(string text, KillEvent kill, bool rare = false)
        {
            AddTest(text, () => Hub.Effects.TestAsync(Copy(), kill, Ui.TestArea, rare));
        }

        private void AddTest(string text, Func<Task> run)
        {
            var button = new Button { Content = text, Padding = new Thickness(11, 5, 11, 5), Margin = new Thickness(0, 0, 6, 4), FontSize = 12.5 };
            button.Click += (_, _) => _ = run();
            Tests.Children.Add(button);
        }

        public void Enter()
        {
            Hub.Changed += Fill;
            Fill();
        }

        public void Leave() => Hub.Changed -= Fill;

        private void Fill()
        {
            filling = true;
            ProfileBox.ItemsSource = Hub.Settings.Profiles.ToList();
            ProfileBox.SelectedItem = Profile;
            DeleteButton.IsEnabled = Hub.Settings.Profiles.Count > 1;
            KitBox.ItemsSource = Hub.Kits.Kits.Select(kit => kit.Name).Prepend(NoKit).ToList();
            KitBox.SelectedItem = Hub.Kits.Find(Profile.LinkedKit)?.Name ?? NoKit;
            // The profile does not announce changes, so show it from scratch.
            DataContext = null;
            DataContext = Profile;
            WeaponList.Show(Profile);
            filling = false;
            ShowFolder();
            ShowPosition();
        }

        private void OnEdited(object sender, DataTransferEventArgs e)
        {
            if (!filling) Hub.SaveSoon();
        }

        private void ShowPosition() => PositionText.Text = $"Across {Picker.Across}%, down {Picker.Down}%";

        private void ShowFolder()
        {
            string folder = Profile.PictureFolder;
            FolderText.Text = folder == "" ? "No folder chosen" : folder;
            FolderText.Foreground = Ui.Brush(folder == "" ? "Muted" : "Text");
            if (folder == "") FoundText.Text = "Choose a folder with PNG, JPG, GIF or BMP pictures.";
            else if (!Directory.Exists(folder)) FoundText.Text = "This folder no longer exists.";
            else
            {
                var files = KillPictureLibrary.Scan(folder);
                int special = files.Where(pair => pair.Key != OverlayFolders.Main).Sum(pair => pair.Value.Count);
                int main = files[OverlayFolders.Main].Count;
                FoundText.Text = $"Found {main} main picture{(main == 1 ? "" : "s")} and {special} in subfolders.";
            }
        }

        private void ChooseTab(object sender, RoutedEventArgs e)
        {
            // Also runs while the page is still being built.
            if (Panels == null) return;
            int index = Tabs.Children.IndexOf((UIElement)e.OriginalSource);
            for (int i = 0; i < Panels.Children.Count; i++)
                Panels.Children[i].Visibility = i == index ? Visibility.Visible : Visibility.Collapsed;
        }

        private void ChooseProfile(object sender, SelectionChangedEventArgs e)
        {
            if (!filling && ProfileBox.SelectedItem is KillOverlaySettings profile) Hub.SelectProfile(profile);
        }

        private void LinkKit(object sender, SelectionChangedEventArgs e)
        {
            if (filling || KitBox.SelectedItem is not string name) return;
            if (name == NoKit) name = "";
            // A kit can only bring up one profile, so the latest choice wins.
            else Hub.Settings.Profiles.Where(other => other.LinkedKit.Equals(name, StringComparison.OrdinalIgnoreCase)).ToList().ForEach(other => other.LinkedKit = "");
            Profile.LinkedKit = name;
            Hub.SaveSoon();
        }

        private void NewProfile(object sender, RoutedEventArgs e)
        {
            if (Dialog.AskName("New profile", "My profile", "It starts as a copy of the current profile.") is not { } name) return;
            KillOverlaySettings profile = Profile.Clone();
            profile.Name = Hub.Settings.FreeProfileName(name);
            profile.LinkedKit = "";
            Hub.Settings.Profiles.Add(profile);
            Hub.SelectProfile(profile);
        }

        private void RenameProfile(object sender, RoutedEventArgs e)
        {
            if (Dialog.AskName("Rename profile", Profile.Name) is not { } name) return;
            KillOverlaySettings profile = Profile;
            profile.Name = Hub.Settings.FreeProfileName(name, profile);
            Hub.Settings.ActiveProfile = profile.Name;
            Hub.NotifyChanged();
        }

        private void DeleteProfile(object sender, RoutedEventArgs e)
        {
            if (!Dialog.Confirm($"Delete the profile \"{Profile.Name}\"?", "Its settings are lost. Your pictures and sounds are not deleted.", "Delete", true)) return;
            Hub.Settings.Profiles.Remove(Profile);
            Hub.Settings.ActiveProfile = Hub.Settings.Profiles[0].Name;
            Hub.NotifyChanged();
        }

        private async void ExportProfile(object sender, RoutedEventArgs e)
        {
            KillOverlaySettings profile = Copy();
            if (Ui.SaveFile("Export overlay profile", "Overlay profile|*.zip", KitStore.CleanName(profile.Name) + " overlay.zip") is not { } path) return;
            IsEnabled = false;
            try { await Task.Run(() => OverlayPackage.Export(profile, path)); }
            catch (Exception ex) { Dialog.Show("The profile could not be exported", ex.Message); }
            finally { IsEnabled = true; }
        }

        private async void ImportProfile(object sender, RoutedEventArgs e)
        {
            if (Ui.OpenFile("Import overlay profile", "Overlay profile|*.zip") is not { } path) return;
            IsEnabled = false;
            try
            {
                KillOverlaySettings profile = await Task.Run(() => OverlayPackage.Import(path, Hub.OverlaysFolder, out _));
                profile.Name = Hub.Settings.FreeProfileName(profile.Name);
                Hub.Settings.Profiles.Add(profile);
                Hub.SelectProfile(profile);
            }
            catch (Exception ex) { Dialog.Show("The profile could not be imported", ex.Message); }
            finally { IsEnabled = true; }
        }

        private void ChooseFolder(object sender, RoutedEventArgs e)
        {
            if (Ui.OpenFolder("Choose the folder with your pictures", Profile.PictureFolder) is not { } folder) return;
            Profile.PictureFolder = folder;
            ShowFolder();
            Hub.SaveSoon();
        }

        private bool HasFolder()
        {
            if (Directory.Exists(Profile.PictureFolder)) return true;
            Dialog.Show("Choose a picture folder first", "The subfolders are made inside it.");
            return false;
        }

        private void OpenFolder(object sender, RoutedEventArgs e)
        {
            if (HasFolder()) Ui.Launch(Profile.PictureFolder);
        }

        private void OpenWeaponFolder(object sender, RoutedEventArgs e)
        {
            if (!HasFolder()) return;
            string folder = Path.Combine(Profile.PictureFolder, (string)WeaponBox.SelectedValue);
            if (TryCreate(folder)) Ui.Launch(folder);
        }

        private void CreateFolders(object sender, RoutedEventArgs e)
        {
            if (!HasFolder()) return;
            if (OverlayFolders.Special.All(name => TryCreate(Path.Combine(Profile.PictureFolder, name))))
                Dialog.Show("Subfolders created", string.Join(", ", OverlayFolders.Special) + "\n\nPut pictures in any of them. Empty ones are ignored.");
        }

        private static bool TryCreate(string folder)
        {
            try
            {
                Directory.CreateDirectory(folder);
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Dialog.Show("The folder could not be made", ex.Message);
                return false;
            }
        }

        private void ResetPosition(object sender, RoutedEventArgs e) => Picker.MoveTo(50, 75);
    }
}
