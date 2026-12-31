using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Windows.Forms;

namespace FragFlash
{
    /// <summary>
    /// Something that stays on screen for longer: the low health glow or the stats.
    /// Its picture is drawn once, and only its opacity changes after that.
    /// </summary>
    public sealed class StaticOverlay : LayeredWindow
    {
        private const int FadeMs = 250;

        private readonly Timer timer = new Timer { Interval = 15 };
        private string content;
        private Point location;
        private double visibility;
        private long lastTick;
        private bool wanted;

        public StaticOverlay(string caption) : base(caption)
        {
            timer.Tick += (_, _) => Tick();
        }

        /// <summary>Shows a red (or other colour) glow around the edges of the area.</summary>
        public void ShowGlow(Rectangle area, Color color, int strength)
        {
            Show($"{area}|{color.ToArgb()}|{strength}", () =>
            {
                CreateCanvas(area.Width, area.Height);
                location = area.Location;
                using Bitmap glow = CreateGlow(area.Size, color, strength);
                using Graphics graphics = Graphics.FromImage(Canvas);
                graphics.CompositingMode = CompositingMode.SourceCopy;
                graphics.InterpolationMode = InterpolationMode.Bilinear;
                graphics.PixelOffsetMode = PixelOffsetMode.Half;
                using var attributes = new ImageAttributes();
                attributes.SetWrapMode(WrapMode.TileFlipXY);
                graphics.DrawImage(glow, new Rectangle(Point.Empty, area.Size),
                    0, 0, glow.Width, glow.Height, GraphicsUnit.Pixel, attributes);
            });
        }

        public void ShowText(Rectangle area, string text, int size, StatsPosition position)
        {
            Show($"{area}|{text}|{size}|{position}", () =>
            {
                using Bitmap bitmap = RenderText(text, Color.White, Math.Max(10f, area.Height * size / 100f));
                CreateCanvas(bitmap.Width, bitmap.Height);
                using (Graphics graphics = Graphics.FromImage(Canvas))
                    graphics.DrawImage(bitmap, new Rectangle(Point.Empty, bitmap.Size));

                int margin = area.Height / 60;
                bool right = position is StatsPosition.TopRight or StatsPosition.MiddleRight or StatsPosition.BottomRight;
                int y = position switch
                {
                    StatsPosition.TopLeft or StatsPosition.TopRight => area.Top + margin,
                    StatsPosition.MiddleLeft or StatsPosition.MiddleRight => area.Top + (area.Height - bitmap.Height) / 2,
                    // Stay above the health and ammo display.
                    _ => area.Bottom - area.Height / 10 - bitmap.Height
                };
                location = new Point(right ? area.Right - margin - bitmap.Width : area.Left + margin, y);
            });
        }

        public void FadeAway()
        {
            if (!wanted) return;
            wanted = false;
            StartFade();
        }

        private void Show(string newContent, Action draw)
        {
            if (content != newContent)
            {
                draw();
                content = newContent;
                if (visibility > 0) PresentNow();
            }
            if (wanted) return;
            wanted = true;
            PresentNow();
            ShowAboveGame();
            StartFade();
        }

        private void StartFade()
        {
            lastTick = Environment.TickCount64;
            timer.Start();
        }

        private void Tick()
        {
            long now = Environment.TickCount64;
            double step = (now - lastTick) / (double)FadeMs;
            lastTick = now;
            visibility = Math.Clamp(visibility + (wanted ? step : -step), 0, 1);
            PresentNow();
            if (visibility != (wanted ? 1 : 0)) return;

            timer.Stop();
            if (wanted) return;
            // A full-screen picture is several megabytes, so do not keep it around.
            HideWindow();
            FreeCanvas();
            content = null;
        }

        private void PresentNow() => Present(location, (byte)Math.Round(visibility * 255));

        private static Bitmap CreateGlow(Size area, Color color, int strength)
        {
            // The glow is soft, so a small version that gets enlarged looks the same.
            int width = Math.Max(2, area.Width / 8);
            int height = Math.Max(2, area.Height / 8);
            double reach = height * 0.25;
            var bitmap = new Bitmap(width, height, PixelFormat.Format32bppPArgb);
            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    int edge = Math.Min(Math.Min(x, width - 1 - x), Math.Min(y, height - 1 - y));
                    double closeness = Math.Max(0, 1 - edge / reach);
                    int alpha = (int)(255 * strength / 100.0 * closeness * closeness);
                    if (alpha > 0) bitmap.SetPixel(x, y, Color.FromArgb(alpha, color));
                }
            }
            return bitmap;
        }

        public override void Dispose()
        {
            timer.Dispose();
            base.Dispose();
        }
    }
}
