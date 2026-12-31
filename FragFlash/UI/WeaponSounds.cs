using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace FragFlash
{
    /// <summary>The Advanced mode list: every weapon by group, with its sounds for each kind of kill.</summary>
    public sealed class WeaponSounds : StackPanel
    {
        private static readonly (string Name, string[] Weapons)[] Groups =
        {
            ("Knife and Zeus", new[] { "knife", "taser" }),
            ("Pistols", new[] { "glock", "usp_silencer", "hkp2000", "p250", "elite", "fiveseven", "tec9", "cz75a", "deagle", "revolver" }),
            ("SMGs", new[] { "mac10", "mp9", "mp7", "mp5sd", "ump45", "p90", "bizon" }),
            ("Rifles", new[] { "galilar", "famas", "ak47", "m4a1", "m4a1_silencer", "sg556", "aug" }),
            ("Snipers", new[] { "ssg08", "awp", "scar20", "g3sg1" }),
            ("Shotguns and machine guns", new[] { "nova", "xm1014", "mag7", "sawedoff", "m249", "negev" }),
            ("Grenades", new[] { "hegrenade", "molotov", "incgrenade" })
        };

        private readonly HashSet<string> open = new();
        private KillOverlaySettings profile;

        /// <summary>The user changed a sound.</summary>
        public event Action Edited;

        public void Show(KillOverlaySettings shown)
        {
            profile = shown;
            Children.Clear();
            foreach ((string name, string[] weapons) in Groups)
            {
                Children.Add(new TextBlock { Text = name, Foreground = Ui.Brush("Muted"), FontSize = 12.5, Margin = new Thickness(0, 14, 0, 4) });
                foreach (string weapon in weapons) Children.Add(MakeWeapon(weapon));
            }
        }

        private FrameworkElement MakeWeapon(string weapon)
        {
            var box = new StackPanel();
            var details = new StackPanel { Margin = new Thickness(0, 2, 0, 6) };
            var count = new TextBlock { VerticalAlignment = VerticalAlignment.Center, FontSize = 12.5, Margin = new Thickness(0, 0, 12, 0) };
            var arrow = new TextBlock { Style = (Style)Ui.Find("Icon"), FontSize = 11, VerticalAlignment = VerticalAlignment.Center };
            string shownName = OverlayFolders.SoundWeapons[weapon];
            var line = new DockPanel();
            // Buttons centre their content, so give it the full width.
            box.SizeChanged += (_, _) => line.Width = Math.Max(0, box.ActualWidth - 24);
            DockPanel.SetDock(arrow, Dock.Right);
            DockPanel.SetDock(count, Dock.Right);
            line.Children.Add(arrow);
            line.Children.Add(count);
            line.Children.Add(new TextBlock { Text = shownName, VerticalAlignment = VerticalAlignment.Center });
            var header = new Button
            {
                Content = line, Style = (Style)Ui.Find("Plain"),
                Margin = new Thickness(0, 2, 0, 2), Padding = new Thickness(12, 7, 12, 7)
            };
            System.Windows.Automation.AutomationProperties.SetName(header, shownName + " sounds");

            void ShowState()
            {
                int sounds = profile.WeaponSounds.TryGetValue(weapon, out var own) ? own.Count(pair => pair.Value != "") : 0;
                count.Text = sounds == 0 ? "" : sounds == 1 ? "1 sound" : sounds + " sounds";
                count.Foreground = Ui.Brush("Accent");
                arrow.Text = open.Contains(weapon) ? "\uE70E" : "\uE70D";
                details.Visibility = open.Contains(weapon) ? Visibility.Visible : Visibility.Collapsed;
            }

            void Fill()
            {
                // Rows are only made when needed, because there are about 200 of them.
                if (details.Children.Count > 0) return;
                foreach (KillKind kind in KillKinds.For(weapon))
                {
                    var row = new SoundRow { Label = KillKinds.Name(kind), Path = profile.GetWeaponSound(weapon, kind) };
                    row.PathChanged += () =>
                    {
                        profile.SetWeaponSound(weapon, kind, row.Path);
                        ShowState();
                        Edited?.Invoke();
                    };
                    details.Children.Add(row);
                }
            }

            header.Click += (_, _) =>
            {
                if (!open.Remove(weapon)) open.Add(weapon);
                if (open.Contains(weapon)) Fill();
                ShowState();
            };
            if (open.Contains(weapon)) Fill();
            ShowState();
            box.Children.Add(header);
            box.Children.Add(details);
            return box;
        }
    }
}
