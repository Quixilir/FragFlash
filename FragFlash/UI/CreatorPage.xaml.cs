using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;

namespace FragFlash
{
    public partial class CreatorPage : UserControl, IPage
    {
        private MusicKit kit;
        private bool filling;
        private CancellationTokenSource work;

        public CreatorPage()
        {
            InitializeComponent();
            Hub.Player.PreviewChanged += () => Dispatcher.BeginInvoke(ShowPlaying);
        }

        public bool IsBusy => work != null;

        public sealed class EventRow
        {
            public MusicEvent Event { get; init; }
            public string Name { get; init; }
            public string Tag { get; init; }
            public string Hint { get; init; }
            public bool IsMvp => Event == MusicEvent.Mvp;
            public bool ByKills { get; init; }
            public ObservableCollection<TrackRow> Tracks { get; init; }
        }

        public sealed class TrackRow : INotifyPropertyChanged
        {
            private bool isPlaying;
            public event PropertyChangedEventHandler PropertyChanged;
            public Track Track { get; init; }
            public MusicEvent Event { get; init; }
            public double Start { get => Track.Start; set { Track.Start = value; Notify(nameof(Start)); } }
            public double Length { get => Track.Length; set { Track.Length = value; Notify(nameof(Length)); } }
            public int Volume { get => Track.Volume; set { Track.Volume = value; Notify(nameof(Volume)); } }
            public bool IsPlaying
            {
                get => isPlaying;
                set
                {
                    isPlaying = value;
                    Notify(nameof(IsPlaying));
                }
            }
            private void Notify(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        }

        public void Enter()
        {
            Hub.Changed += Fill;
            if (kit == null || !Hub.Kits.Kits.Contains(kit)) kit = Hub.SelectedKit;
            Fill();
        }

        public void Leave()
        {
            Hub.Changed -= Fill;
            // Start and Length are saved when their box loses focus.
            if (IsKeyboardFocusWithin) Keyboard.ClearFocus();
            if (Hub.Player.Preview != null) Hub.Player.Stop();
        }

        public void Open(MusicKit newKit)
        {
            kit = newKit;
            Fill();
        }

        private void Fill()
        {
            if (kit != null && !Hub.Kits.Kits.Contains(kit)) kit = Hub.SelectedKit;
            filling = true;
            KitBox.ItemsSource = Hub.Kits.Kits.ToList();
            KitBox.SelectedItem = kit;
            filling = false;
            KitBox.IsEnabled = RenameButton.IsEnabled = DeleteButton.IsEnabled = kit != null && !IsBusy;
            Editor.Visibility = kit == null ? Visibility.Collapsed : Visibility.Visible;
            Editor.IsEnabled = !IsBusy;
            if (kit == null)
            {
                ShowPlaying();
                return;
            }

            Artwork.Source = Ui.LoadImage(kit.ArtworkPath, 160);
            ClearArtworkButton.IsEnabled = Artwork.Source != null;
            Events.ItemsSource = MusicEvents.All.SelectMany(item =>
                item.Event == MusicEvent.Mvp && kit.MvpByKills ? MusicEvents.MvpKills.Prepend(item) : new[] { item }).Select(item => new EventRow
            {
                Event = item.Event, Name = item.Name, Tag = item.Tag, Hint = item.Hint, ByKills = kit.MvpByKills,
                Tracks = new(kit.For(item.Event).Select(track => new TrackRow { Track = track, Event = item.Event }))
            }).ToList();
            ShowPlaying();
        }

        private void ShowPlaying()
        {
            Track playing = Hub.Player.Preview;
            StopButton.IsEnabled = Hub.Player.IsPlaying;
            foreach (EventRow row in Events.ItemsSource?.Cast<EventRow>() ?? Enumerable.Empty<EventRow>())
                foreach (TrackRow track in row.Tracks) track.IsPlaying = track.Track == playing;
        }

        private void OnEdited(object sender, DataTransferEventArgs e) => Save();

        private void Save()
        {
            if (kit == null) return;
            try { Hub.Kits.Save(kit); }
            catch (Exception ex) { Dialog.Show("The kit could not be saved", ex.Message); }
        }

        private void CommitOnEnter(object sender, KeyEventArgs e)
        {
            if (e.Key != Key.Enter) return;
            BindingExpression binding = ((TextBox)sender).GetBindingExpression(TextBox.TextProperty);
            binding.UpdateSource();
            // Shows the text as it was understood.
            binding.UpdateTarget();
        }

