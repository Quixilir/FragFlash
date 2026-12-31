using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Windows.Forms;

namespace FragFlash
{
    /// <summary>Shows one picture with optional text, plays its animation and fades it out.</summary>
    public sealed class OverlayWindow : LayeredWindow
    {
        private readonly Timer timer = new Timer { Interval = 15 };
        private readonly Stopwatch clock = new Stopwatch();

        private KillOverlaySettings settings;
        private PreparedPicture picture;
        private Bitmap textBitmap;
        private Rectangle area;
        private Point origin;
        private Rectangle pictureBounds;
        private Point textLocation;

        private int drawnFrame;
        private float drawnScale;
        private Point shownLocation;
        private byte shownAlpha;

        public OverlayWindow() : base("FragFlash Overlay")
        {
            timer.Tick += (_, _) => Tick();
        }

        /// <summary>Raised when a picture has faded out by itself.</summary>
        public event EventHandler Finished;

        public bool IsShowing => timer.Enabled;

        public PreparedPicture CurrentPicture => picture;

        public void Show(PreparedPicture newPicture, string text, Color textColor, KillOverlaySettings newSettings, Rectangle targetArea)
        {
            Hide();
            if ((newPicture == null && string.IsNullOrEmpty(text)) || targetArea.Width <= 0 || targetArea.Height <= 0) return;

            settings = newSettings;
            picture = newPicture;
            area = targetArea;
            if (!string.IsNullOrEmpty(text))
                textBitmap = RenderText(text, textColor, Math.Max(10f, area.Height * settings.TextSize / 100f));

            LayOut();
            drawnFrame = -1;
            shownAlpha = 0;
            clock.Restart();
            Tick(true);
            ShowAboveGame();
            timer.Start();
        }

        public void Hide()
        {
            timer.Stop();
            HideWindow();
            picture = null;
            textBitmap?.Dispose();
            textBitmap = null;
            FreeCanvas();
        }

        private void LayOut()
        {
            Size size = picture?.Size ?? Size.Empty;
            // Leaves room for the pop animation, which briefly grows past full size.
            int margin = (int)Math.Ceiling(Math.Max(size.Width, size.Height) * 0.06);
            int width = Math.Max(size.Width + margin * 2, textBitmap?.Width ?? 0);
            int height = size.Height + margin * 2 + (textBitmap?.Height ?? 0);

            pictureBounds = new Rectangle((width - size.Width) / 2, margin, size.Width, size.Height);
            textLocation = new Point((width - (textBitmap?.Width ?? 0)) / 2, size.Height + margin * 2);

            // Position is the centre of the picture. Keep everything on the screen.
            int contentHeight = size.Height + (textBitmap == null ? 0 : margin + textBitmap.Height);
            int left = area.X + area.Width * settings.PositionX / 100 - size.Width / 2;
            int top = area.Y + area.Height * settings.PositionY / 100 - size.Height / 2;
            left = Math.Max(area.X, Math.Min(left, area.Right - size.Width));
            top = Math.Max(area.Y, Math.Min(top, area.Bottom - contentHeight));
            origin = new Point(left - pictureBounds.X, top - pictureBounds.Y);

            CreateCanvas(width, height);
        }

        private void Tick(bool force = false)
        {
            double time = clock.Elapsed.TotalMilliseconds;
            int fadeOutStart = settings.FadeInMs + settings.StayMs;
            if (time >= fadeOutStart + settings.FadeOutMs)
            {
                Hide();
                Finished?.Invoke(this, EventArgs.Empty);
                return;
            }

            double visibility = 1;
            if (time < settings.FadeInMs) visibility = time / settings.FadeInMs;
            else if (time > fadeOutStart) visibility = 1 - (time - fadeOutStart) / settings.FadeOutMs;
            byte alpha = (byte)Math.Round(255 * Math.Clamp(visibility, 0, 1) * settings.Opacity / 100.0);

            float scale = 1;
            Point location = origin;
            switch (settings.Animation)
            {
                case OverlayAnimation.Pop when time < 260:
                    scale = (float)(0.5 + 0.5 * EaseOutBack(time / 260));
                    break;
                case OverlayAnimation.SlideUp when time < 260:
                    location.Y += (int)(Math.Pow(1 - time / 260, 3) * area.Height * 0.08);
                    break;
                case OverlayAnimation.Shake when time < 450:
                    location.X += (int)(Math.Sin(time * 0.075) * (1 - time / 450) * area.Height * 0.012);
                    break;
            }

            int frame = picture?.FrameAt((long)time) ?? 0;
            bool redraw = frame != drawnFrame || scale != drawnScale;
            // While the picture just sits there, there is nothing to do at all.
            if (!force && !redraw && alpha == shownAlpha && location == shownLocation) return;

            if (redraw)
            {
                Draw(frame, scale);
                drawnFrame = frame;
                drawnScale = scale;
            }
            Present(location, alpha);
            shownAlpha = alpha;
            shownLocation = location;
        }

        private static double EaseOutBack(double value)
        {
            const double overshoot = 1.70158;
            double x = value - 1;
            return 1 + (overshoot + 1) * x * x * x + overshoot * x * x;
        }

        private void Draw(int frame, float scale)
        {
            using Graphics graphics = Graphics.FromImage(Canvas);
            graphics.Clear(Color.Transparent);
            if (picture != null)
            {
                RectangleF target = pictureBounds;
                target.Inflate(pictureBounds.Width * (scale - 1) / 2, pictureBounds.Height * (scale - 1) / 2);
                graphics.InterpolationMode = scale == 1 ? InterpolationMode.NearestNeighbor : InterpolationMode.Bilinear;
                graphics.PixelOffsetMode = PixelOffsetMode.Half;
                graphics.DrawImage(picture.Frames[frame], target);
            }
            if (textBitmap != null)
                graphics.DrawImage(textBitmap, new Rectangle(textLocation, textBitmap.Size));
            graphics.Flush(FlushIntention.Sync);
        }

        public override void Dispose()
        {
            Hide();
            timer.Dispose();
            base.Dispose();
        }
    }
}
