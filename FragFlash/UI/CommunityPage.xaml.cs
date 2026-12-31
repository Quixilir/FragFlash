using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace FragFlash
{
    public partial class CommunityPage : UserControl, IPage
    {
        private List<Item> items = new();
        private bool loading;
        private DateTime loadedAt;

        public CommunityPage() => InitializeComponent();

        public sealed class Item : INotifyPropertyChanged
        {
            private ImageSource image;
            private bool added;
            private double? progress;
            public event PropertyChangedEventHandler PropertyChanged;

            public CommunityKit Kit { get; init; }
            public string By => "by " + Kit.Author;
            public string Details => $"{Kit.License} · {Kit.Tracks} {(Kit.Tracks == 1 ? "track" : "tracks")} · {Math.Max(0.1, Kit.Size / 1048576.0):0.0} MB";
            public string Rights => string.IsNullOrWhiteSpace(Kit.Credits) ? Kit.License : Kit.License + "\n" + Kit.Credits;
            public ImageSource Image { get => image; set { image = value; Notify(nameof(Image)); } }
            public bool CanAdd => !added && progress == null;
            public string ButtonText => added ? "Added" : progress is { } part ? $"Downloading {part:P0}" : "Add to my kits";

            public void Show(bool isAdded, double? newProgress)
            {
                (added, progress) = (isAdded, newProgress);
                Notify(nameof(CanAdd));
                Notify(nameof(ButtonText));
            }

            public bool IsBusy => progress != null;
            private void Notify(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        }

        public void Enter()
        {
            Hub.Changed += ShowAdded;
            ShowAdded();
            if (items.Count == 0 || DateTime.UtcNow - loadedAt > TimeSpan.FromMinutes(10)) _ = LoadAsync();
        }

        public void Leave() => Hub.Changed -= ShowAdded;

        private static bool IsAdded(CommunityKit kit) => Hub.Kits.Kits.Any(own => own.CommunityId == kit.Id);

        private void ShowAdded()
        {
            foreach (Item item in items.Where(item => !item.IsBusy)) item.Show(IsAdded(item.Kit), null);
        }

        private void Refresh(object sender, RoutedEventArgs e) => _ = LoadAsync();

        private async Task LoadAsync()
        {
            if (loading || items.Any(item => item.IsBusy)) return;
            loading = true;
            if (items.Count == 0) ShowMessage("Loading kits...", "");
            try
            {
                List<CommunityKit> kits = await Community.LoadAsync();
                items = kits.Select(kit => new Item { Kit = kit }).ToList();
                loadedAt = DateTime.UtcNow;
                ShowAdded();
                List.ItemsSource = items;
                if (items.Count == 0) ShowMessage("No kits yet", "Be the first: press Share a kit.");
                else Message.Visibility = Visibility.Collapsed;
                foreach (Item item in items) _ = LoadCoverAsync(item);
            }
            catch (Exception ex)
            {
                Logger.LogError("Community kits could not be loaded", ex);
                items = new();
                List.ItemsSource = null;
                ShowMessage("The kits could not be loaded", "Check your internet connection, then press Refresh.");
            }
            finally { loading = false; }
        }

        private void ShowMessage(string title, string text)
        {
            MessageTitle.Text = title;
            MessageText.Text = text;
            Message.Visibility = Visibility.Visible;
        }

        private static async Task LoadCoverAsync(Item item)
        {
            try
            {
                if (await Community.GetCoverAsync(item.Kit) is { } data) item.Image = Ui.LoadImage(data, 300);
            }
            catch (Exception ex) { Logger.LogError("Community picture could not be loaded", ex); }
        }

        private async void Add(object sender, RoutedEventArgs e)
        {
            var item = (Item)((FrameworkElement)sender).DataContext;
            if (!item.CanAdd) return;
            item.Show(false, 0);
            try
            {
                var progress = new Progress<double>(part => { if (item.IsBusy) item.Show(false, part); });
                MusicKit kit = await Community.InstallAsync(item.Kit, Hub.Kits, Hub.DataFolder, progress, CancellationToken.None);
                Hub.Kits.Kits.Add(kit);
                item.Show(true, null);
                if (Hub.SelectedKit == null) Hub.SelectKit(kit);
                Hub.NotifyChanged();
            }
            catch (Exception ex)
            {
                Logger.LogError("Community kit could not be added", ex);
                item.Show(false, null);
                Dialog.Show("The kit could not be added", ex is System.Net.Http.HttpRequestException or OperationCanceledException or IOException
                    ? "Check your internet connection and try again." : ex.Message);
            }
        }

        private void Report(object sender, RoutedEventArgs e) =>
            Ui.Launch(Community.ReportPage(((Item)((FrameworkElement)sender).DataContext).Kit));

        private void Share(object sender, RoutedEventArgs e)
        {
            if (Dialog.Confirm("Share a music kit",
                "First save your kit as a ZIP with the share button on the Music kits page. Then fill in the form on GitHub, which needs a free account.\n\n" +
                "Only share music you made yourself, or music whose license lets you share it. Songs from games, films, artists or YouTube are not accepted. " +
                "Your form and the ZIP are public.", "Open the form")) Ui.Launch(Community.SubmitPage);
        }
    }
}
