using System;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Color = System.Windows.Media.Color;
using HorizontalAlignment = System.Windows.HorizontalAlignment;
using MouseEventArgs = System.Windows.Input.MouseEventArgs;
using Pen = System.Windows.Media.Pen;
using Point = System.Windows.Point;

namespace FragFlash
{
    /// <summary>A labelled slider that shows its value.</summary>
    public sealed class SliderRow : Grid
    {
        public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(nameof(Value), typeof(int), typeof(SliderRow),
            new FrameworkPropertyMetadata(0, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, (d, _) => ((SliderRow)d).ShowValue()));

        private readonly TextBlock label = new() { VerticalAlignment = VerticalAlignment.Center };
        private readonly TextBlock shown = new() { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right };
        private readonly Slider slider = new() { IsSnapToTickEnabled = true };

        public SliderRow()
        {
            Margin = new Thickness(0, 5, 0, 5);
            ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(170) });
            ColumnDefinitions.Add(new ColumnDefinition());
            ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(68) });
            SetColumn(slider, 1);
            SetColumn(shown, 2);
            Children.Add(label);
            Children.Add(slider);
            Children.Add(shown);
            // Coming from code or from the user, the value always ends up in both places.
            slider.ValueChanged += (_, _) => { if (!showing) SetCurrentValue(ValueProperty, (int)Math.Round(slider.Value)); };
        }

        private bool showing;

        public event Action ValueChanged;

        public string Label
        {
            get => label.Text;
            set
            {
                label.Text = value;
                System.Windows.Automation.AutomationProperties.SetName(slider, value);
            }
        }
        public string Unit { get; set; } = "";
        public double LabelWidth { set => ColumnDefinitions[0].Width = new GridLength(value); }
        public double Minimum { get => slider.Minimum; set => slider.Minimum = value; }
        public double Maximum { get => slider.Maximum; set => slider.Maximum = value; }
        public double Step
        {
            get => slider.TickFrequency;
            set => slider.TickFrequency = slider.SmallChange = slider.LargeChange = value;
        }
        public int Value { get => (int)GetValue(ValueProperty); set => SetValue(ValueProperty, value); }

        private void ShowValue()
        {
            showing = true;
            slider.Value = Value;
            showing = false;
            shown.Text = Unit == "ms" && Value >= 1000 ? (Value / 1000.0).ToString("0.##") + " s" : Value + (Unit == "%" ? "%" : " " + Unit);
            ValueChanged?.Invoke();
        }

        protected override void OnInitialized(EventArgs e)
        {
            base.OnInitialized(e);
            ShowValue();
        }
    }

    /// <summary>A sound file that can be chosen, heard and removed.</summary>
    public sealed class SoundRow : Grid
    {
        public static readonly DependencyProperty PathProperty = DependencyProperty.Register(nameof(Path), typeof(string), typeof(SoundRow),
            new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, (d, _) => ((SoundRow)d).ShowPath()));

        private readonly TextBlock label = new() { VerticalAlignment = VerticalAlignment.Center };
        private readonly TextBlock file = new() { VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        private readonly Button play, clear;

        public SoundRow()
        {
            Margin = new Thickness(0, 4, 0, 4);
            ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(130) });
            ColumnDefinitions.Add(new ColumnDefinition());
            for (int i = 0; i < 4; i++) ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            Children.Add(label);
            var box = new Border
            {
                Background = Ui.Brush("Field"), BorderBrush = Ui.Brush("Line"), BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(7), Padding = new Thickness(11, 0, 11, 0), Height = 32, Child = file
            };
            SetColumn(box, 1);
            Children.Add(box);
            play = Add(2, "\uE768", "Play", () => _ = Hub.Effects.PlaySoundAsync(Path, Hub.Settings.Profile.SoundVolume));
            Add(3, "\uE8E5", "Choose a sound", Choose);
            Add(4, "\uE8C6", "Cut a sound from YouTube", () => { if (ClipDialog.Open() is { } clip) SetCurrentValue(PathProperty, clip); });
            clear = Add(5, "\uE711", "Remove the sound", () => SetCurrentValue(PathProperty, ""));
            ShowPath();
        }

        public event Action PathChanged;

        public string Label { get => label.Text; set => label.Text = value; }
        public double LabelWidth { set => ColumnDefinitions[0].Width = new GridLength(value); }
        public string Path { get => (string)GetValue(PathProperty); set => SetValue(PathProperty, value); }

        private Button Add(int column, string icon, string tip, Action click)
        {
            var button = new Button { Tag = icon, ToolTip = tip, Style = (Style)Ui.Find("IconButton"), Margin = new Thickness(6, 0, 0, 0) };
            System.Windows.Automation.AutomationProperties.SetName(button, tip);
            button.Click += (_, _) => click();
            SetColumn(button, column);
            Children.Add(button);
            return button;
        }

        private void Choose()
        {
            if (Ui.OpenFile("Choose a sound", Ui.AudioFilter) is { } chosen) SetCurrentValue(PathProperty, chosen);
        }

        private void ShowPath()
        {
            bool empty = string.IsNullOrEmpty(Path);
            bool missing = !empty && !File.Exists(Path);
            file.Text = empty ? "No sound" : missing ? "File is missing: " + System.IO.Path.GetFileName(Path) : System.IO.Path.GetFileName(Path);
            file.Foreground = Ui.Brush(missing ? "Bad" : empty ? "Muted" : "Text");
            play.IsEnabled = !empty && !missing;
            clear.IsEnabled = !empty;
            PathChanged?.Invoke();
        }
    }

    /// <summary>Shows a colour, and opens the Windows colour dialog.</summary>
    public sealed class ColorBox : Button
    {
        public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(nameof(Value), typeof(int), typeof(ColorBox),
            new FrameworkPropertyMetadata(0, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, (d, _) => ((ColorBox)d).ShowColor()));

        private readonly Border sample = new() { Width = 22, Height = 22, CornerRadius = new CornerRadius(5), BorderThickness = new Thickness(1) };
        private readonly TextBlock label = new() { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(9, 0, 0, 0) };

        public ColorBox()
        {
            SetResourceReference(StyleProperty, typeof(Button));
            Padding = new Thickness(8, 5, 12, 5);
            sample.BorderBrush = Ui.Brush("FieldLine");
            Content = new StackPanel { Orientation = System.Windows.Controls.Orientation.Horizontal, Children = { sample, label } };
            ShowColor();
        }

        public event Action ValueChanged;

        public string Label { get => label.Text; set => label.Text = value; }
        public int Value { get => (int)GetValue(ValueProperty); set => SetValue(ValueProperty, value); }

        protected override void OnClick()
        {
            base.OnClick();
            using var dialog = new System.Windows.Forms.ColorDialog { Color = System.Drawing.Color.FromArgb(Value), FullOpen = true };
            if (dialog.ShowDialog() == System.Windows.Forms.DialogResult.OK) SetCurrentValue(ValueProperty, dialog.Color.ToArgb());
        }

        private void ShowColor()
        {
            System.Drawing.Color color = System.Drawing.Color.FromArgb(Value);
            sample.Background = new SolidColorBrush(Color.FromRgb(color.R, color.G, color.B));
            ValueChanged?.Invoke();
        }
    }

    /// <summary>A small model of the game screen on which the picture can be dragged.</summary>
    public sealed class PositionPicker : FrameworkElement
    {
        private static readonly FrameworkPropertyMetadataOptions Options =
            FrameworkPropertyMetadataOptions.BindsTwoWayByDefault | FrameworkPropertyMetadataOptions.AffectsRender;

        public static readonly DependencyProperty AcrossProperty = Register(nameof(Across), 50);
        public static readonly DependencyProperty DownProperty = Register(nameof(Down), 75);
        public static readonly DependencyProperty PictureSizeProperty = Register(nameof(PictureSize), 25);

        public PositionPicker()
        {
            Cursor = System.Windows.Input.Cursors.SizeAll;
            Focusable = true;
        }

        public event Action PositionChanged;

        public int Across { get => (int)GetValue(AcrossProperty); set => SetValue(AcrossProperty, value); }
        public int Down { get => (int)GetValue(DownProperty); set => SetValue(DownProperty, value); }
        public int PictureSize { get => (int)GetValue(PictureSizeProperty); set => SetValue(PictureSizeProperty, value); }

        private static DependencyProperty Register(string name, int value) => DependencyProperty.Register(name, typeof(int), typeof(PositionPicker),
            new FrameworkPropertyMetadata(value, Options, (d, _) => ((PositionPicker)d).PositionChanged?.Invoke()));

        public void MoveTo(int across, int down)
        {
            SetCurrentValue(AcrossProperty, Math.Clamp(across, 0, 100));
            SetCurrentValue(DownProperty, Math.Clamp(down, 0, 100));
        }

        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            Focus();
            CaptureMouse();
            Drag(e);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (IsMouseCaptured) Drag(e);
        }

        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e) => ReleaseMouseCapture();

        protected override void OnKeyDown(System.Windows.Input.KeyEventArgs e)
        {
            (int x, int y) = e.Key switch { Key.Left => (-1, 0), Key.Right => (1, 0), Key.Up => (0, -1), Key.Down => (0, 1), _ => (0, 0) };
            if (x == 0 && y == 0) return;
            MoveTo(Across + x, Down + y);
            e.Handled = true;
        }

        private void Drag(MouseEventArgs e)
        {
            Point point = e.GetPosition(this);
            int across = (int)Math.Round(point.X * 100 / ActualWidth);
            // Snap to the middle, where most people want it.
            if (Math.Abs(across - 50) <= 2) across = 50;
            MoveTo(across, (int)Math.Round(point.Y * 100 / ActualHeight));
        }

        protected override void OnRender(DrawingContext drawing)
        {
            var screen = new Rect(RenderSize);
            drawing.DrawRoundedRectangle(Ui.Brush("Field"), new Pen(Ui.Brush(IsKeyboardFocused ? "Accent" : "FieldLine"), 1), screen, 8, 8);
            var cross = new Pen(Ui.Brush("Good"), 1.5);
            var middle = new Point(screen.Width / 2, screen.Height / 2);
            drawing.DrawLine(cross, middle - new Vector(6, 0), middle + new Vector(6, 0));
            drawing.DrawLine(cross, middle - new Vector(0, 6), middle + new Vector(0, 6));

            double side = Math.Max(8, screen.Height * PictureSize / 100);
            double left = Math.Clamp(screen.Width * Across / 100 - side / 2, 0, Math.Max(0, screen.Width - side));
            double top = Math.Clamp(screen.Height * Down / 100 - side / 2, 0, Math.Max(0, screen.Height - side));
            drawing.DrawRoundedRectangle(Ui.Brush("AccentSoft"), new Pen(Ui.Brush("Accent"), 1.5), new Rect(left, top, side, side), 4, 4);
        }

        protected override void OnGotKeyboardFocus(KeyboardFocusChangedEventArgs e) => InvalidateVisual();
        protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e) => InvalidateVisual();
    }

    /// <summary>Shows seconds as 1:23.5 and reads the same, or plain seconds. For a length, zero is "end".</summary>
    public sealed class TimeText : IValueConverter
    {
        public object Convert(object value, Type type, object parameter, CultureInfo culture)
        {
            double seconds = (double)value;
            if (seconds == 0 && "length".Equals(parameter)) return "end";
            double rest = Math.Round(seconds % 60, 1);
            int minutes = (int)(seconds / 60);
            if (rest >= 60) (minutes, rest) = (minutes + 1, 0);
            return minutes + ":" + rest.ToString("00.#", CultureInfo.InvariantCulture);
        }

        public object ConvertBack(object value, Type type, object parameter, CultureInfo culture)
        {
            string text = ((string)value).Trim().Replace(',', '.');
            if (text == "" || text.Equals("end", StringComparison.OrdinalIgnoreCase)) return 0.0;
            double total = 0;
            foreach (string part in text.Split(':'))
            {
                if (!double.TryParse(part, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double number)) return DependencyProperty.UnsetValue;
                total = total * 60 + number;
            }
            return total;
        }
    }

    public static class Ui
    {
        public const string AudioFilter = "Music and sounds|*.mp3;*.wav;*.m4a;*.aac;*.wma;*.flac|All files|*.*";
        public const string ImageFilter = "Pictures|*.png;*.jpg;*.jpeg;*.bmp";

        public static object Find(string key) => System.Windows.Application.Current.FindResource(key);

        public static System.Windows.Media.Brush Brush(string key) => (System.Windows.Media.Brush)Find(key);

        public static string OpenFile(string title, string filter)
        {
            var dialog = new Microsoft.Win32.OpenFileDialog { Title = title, Filter = filter };
            return dialog.ShowDialog(System.Windows.Application.Current.MainWindow) == true ? dialog.FileName : null;
        }

        public static string SaveFile(string title, string filter, string name)
        {
            var dialog = new Microsoft.Win32.SaveFileDialog { Title = title, Filter = filter, FileName = name };
            return dialog.ShowDialog(System.Windows.Application.Current.MainWindow) == true ? dialog.FileName : null;
        }

        public static string OpenFolder(string title, string start)
        {
            var dialog = new Microsoft.Win32.OpenFolderDialog { Title = title };
            if (Directory.Exists(start)) dialog.InitialDirectory = start;
            return dialog.ShowDialog(System.Windows.Application.Current.MainWindow) == true ? dialog.FolderName : null;
        }

        public static void Launch(string target)
        {
            try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(target) { UseShellExecute = true })?.Dispose(); }
            catch (Exception ex) { Dialog.Show("That could not be opened", ex.Message); }
        }

        /// <summary>Loads a small copy, so that the file is not kept open and big pictures cost little memory.</summary>
        public static ImageSource LoadImage(string path, int width)
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return null;
            return Decode(image =>
            {
                // The file may have changed since last time.
                image.CreateOptions = BitmapCreateOptions.IgnoreImageCache;
                image.UriSource = new Uri(path);
            }, width);
        }

        public static ImageSource LoadImage(byte[] data, int width) => Decode(image => image.StreamSource = new MemoryStream(data), width);

        private static ImageSource Decode(Action<BitmapImage> setSource, int width)
        {
            try
            {
                var image = new BitmapImage();
                image.BeginInit();
                image.CacheOption = BitmapCacheOption.OnLoad;
                image.DecodePixelWidth = width;
                setSource(image);
                image.EndInit();
                image.Freeze();
                return image;
            }
            catch (Exception ex)
            {
                Logger.LogError("Picture could not be loaded", ex);
                return null;
            }
        }

        /// <summary>The first dropped file with one of these extensions, or null.</summary>
        public static string DroppedFile(System.Windows.DragEventArgs e, string[] extensions)
        {
            return e.Data.GetData(System.Windows.DataFormats.FileDrop) is string[] files
                ? Array.Find(files, file => Array.IndexOf(extensions, System.IO.Path.GetExtension(file).ToLowerInvariant()) >= 0)
                : null;
        }

        /// <summary>The primary screen, for tests while the game is closed.</summary>
        public static System.Drawing.Rectangle TestArea => System.Windows.Forms.Screen.PrimaryScreen.Bounds;
    }
}
