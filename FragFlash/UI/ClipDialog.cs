using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using NAudio.Wave;
using Cursors = System.Windows.Input.Cursors;
using HorizontalAlignment = System.Windows.HorizontalAlignment;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;
using MouseEventArgs = System.Windows.Input.MouseEventArgs;
using Orientation = System.Windows.Controls.Orientation;
using Pen = System.Windows.Media.Pen;

namespace FragFlash
{
    /// <summary>Makes a short sound from a YouTube link or a file: get it, choose the part, listen, save.</summary>
    public sealed class ClipDialog : Window
    {
        public const double MaximumSeconds = KillSoundPlayer.MaximumSeconds;
        private static readonly TimeText Time = new();

        private readonly CancellationTokenSource work = new();
        private readonly string folder = Path.Combine(Hub.DataFolder, "tools", "download-" + Guid.NewGuid().ToString("N"));
        private readonly TextBox link = new() { Height = 36, Tag = "Paste a YouTube link" };
        private readonly TextBox startBox = new() { Width = 84, Height = 34 }, endBox = new() { Width = 84, Height = 34 };
        private readonly TextBlock status = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 12, 0, 0) };
        private readonly TextBlock title = new() { TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 14, 0, 10) };
        private readonly TextBlock length = new() { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(14, 0, 0, 0) };
        private readonly StackPanel getPanel = new(), cutPanel = new() { Visibility = Visibility.Collapsed };
        // The whole sound, and below it the chosen part from close up.
        private readonly ClipPicker overview = new() { Height = 44, MoveOnly = true };
        private readonly ClipPicker picker = new() { Height = 96, Margin = new Thickness(0, 8, 0, 0) };
        private readonly Button get, file, listen, save;
        private string source, name, result;

        private ClipDialog()
        {
            Title = "Sound from YouTube";
            Dialog.ApplyLook(this, 640);
            System.Windows.Automation.AutomationProperties.SetName(link, "Video link");
            System.Windows.Automation.AutomationProperties.SetName(startBox, "Clip start");
            System.Windows.Automation.AutomationProperties.SetName(endBox, "Clip end");

            var panel = new StackPanel();
            panel.Children.Add(new TextBlock { Text = Title, Style = (Style)Ui.Find("Heading"), FontSize = 17 });
            panel.Children.Add(Hint($"Choose the part you want, up to {MaximumSeconds:0} seconds. Only use sounds that you are allowed to download."));

            get = MakeButton("Get sound", "Primary", () => _ = DownloadAsync());
            file = MakeButton("Use a file instead", "Plain", ChooseFile);
            link.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; _ = DownloadAsync(); } };
            var row = new DockPanel { Margin = new Thickness(0, 14, 0, 0) };
            foreach (Button button in new[] { file, get })
            {
                button.Margin = new Thickness(8, 0, 0, 0);
                DockPanel.SetDock(button, Dock.Right);
                row.Children.Add(button);
            }
            row.Children.Add(link);
            getPanel.Children.Add(row);
            panel.Children.Add(getPanel);
            panel.Children.Add(status);

            listen = MakeButton("Listen", "Plain", Listen);
            listen.Tag = "\uE768";
            var times = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 12, 0, 0) };
            times.Children.Add(new TextBlock { Text = "From", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) });
            times.Children.Add(startBox);
            times.Children.Add(new TextBlock { Text = "to", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 10, 0) });
            times.Children.Add(endBox);
            listen.Margin = new Thickness(14, 0, 0, 0);
            times.Children.Add(listen);
            times.Children.Add(length);
            cutPanel.Children.Add(title);
            cutPanel.Children.Add(overview);
            cutPanel.Children.Add(picker);
            cutPanel.Children.Add(Hint("Click the small strip to jump through the sound. In the big one, drag the yellow edges to cut exactly. You can also type the times, such as 1:23.5."));
            cutPanel.Children.Add(times);
            panel.Children.Add(cutPanel);

            save = MakeButton("Use this sound", "Primary", () => _ = SaveAsync());
            save.IsEnabled = false;
            Button cancel = MakeButton("Cancel", "Plain", Close);
            cancel.IsCancel = true;
            save.Margin = new Thickness(8, 0, 0, 0);
            panel.Children.Add(new StackPanel
            {
                Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 20, 0, 0), Children = { cancel, save }
            });
            Dialog.SetBody(this, panel);

            picker.SelectionChanged += () =>
            {
                overview.Select(picker.From, picker.To, false);
                ShowTimes();
            };
            picker.DragEnded += picker.ZoomToSelection;
            overview.SelectionChanged += () =>
            {
                picker.Select(overview.From, overview.To, false);
                picker.ZoomToSelection();
                ShowTimes();
            };
            foreach (TextBox box in new[] { startBox, endBox })
            {
                box.LostKeyboardFocus += (_, _) => ReadTimes();
                box.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; ReadTimes(); } };
            }
            Loaded += (_, _) => link.Focus();
            Closed += (_, _) => CleanUp();
        }

        /// <summary>Returns the path of the finished sound, or null when cancelled.</summary>
        public static string Open()
        {
            var dialog = new ClipDialog();
            dialog.ShowDialog();
            return dialog.result;
        }

        private static TextBlock Hint(string text) => new() { Text = text, Style = (Style)Ui.Find("Hint"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) };

        private static Button MakeButton(string text, string style, Action click)
        {
            var button = new Button { Content = text, Style = (Style)Ui.Find(style) };
            button.Click += (_, _) => click();
            return button;
        }

        private async Task DownloadAsync()
        {
            string address = link.Text.Trim();
            if (address == "" || !get.IsEnabled || !LinkImporter.AskToInstall()) return;
            await PrepareAsync(async () =>
            {
                var progress = new Progress<string>(text => status.Text = text);
                if (!Hub.Importer.IsReady) await Hub.Importer.InstallAsync(progress, work.Token);
                LinkImporter.Song song = await Hub.Importer.GetAsync(address, folder, progress, work.Token);
                (source, name) = (song.File, song.Title);
            });
        }

        private void ChooseFile()
        {
            if (Ui.OpenFile("Choose a sound", Ui.AudioFilter) is not { } path) return;
            _ = PrepareAsync(() =>
            {
                (source, name) = (path, Path.GetFileNameWithoutExtension(path));
                return Task.CompletedTask;
            });
        }

        private async Task PrepareAsync(Func<Task> obtain)
        {
            get.IsEnabled = file.IsEnabled = link.IsEnabled = false;
            status.Foreground = Ui.Brush("Muted");
            try
            {
                await obtain();
                status.Text = "Reading the sound...";
                float[] levels = await Task.Run(() => KitMaker.Measure(source, false), work.Token);
                title.Text = name;
                getPanel.Visibility = status.Visibility = Visibility.Collapsed;
                cutPanel.Visibility = Visibility.Visible;
                overview.Load(levels);
                picker.Load(levels);
                picker.ZoomToSelection();
                save.IsEnabled = true;
            }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                Logger.LogError("Sound could not be prepared", ex);
                status.Foreground = Ui.Brush("Bad");
                status.Text = ex.Message;
                get.IsEnabled = file.IsEnabled = link.IsEnabled = true;
            }
        }

        private void ShowTimes()
        {
            startBox.Text = Format(picker.From);
            endBox.Text = Format(picker.To);
            length.Text = $"{picker.To - picker.From:0.0} seconds";
        }

        private static string Format(double seconds) => (string)Time.Convert(seconds, typeof(string), null, null);

        private void ReadTimes()
        {
            object start = Time.ConvertBack(startBox.Text, typeof(double), null, null), end = Time.ConvertBack(endBox.Text, typeof(double), null, null);
            if (start is double from && end is double to)
            {
                picker.Select(from, to);
                picker.ZoomToSelection();
            }
            // Shows what was really chosen, also after a typing mistake.
            ShowTimes();
        }

        private void Listen()
        {
            ReadTimes();
            Hub.Player.StopNow();
            try { Hub.Player.PlayPreview(source, new Track { File = name, Start = picker.From, Length = picker.To - picker.From }); }
            catch (Exception ex) { Dialog.Show("The sound could not be played", ex.Message); }
        }

        private async Task SaveAsync()
        {
            ReadTimes();
            Hub.Player.StopNow();
            save.IsEnabled = listen.IsEnabled = false;
            (double from, double to) = (picker.From, picker.To);
            try
            {
                string target = await Task.Run(() => ClipMaker.Cut(source, Hub.SoundsFolder, name, from, to));
                if (work.IsCancellationRequested) return;
                result = target;
                Close();
            }
            catch (Exception ex)
            {
                Logger.LogError("Sound could not be saved", ex);
                Dialog.Show("The sound could not be saved", ex.Message);
                save.IsEnabled = listen.IsEnabled = true;
            }
        }

        private void CleanUp()
        {
            work.Cancel();
            Hub.Player.StopNow();
            _ = Task.Run(async () =>
            {
                // A cancelled download may need a moment to let go of its files.
                for (int attempt = 0; attempt < 10 && Directory.Exists(folder); attempt++)
                {
                    try { Directory.Delete(folder, true); }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { await Task.Delay(500); }
                }
            });
        }
    }

    /// <summary>Shows how loud a sound is over time, with a part that can be dragged.</summary>
    public sealed class ClipPicker : FrameworkElement
    {
        private const double Shortest = 0.2, Grip = 8;
        private float[] levels = Array.Empty<float>();
        private double total = 1, viewStart, viewLength = 1, grabbed;
        private string dragging = "";

        public ClipPicker() => Cursor = Cursors.Hand;

        public event Action SelectionChanged;
        public event Action DragEnded;
        /// <summary>The part can be moved, but not made longer or shorter.</summary>
        public bool MoveOnly { get; init; }
        public double From { get; private set; }
        public double To { get; private set; }

        public void Load(float[] loudness)
        {
            levels = loudness;
            total = Math.Max(Shortest, levels.Length / (double)KitMaker.Rate);
            (viewStart, viewLength) = (0, total);
            Select(0, 3);
        }

        public void ZoomToSelection()
        {
            viewLength = Math.Min(total, Math.Max(10, (To - From) * 2.5));
            viewStart = Math.Clamp((From + To - viewLength) / 2, 0, total - viewLength);
            InvalidateVisual();
        }

        /// <summary>Selects a part and keeps it inside the sound and short enough.</summary>
        public void Select(double from, double to, bool announce = true)
        {
            From = Math.Clamp(from, 0, total - Shortest);
            To = Math.Clamp(to, From + Shortest, Math.Min(total, From + ClipDialog.MaximumSeconds));
            InvalidateVisual();
            if (announce) SelectionChanged?.Invoke();
        }

        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            Focusable = true;
            Focus();
            Press(e.GetPosition(this).X);
            CaptureMouse();
            e.Handled = true;
        }

        private void Press(double x)
        {
            double left = ToX(From), right = ToX(To);
            if (!MoveOnly && Math.Abs(x - right) <= Grip && x >= (left + right) / 2) dragging = "end";
            else if (!MoveOnly && Math.Abs(x - left) <= Grip) dragging = "start";
            else
            {
                dragging = "all";
                double length = To - From;
                if (x < left || x > right) Move(ToTime(x), length);
                grabbed = ToTime(x) - From;
            }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (IsMouseCaptured) Drag(e.GetPosition(this).X);
        }

        private void Drag(double x)
        {
            double time = ToTime(x);
            if (dragging == "start") Select(Math.Clamp(time, Math.Max(0, To - ClipDialog.MaximumSeconds), To - Shortest), To);
            else if (dragging == "end") Select(From, time);
            else Move(time - grabbed, To - From);
        }

        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
        {
            if (!IsMouseCaptured) return;
            ReleaseMouseCapture();
            DragEnded?.Invoke();
        }

        private void Move(double from, double length)
        {
            from = Math.Clamp(from, 0, Math.Max(0, total - length));
            Select(from, from + length);
        }

        private double ToX(double time) => (time - viewStart) / viewLength * ActualWidth;
        private double ToTime(double x) => viewStart + x / Math.Max(1, ActualWidth) * viewLength;
        private int ToLevel(double x) => (int)(ToTime(x) * KitMaker.Rate);

        protected override void OnRender(DrawingContext drawing)
        {
            drawing.DrawRoundedRectangle(Ui.Brush("Field"), new Pen(Ui.Brush("Line"), 1), new Rect(RenderSize), 7, 7);
            if (levels.Length == 0) return;
            double left = ToX(From), right = Math.Max(left + 2, ToX(To)), middle = ActualHeight / 2;
            drawing.DrawRectangle(Ui.Brush("AccentSoft"), null, new Rect(left, 1, right - left, ActualHeight - 2));
            float loudest = 0.0001f;
            foreach (float level in levels) loudest = Math.Max(loudest, level);
            for (double x = 3; x < ActualWidth - 3; x += 4)
            {
                int first = Math.Clamp(ToLevel(x), 0, levels.Length - 1);
                int last = Math.Clamp(ToLevel(x + 4), first + 1, levels.Length);
                float level = 0;
                for (int i = first; i < last; i++) level = Math.Max(level, levels[i]);
                double height = Math.Max(1, level / loudest * (middle - 7));
                drawing.DrawRectangle(Ui.Brush(x >= left && x <= right ? "Accent" : "FieldLine"), null, new Rect(x, middle - height, 2.5, height * 2));
            }
            if (MoveOnly) return;
            foreach (double edge in new[] { left, right })
                drawing.DrawRoundedRectangle(Ui.Brush("Accent"), null, new Rect(Math.Clamp(edge - 2, 0, ActualWidth - 4), 1, 4, ActualHeight - 2), 2, 2);
        }
    }

    /// <summary>Saves a part of a sound as its own file.</summary>
    public static class ClipMaker
    {
        public static string Cut(string source, string folder, string name, double from, double to)
        {
            Directory.CreateDirectory(folder);
            string clean = KitStore.CleanName(name), target = Path.Combine(folder, clean + ".wav");
            for (int number = 2; File.Exists(target); number++) target = Path.Combine(folder, $"{clean} ({number}).wav");
            string temporary = target + ".tmp";
            try
            {
                using (WaveStream reader = MusicPlayer.OpenAudio(source))
                {
                    ISampleProvider samples = reader as ISampleProvider ?? reader.ToSampleProvider();
                    WaveFormat format = samples.WaveFormat;
                    // Decodes from the start instead of jumping, because jumps in an MP3 are not exact.
                    long skip = (long)(from * format.SampleRate) * format.Channels, frames = (long)((to - from) * format.SampleRate);
                    var buffer = new float[format.SampleRate * format.Channels];
                    int read;
                    while (skip > 0 && (read = samples.Read(buffer, 0, (int)Math.Min(buffer.Length, skip))) > 0) skip -= read;

                    long fade = Math.Min(frames / 4, format.SampleRate / 100), left = frames * format.Channels, done = 0;
                    using (var writer = new WaveFileWriter(temporary, new WaveFormat(format.SampleRate, 16, format.Channels)))
                    {
                        while (left > 0 && (read = samples.Read(buffer, 0, (int)Math.Min(buffer.Length, left))) > 0)
                        {
                            // A hundredth of a second of fading avoids clicks at the cuts.
                            for (int i = 0; i < read; i++, done++)
                            {
                                long frame = done / format.Channels;
                                buffer[i] = Math.Clamp(buffer[i] * Math.Min(1f, Math.Min(frame, frames - 1 - frame) / (float)Math.Max(1, fade)), -1, 1);
                            }
                            writer.WriteSamples(buffer, 0, read);
                            left -= read;
                        }
                    }
                    if (done == 0) throw new InvalidDataException("There is no sound in this part.");
                }
                File.Move(temporary, target);
                return target;
            }
            finally { File.Delete(temporary); }
        }
    }
}