        private void ChooseKit(object sender, SelectionChangedEventArgs e)
        {
            if (filling || KitBox.SelectedItem is not MusicKit chosen) return;
            Hub.Player.Stop();
            Open(chosen);
        }

        public static void CreateKit(MainWindow window)
        {
            if (Dialog.AskName("New music kit", "My kit") is not { } name) return;
            try
            {
                MusicKit created = Hub.Kits.Create(name);
                if (Hub.SelectedKit == null) Hub.SelectKit(created);
                Hub.NotifyChanged();
                window.OpenCreator(created);
            }
            catch (Exception ex) { Dialog.Show("The kit could not be made", ex.Message); }
        }

        public static void DeleteKit(MusicKit kit)
        {
            if (!Dialog.Confirm($"Delete \"{kit.Name}\"?", "The kit and its music move to the Recycle Bin. Your original files stay where they are.", "Delete", true)) return;
            try
            {
                Hub.Player.StopNow();
                bool selected = kit == Hub.SelectedKit;
                Hub.Kits.Delete(kit);
                Hub.Settings.UpdateLinkedKit(kit.Name, "");
                if (selected) Hub.SelectKit(Hub.Kits.Kits.FirstOrDefault());
                Hub.NotifyChanged();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OperationCanceledException)
            {
                Dialog.Show("The kit could not be deleted", ex.Message);
            }
        }

        private void Create(object sender, RoutedEventArgs e) => CreateKit((MainWindow)Window.GetWindow(this));
        private void Delete(object sender, RoutedEventArgs e) => DeleteKit(kit);

        private void Rename(object sender, RoutedEventArgs e)
        {
            if (Dialog.AskName("Rename kit", kit.Name) is not { } name) return;
            string old = kit.Name;
            try
            {
                Hub.Player.StopNow();
                Hub.Kits.Rename(kit, name);
                Hub.Settings.UpdateLinkedKit(old, kit.Name);
                Hub.NotifyChanged();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Dialog.Show("The kit could not be renamed", ex.Message);
            }
        }

        private void PlayTrack(object sender, RoutedEventArgs e)
        {
            var row = (TrackRow)((FrameworkElement)sender).DataContext;
            if (Hub.Player.Preview == row.Track)
            {
                Hub.Player.Stop();
                return;
            }
            try { Hub.Player.PlayPreview(kit.PathOf(row.Track), row.Track, MusicEvents.DefaultLength(row.Event)); }
            catch (Exception ex) { Dialog.Show("This track cannot be played", ex.Message); }
        }

        private void StopSound(object sender, RoutedEventArgs e)
        {
            Hub.Player.Stop();
            ShowPlaying();
        }

        private void AddTrack(object sender, RoutedEventArgs e)
        {
            var row = (EventRow)((FrameworkElement)sender).DataContext;
            if (Ui.OpenFile("Choose music for: " + row.Name, Ui.AudioFilter) is { } path) _ = AddTrackAsync(row, path);
        }

        private void DropTrack(object sender, DragEventArgs e)
        {
            var row = (EventRow)((FrameworkElement)sender).DataContext;
            if (Ui.DroppedFile(e, KitStore.AudioExtensions) is { } path) _ = AddTrackAsync(row, path);
        }

        private async Task AddTrackAsync(EventRow row, string path)
        {
            MusicKit target = kit;
            try
            {
                string name = await Task.Run(() =>
                {
                    // Finds out now, not in the middle of a match, whether the file can be played.
                    using (MusicPlayer.OpenAudio(path)) { }
                    return KitStore.AddFile(target, path);
                });
                target.For(row.Event).Add(new Track { File = name });
                Hub.Kits.Save(target);
                Hub.NotifyChanged();
            }
            catch (Exception ex) { Dialog.Show("This file cannot be used", ex.Message); }
        }

        private void RemoveTrack(object sender, RoutedEventArgs e)
        {
            var row = (TrackRow)((FrameworkElement)sender).DataContext;
            if (Hub.Player.Preview == row.Track) Hub.Player.StopNow();
            kit.For(row.Event).Remove(row.Track);
            Save();
            KitStore.RemoveUnusedFiles(kit);
            Hub.NotifyChanged();
        }

        private void ToggleMvpByKills(object sender, RoutedEventArgs e)
        {
            if (Hub.Player.Preview != null) Hub.Player.Stop();
            kit.MvpByKills = ((CheckBox)sender).IsChecked == true;
            Save();
            Fill();
        }

