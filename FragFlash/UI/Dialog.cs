using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace FragFlash
{
    /// <summary>Messages, questions and name prompts in the style of the program.</summary>
    public sealed class Dialog : Window
    {
        private readonly TextBox input;
        private int answer = -1;

        private Dialog(string title, string text, string value, string[] buttons, bool danger)
        {
            Title = title;
            ApplyLook(this, 440);

            var panel = new StackPanel();
            panel.Children.Add(new TextBlock { Text = title, Style = (Style)Ui.Find("Heading"), FontSize = 17, TextWrapping = TextWrapping.Wrap });
            if (text != null)
                panel.Children.Add(new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 0), Foreground = Ui.Brush("Muted") });
            if (value != null)
            {
                input = new TextBox { Text = value, Height = 36, MaxLength = 60, Margin = new Thickness(0, 14, 0, 0) };
                panel.Children.Add(input);
            }
            var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 20, 0, 0) };
            for (int i = buttons.Length - 1; i >= 0; i--)
            {
                int index = i;
                var button = new Button
                {
                    Content = buttons[i], Margin = new Thickness(8, 0, 0, 0), IsDefault = i == 0 && !danger, IsCancel = i == buttons.Length - 1,
                    Style = (Style)(i > 0 ? Ui.Find("Plain") : Ui.Find(danger ? "Danger" : "Primary"))
                };
                button.Click += (_, _) =>
                {
                    answer = index;
                    Close();
                };
                row.Children.Add(button);
            }
            panel.Children.Add(row);

            SetBody(this, panel);
            Loaded += (_, _) =>
            {
                input?.Focus();
                input?.SelectAll();
            };
        }

        public static void ApplyLook(Window window, double width)
        {
            window.WindowStyle = WindowStyle.None;
            window.AllowsTransparency = true;
            window.Background = System.Windows.Media.Brushes.Transparent;
            window.Foreground = Ui.Brush("Text");
            window.FontFamily = new System.Windows.Media.FontFamily("Segoe UI Variable Text, Segoe UI");
            window.FontSize = 13.5;
            window.ShowInTaskbar = false;
            window.ResizeMode = ResizeMode.NoResize;
            window.SizeToContent = SizeToContent.Height;
            window.Width = width;
            Window owner = System.Windows.Application.Current.Windows.OfType<Window>().FirstOrDefault(other => other.IsActive && other != window)
                ?? System.Windows.Application.Current.MainWindow;
            if (owner?.IsVisible == true && owner != window) window.Owner = owner;
            window.WindowStartupLocation = window.Owner == null ? WindowStartupLocation.CenterScreen : WindowStartupLocation.CenterOwner;
        }

        public static void SetBody(Window window, UIElement body)
        {
            window.Content = new Border
            {
                Child = body, Background = Ui.Brush("Card"), BorderBrush = Ui.Brush("FieldLine"), BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(14), Padding = new Thickness(24)
            };
            window.MouseLeftButtonDown += (_, e) => { if (e.ButtonState == MouseButtonState.Pressed) window.DragMove(); };
        }

        public static void Show(string title, string text)
        {
            new Dialog(title, text, null, new[] { "OK" }, false).ShowDialog();
        }

        public static bool Confirm(string title, string text, string yes, bool danger = false)
        {
            var dialog = new Dialog(title, text, null, new[] { yes, "Cancel" }, danger);
            dialog.ShowDialog();
            return dialog.answer == 0;
        }

        /// <summary>Returns the name, or null when cancelled or empty.</summary>
        public static string AskName(string title, string value, string text = null)
        {
            var dialog = new Dialog(title, text, value, new[] { "OK", "Cancel" }, false);
            dialog.ShowDialog();
            string name = dialog.input.Text.Trim();
            return dialog.answer == 0 && name != "" ? name : null;
        }
    }
}
