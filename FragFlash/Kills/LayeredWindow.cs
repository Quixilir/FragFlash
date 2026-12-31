using System;
using System.ComponentModel;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace FragFlash
{
    /// <summary>
    /// A see-through window drawn above the game, like a crosshair overlay.
    /// It cannot take focus, and every click passes straight through to the game.
    /// It is a normal desktop window and never touches the game process.
    /// </summary>
    public abstract class LayeredWindow : NativeWindow, IDisposable
    {
        private IntPtr memoryDc;
        private IntPtr dib;
        private IntPtr previousBitmap;

        protected LayeredWindow(string caption)
        {
            CreateHandle(new CreateParams
            {
                Caption = caption,
                Style = unchecked((int)WS_POPUP),
                ExStyle = WS_EX_LAYERED | WS_EX_TRANSPARENT | WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW | WS_EX_TOPMOST
            });
        }

        protected Bitmap Canvas { get; private set; }

        protected void ShowAboveGame()
        {
            SetWindowPos(Handle, HWND_TOPMOST, 0, 0, 0, 0,
                SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE | SWP_SHOWWINDOW | SWP_NOOWNERZORDER);
        }

        protected void HideWindow()
        {
            if (Handle != IntPtr.Zero) ShowWindow(Handle, SW_HIDE);
        }

        protected static Bitmap RenderText(string text, Color color, float pixels)
        {
            using var path = new GraphicsPath();
            using (var family = new FontFamily("Segoe UI"))
                path.AddString(text, family, (int)FontStyle.Bold, pixels, PointF.Empty, StringFormat.GenericTypographic);
            using var outline = new Pen(Color.FromArgb(230, 0, 0, 0), Math.Max(2f, pixels * 0.16f)) { LineJoin = LineJoin.Round };
            RectangleF bounds = path.GetBounds();
            float padding = outline.Width + 2;

            var bitmap = new Bitmap(
                (int)Math.Ceiling(bounds.Width + padding * 2),
                (int)Math.Ceiling(bounds.Height + padding * 2),
                PixelFormat.Format32bppPArgb);
            using Graphics graphics = Graphics.FromImage(bitmap);
            using var fill = new SolidBrush(color);
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            graphics.TranslateTransform(padding - bounds.X, padding - bounds.Y);
            graphics.DrawPath(outline, path);
            graphics.FillPath(fill, path);
            return bitmap;
        }

        protected void CreateCanvas(int width, int height)
        {
            FreeCanvas();
            var info = new BITMAPINFOHEADER
            {
                biSize = Marshal.SizeOf<BITMAPINFOHEADER>(),
                biWidth = width,
                biHeight = -height,
                biPlanes = 1,
                biBitCount = 32
            };
            memoryDc = CreateCompatibleDC(IntPtr.Zero);
            dib = CreateDIBSection(memoryDc, ref info, 0, out IntPtr bits, IntPtr.Zero, 0);
            if (dib == IntPtr.Zero)
            {
                FreeCanvas();
                throw new Win32Exception("The overlay picture buffer could not be created.");
            }
            previousBitmap = SelectObject(memoryDc, dib);
            Canvas = new Bitmap(width, height, width * 4, PixelFormat.Format32bppPArgb, bits);
        }

        protected void FreeCanvas()
        {
            Canvas?.Dispose();
            Canvas = null;
            if (previousBitmap != IntPtr.Zero) SelectObject(memoryDc, previousBitmap);
            if (dib != IntPtr.Zero) DeleteObject(dib);
            if (memoryDc != IntPtr.Zero) DeleteDC(memoryDc);
            previousBitmap = dib = memoryDc = IntPtr.Zero;
        }

        protected void Present(Point location, byte alpha)
        {
            Size size = Canvas.Size;
            Point source = Point.Empty;
            var blend = new BLENDFUNCTION { SourceConstantAlpha = alpha, AlphaFormat = 1 };
            UpdateLayeredWindow(Handle, IntPtr.Zero, ref location, ref size, memoryDc, ref source, 0, ref blend, 2);
        }

        protected override void WndProc(ref Message m)
        {
            switch (m.Msg)
            {
                case 0x0084: // WM_NCHITTEST: let the window below have the mouse.
                    m.Result = new IntPtr(-1);
                    return;
                case 0x0021: // WM_MOUSEACTIVATE: never become the active window.
                    m.Result = new IntPtr(3);
                    return;
            }
            base.WndProc(ref m);
        }

        public virtual void Dispose()
        {
            FreeCanvas();
            if (Handle != IntPtr.Zero) DestroyHandle();
        }

        private const uint WS_POPUP = 0x80000000;
        private const int WS_EX_TOPMOST = 0x8;
        private const int WS_EX_TRANSPARENT = 0x20;
        private const int WS_EX_TOOLWINDOW = 0x80;
        private const int WS_EX_LAYERED = 0x80000;
        private const int WS_EX_NOACTIVATE = 0x8000000;
        private const int SW_HIDE = 0;
        private const uint SWP_NOSIZE = 0x1;
        private const uint SWP_NOMOVE = 0x2;
        private const uint SWP_NOACTIVATE = 0x10;
        private const uint SWP_SHOWWINDOW = 0x40;
        private const uint SWP_NOOWNERZORDER = 0x200;
        private static readonly IntPtr HWND_TOPMOST = new IntPtr(-1);

        [StructLayout(LayoutKind.Sequential)]
        private struct BITMAPINFOHEADER
        {
            public int biSize, biWidth, biHeight;
            public short biPlanes, biBitCount;
            public int biCompression, biSizeImage, biXPelsPerMeter, biYPelsPerMeter, biClrUsed, biClrImportant;
        }

        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        private struct BLENDFUNCTION
        {
            public byte BlendOp, BlendFlags, SourceConstantAlpha, AlphaFormat;
        }

        [DllImport("user32.dll")]
        private static extern bool UpdateLayeredWindow(IntPtr window, IntPtr screenDc, ref Point location, ref Size size,
            IntPtr sourceDc, ref Point source, int colorKey, ref BLENDFUNCTION blend, int flags);
        [DllImport("user32.dll")]
        private static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);
        [DllImport("user32.dll")]
        private static extern bool ShowWindow(IntPtr window, int command);
        [DllImport("gdi32.dll")]
        private static extern IntPtr CreateCompatibleDC(IntPtr dc);
        [DllImport("gdi32.dll")]
        private static extern IntPtr CreateDIBSection(IntPtr dc, ref BITMAPINFOHEADER info, uint usage, out IntPtr bits, IntPtr section, uint offset);
        [DllImport("gdi32.dll")]
        private static extern IntPtr SelectObject(IntPtr dc, IntPtr item);
        [DllImport("gdi32.dll")]
        private static extern bool DeleteObject(IntPtr item);
        [DllImport("gdi32.dll")]
        private static extern bool DeleteDC(IntPtr dc);
    }
}