        private void ChooseArtwork(object sender, RoutedEventArgs e)
        {
            if (Ui.OpenFile("Choose artwork", Ui.ImageFilter) is { } path) SetArtwork(path);
        }

        private void DropArtwork(object sender, DragEventArgs e)
        {
            if (Ui.DroppedFile(e, KitStore.ImageExtensions) is { } path) SetArtwork(path);
        }

        private void ClearArtwork(object sender, RoutedEventArgs e) => SetArtwork(null);

        private void SetArtwork(string path)
        {
            if (path != null && Ui.LoadImage(path, 64) == null)
            {
                Dialog.Show("This picture cannot be used", "Choose a PNG, JPG or BMP picture.");
                return;
            }
            try
            {
                kit.Artwork = path == null ? "" : KitStore.AddFile(kit, path);
                Hub.Kits.Save(kit);
                KitStore.RemoveUnusedFiles(kit);
                Hub.NotifyChanged();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Dialog.Show("The picture could not be copied", ex.Message); }
        }

        private void ChooseSong(object sender, RoutedEventArgs e)
        {
            if (Ui.OpenFile("Choose a song", Ui.AudioFilter) is { } path) UseSong(path);
        }

        private void DropSong(object sender, DragEventArgs e)
        {
            if (!IsBusy && Ui.DroppedFile(e, KitStore.AudioExtensions) is { } path) UseSong(path);
        }

        private void UseSong(string path)
        {
            _ = RunAsync((progress, _) => MakeKitAsync(path, Path.GetFileNameWithoutExtension(path), null, progress));
        }

        private void LinkKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter) ImportLink(sender, e);
        }

        private void ImportLink(object sender, RoutedEventArgs e)
        {
            string link = LinkBox.Text.Trim();
            if (link == "" || IsBusy) return;
            if (!LinkImporter.AskToInstall()) return;

            _ = RunAsync(async (progress, cancel) =>
            {
                if (!Hub.Importer.IsReady) await Hub.Importer.InstallAsync(progress, cancel);
                string folder = Path.Combine(Hub.DataFolder, "tools", "download-" + Guid.NewGuid().ToString("N"));
                try
                {
                    LinkImporter.Song song = await Hub.Importer.GetAsync(link, folder, progress, cancel);
                    await MakeKitAsync(song.File, song.Title, song.Artwork, progress);
                    LinkBox.Text = "";
                }
                finally
                {
                    try { if (Directory.Exists(folder)) Directory.Delete(folder, true); }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Logger.LogError("Download folder could not be removed", ex); }
                }
            });
        }

        /// <summary>Fills the open kit when it is empty, and otherwise makes a new one, so nothing is overwritten.</summary>
        private async Task MakeKitAsync(string song, string title, string artwork, IProgress<string> progress)
        {
            progress.Report("Finding the best parts of the song...");
            MusicKit target = kit != null && !kit.AllTracks.Any() ? kit : null;
            bool created = target == null;
            target ??= Hub.Kits.Create(title);
            try
            {
                await Task.Run(() =>
                {
                    KitMaker.Fill(target, song);
                    if (artwork != null && target.Artwork == "") target.Artwork = KitStore.AddFile(target, artwork);
                    Hub.Kits.Save(target);
                });
            }
            catch
            {
                if (created) Hub.Kits.Delete(target);
                else KitStore.RemoveUnusedFiles(target);
                throw;
            }
            kit = target;
            if (Hub.SelectedKit == null) Hub.SelectKit(target);
        }

        private async Task RunAsync(Func<IProgress<string>, CancellationToken, Task> action)
        {
            if (IsBusy) return;
            work = new CancellationTokenSource();
            SongInputs.Visibility = Visibility.Collapsed;
            BusyPanel.Visibility = Visibility.Visible;
            Fill();
            try { await action(new Progress<string>(text => BusyText.Text = text), work.Token); }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                Logger.LogError("Kit could not be made", ex);
                Dialog.Show("The kit could not be made", ex.Message);
            }
            finally
            {
                work.Dispose();
                work = null;
                SongInputs.Visibility = Visibility.Visible;
                BusyPanel.Visibility = Visibility.Collapsed;
                Hub.NotifyChanged();
                Fill();
            }
        }

        private void Cancel(object sender, RoutedEventArgs e) => work?.Cancel();
    }
}
