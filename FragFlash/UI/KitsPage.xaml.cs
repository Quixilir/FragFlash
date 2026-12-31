using System;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace FragFlash
{
    public partial class KitsPage : UserControl, IPage
    {
        private const string Subreddit = "https://www.reddit.com/r/CSJukeboxV2Kits/";
        private readonly DownloadWatcher watcher = new();

        public KitsPage()
        {
            InitializeComponent();
            watcher.Found += path => _ = OfferAsync(path);
            watcher.Stopped += () => Watching.Visibility = Visibility.Collapsed;
        }

        public sealed class Item
        {
            public MusicKit Kit { get; init; }
            public ImageSource Image { get; init; }
            public string Details { get; init; }
            public bool IsActive { get; init; }
        }

        public void Enter()
        {
            Hub.Changed += Fill;
            Fill();
        }

        public void Leave() => Hub.Changed -= Fill;

        private void Fill()
        {
            List.ItemsSource = Hub.Kits.Kits.Select(kit => new Item
            {
                Kit = kit,
                Image = Ui.LoadImage(kit.ArtworkPath, 300),
                Details = $"{MusicEvents.All.Count(item => kit.For(item.Event).Count > 0)} of {MusicEvents.All.Count} events have music",
                IsActive = kit == Hub.SelectedKit
            }).ToList();
            Empty.Visibility = Hub.Kits.Kits.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        private static MusicKit KitOf(object sender) => ((Item)((FrameworkElement)sender).DataContext).Kit;

        private MainWindow Main => (MainWindow)Window.GetWindow(this);

        private void Create(object sender, RoutedEventArgs e) => CreatorPage.CreateKit(Main);
        private void EditKit(object sender, RoutedEventArgs e) => Main.OpenCreator(KitOf(sender));
        private void UseKit(object sender, RoutedEventArgs e) => Hub.SelectKit(KitOf(sender));

        private void Delete(object sender, RoutedEventArgs e) => CreatorPage.DeleteKit(KitOf(sender));

        private async void Export(object sender, RoutedEventArgs e)
        {
            MusicKit kit = KitOf(sender);
            if (Ui.SaveFile("Export music kit", "Music kit|*.zip", kit.Name + ".zip") is not { } path) return;
            IsEnabled = false;
            try { await Task.Run(() => KitStore.Export(kit, path)); }
            catch (Exception ex) { Dialog.Show("The kit could not be exported", ex.Message); }
            finally { IsEnabled = true; }
        }

        private void Browse(object sender, RoutedEventArgs e)
        {
            Ui.Launch(Subreddit);
            if (watcher.Start()) Watching.Visibility = Visibility.Visible;
        }

        private void StopWatching(object sender, RoutedEventArgs e) => watcher.Stop();

        private async Task OfferAsync(string path)
        {
            if (Dialog.Confirm("Import this music kit?", System.IO.Path.GetFileName(path), "Import")) await ImportAsync(path);
        }

        private async void Import(object sender, RoutedEventArgs e)
        {
            if (Ui.OpenFile("Import music kit", "Music kit|*.zip") is { } path) await ImportAsync(path);
        }

        private async void OnDrop(object sender, DragEventArgs e)
        {
            if (Ui.DroppedFile(e, new[] { ".zip" }) is { } path) await ImportAsync(path);
        }

        private async Task ImportAsync(string path)
        {
            IsEnabled = false;
            try
            {
                MusicKit kit = await Task.Run(() => Hub.Kits.ReadPackage(path));
                Hub.Kits.Kits.Add(kit);
                if (Hub.SelectedKit == null) Hub.SelectKit(kit);
                Hub.NotifyChanged();
            }
            catch (Exception ex) { Dialog.Show("The kit could not be imported", ex.Message); }
            finally { IsEnabled = true; }
        }
    }
}
