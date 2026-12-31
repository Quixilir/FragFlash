using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace FragFlash
{
    /// <summary>A picture already scaled for the screen, with one bitmap per GIF frame.</summary>
    public sealed class PreparedPicture : IDisposable
    {
        public List<Bitmap> Frames { get; } = new List<Bitmap>();
        public List<int> DelaysMs { get; } = new List<int>();
        public Size Size { get; init; }
        public long Bytes => 4L * Size.Width * Size.Height * Frames.Count;

        public int FrameAt(long elapsedMs)
        {
            if (Frames.Count < 2) return 0;
            long position = elapsedMs % DelaysMs.Sum(delay => (long)delay);
            for (int index = 0; index < DelaysMs.Count; index++)
            {
                position -= DelaysMs[index];
                if (position < 0) return index;
            }
            return Frames.Count - 1;
        }

        public void Dispose()
        {
            foreach (Bitmap frame in Frames) frame.Dispose();
        }
    }

    /// <summary>
    /// Finds, picks and caches pictures. Use it from the UI thread only;
    /// decoding happens in the background.
    /// </summary>
    public sealed class KillPictureLibrary : IDisposable
    {
        private const long CacheLimitBytes = 200L * 1024 * 1024;
        private const long PictureLimitBytes = 60L * 1024 * 1024;
        public static readonly string[] Extensions = { ".png", ".jpg", ".jpeg", ".gif", ".bmp" };

        private readonly Dictionary<string, List<string>> files = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, PreparedPicture> cache = new(StringComparer.OrdinalIgnoreCase);
        private readonly List<string> cacheOrder = new();
        private readonly Dictionary<string, string> lastPicked = new(StringComparer.OrdinalIgnoreCase);
        private readonly Random random = new();
        private int preloadVersion;
        private bool disposed;

        /// <summary>The picture on screen, which must not be thrown away.</summary>
        public Func<PreparedPicture> InUse { get; set; } = () => null;

        public static Dictionary<string, List<string>> Scan(string folder)
        {
            var result = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            foreach (string name in OverlayFolders.All)
            {
                var found = new List<string>();
                try
                {
                    string path = string.IsNullOrWhiteSpace(folder) ? null : Path.Combine(folder, name);
                    if (path != null && Directory.Exists(path))
                    {
                        found = Directory.EnumerateFiles(path)
                            .Where(file => Extensions.Contains(Path.GetExtension(file), StringComparer.OrdinalIgnoreCase))
                            .OrderBy(file => file, StringComparer.OrdinalIgnoreCase)
                            .ToList();
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
                {
                    Logger.LogError("Picture folder could not be read", ex);
                }
                result[name] = found;
            }
            return result;
        }

        public void SetFiles(Dictionary<string, List<string>> scanned)
        {
            files.Clear();
            foreach (var pair in scanned) files[pair.Key] = pair.Value;
        }

        public bool HasPictures(string folder)
        {
            return files.TryGetValue(folder, out List<string> choices) && choices.Count > 0;
        }

        /// <summary>Picks a picture from the first of these folders that has any.</summary>
        public string Pick(IEnumerable<string> folders, PictureOrder order)
        {
            foreach (string folder in folders)
            {
                if (!files.TryGetValue(folder, out List<string> choices) || choices.Count == 0) continue;

                lastPicked.TryGetValue(folder, out string previous);
                int last = previous == null ? -1 : choices.IndexOf(previous);
                int index;
                if (order == PictureOrder.InOrder)
                    index = (last + 1) % choices.Count;
                else if (last < 0 || choices.Count == 1)
                    index = random.Next(choices.Count);
                else
                    // Skip the previous picture so the same one never shows twice in a row.
                    index = (last + 1 + random.Next(choices.Count - 1)) % choices.Count;

                lastPicked[folder] = choices[index];
                return choices[index];
            }
            return null;
        }

        public async Task<PreparedPicture> PrepareAsync(string path, Size area, KillOverlaySettings settings, double scale = 1)
        {
            int height = Math.Max(16, (int)(area.Height * settings.Size * scale / 100));
            int maxWidth = Math.Max(16, area.Width);
            bool animate = settings.AnimateGifs;
            string key;
            try { key = $"{path}|{File.GetLastWriteTimeUtc(path).Ticks}|{height}|{maxWidth}|{animate}"; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }

            if (cache.TryGetValue(key, out PreparedPicture cached)) return cached;

            PreparedPicture picture;
            try
            {
                picture = await Task.Run(() => Load(path, height, maxWidth, animate));
            }
            catch (Exception ex)
            {
                // GDI+ reports damaged files with several unrelated exception types.
                Logger.LogError($"Picture could not be loaded: {path}", ex);
                return null;
            }

            if (disposed)
            {
                picture.Dispose();
                return null;
            }
            if (cache.TryGetValue(key, out cached))
            {
                picture.Dispose();
                return cached;
            }

            cache[key] = picture;
            cacheOrder.Add(key);
            TrimCache(picture);
            return picture;
        }

        /// <summary>Loads pictures ahead of time so the first kill shows without a delay.</summary>
        public async Task PreloadAsync(Size area, KillOverlaySettings settings)
        {
            int version = ++preloadVersion;
            foreach (string path in files.Values.SelectMany(list => list).ToList())
            {
                if (disposed || version != preloadVersion) return;
                if (cache.Values.Sum(picture => picture.Bytes) > CacheLimitBytes / 2) return;
                await PrepareAsync(path, area, settings);
            }
        }

        private void TrimCache(PreparedPicture newest)
        {
            long total = cache.Values.Sum(picture => picture.Bytes);
            for (int index = 0; index < cacheOrder.Count && total > CacheLimitBytes;)
            {
                PreparedPicture candidate = cache[cacheOrder[index]];
                if (candidate == newest || candidate == InUse())
                {
                    index++;
                    continue;
                }
                total -= candidate.Bytes;
                cache.Remove(cacheOrder[index]);
                cacheOrder.RemoveAt(index);
                candidate.Dispose();
            }
        }

        private static PreparedPicture Load(string path, int height, int maxWidth, bool animate)
        {
            // Read the whole file first so it is not locked while the app runs.
            using var stream = new MemoryStream(File.ReadAllBytes(path));
            using Image source = Image.FromStream(stream);
            ApplyPhotoRotation(source);

            double scale = Math.Min((double)height / source.Height, (double)maxWidth / source.Width);
            var size = new Size(
                Math.Max(1, (int)Math.Round(source.Width * scale)),
                Math.Max(1, (int)Math.Round(source.Height * scale)));
            var picture = new PreparedPicture { Size = size };

            int count = 1;
            byte[] delays = null;
            if (animate && source.FrameDimensionsList.Contains(FrameDimension.Time.Guid))
            {
                count = source.GetFrameCount(FrameDimension.Time);
                if (count > 1 && source.PropertyIdList.Contains(0x5100))
                    delays = source.GetPropertyItem(0x5100).Value;
            }

            // Drop frames evenly from very long GIFs to keep memory use low.
            long frameBytes = 4L * size.Width * size.Height;
            int maxFrames = (int)Math.Clamp(PictureLimitBytes / frameBytes, 1, 300);
            int step = (count + maxFrames - 1) / maxFrames;

            try
            {
                for (int index = 0; index < count; index++)
                {
                    int delay = 100;
                    if (delays != null && delays.Length >= (index + 1) * 4)
                        delay = BitConverter.ToInt32(delays, index * 4) * 10;
                    // Browsers also treat very small delays as 100 ms.
                    if (delay < 20) delay = 100;

                    if (index % step != 0)
                    {
                        picture.DelaysMs[^1] += delay;
                        continue;
                    }

                    if (count > 1) source.SelectActiveFrame(FrameDimension.Time, index);
                    picture.Frames.Add(Resize(source, size));
                    picture.DelaysMs.Add(delay);
                }
                return picture;
            }
            catch
            {
                picture.Dispose();
                throw;
            }
        }

        private static Bitmap Resize(Image source, Size size)
        {
            var result = new Bitmap(size.Width, size.Height, PixelFormat.Format32bppPArgb);
            using Graphics graphics = Graphics.FromImage(result);
            graphics.CompositingMode = CompositingMode.SourceCopy;
            graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
            graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
            using var attributes = new ImageAttributes();
            // Avoids a faint see-through line around the edges.
            attributes.SetWrapMode(WrapMode.TileFlipXY);
            graphics.DrawImage(source, new Rectangle(Point.Empty, size),
                0, 0, source.Width, source.Height, GraphicsUnit.Pixel, attributes);
            return result;
        }

        private static void ApplyPhotoRotation(Image image)
        {
            const int orientation = 0x0112;
            if (!image.PropertyIdList.Contains(orientation)) return;
            RotateFlipType rotation = BitConverter.ToUInt16(image.GetPropertyItem(orientation).Value, 0) switch
            {
                2 => RotateFlipType.RotateNoneFlipX,
                3 => RotateFlipType.Rotate180FlipNone,
                4 => RotateFlipType.Rotate180FlipX,
                5 => RotateFlipType.Rotate90FlipX,
                6 => RotateFlipType.Rotate90FlipNone,
                7 => RotateFlipType.Rotate270FlipX,
                8 => RotateFlipType.Rotate270FlipNone,
                _ => RotateFlipType.RotateNoneFlipNone
            };
            if (rotation != RotateFlipType.RotateNoneFlipNone) image.RotateFlip(rotation);
        }

        public void Dispose()
        {
            disposed = true;
            foreach (PreparedPicture picture in cache.Values) picture.Dispose();
            cache.Clear();
            cacheOrder.Clear();
        }
    }
}
