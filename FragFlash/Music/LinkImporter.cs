using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace FragFlash
{
    /// <summary>
    /// Gets a song from a link with yt-dlp. Its files are only downloaded after the user agrees,
    /// come from the official GitHub releases, and are checked against the published checksums.
    /// </summary>
    public sealed class LinkImporter
    {
        private const string YtDlpRelease = "https://github.com/yt-dlp/yt-dlp/releases/latest/download/";
        private const string DenoRelease = "https://github.com/denoland/deno/releases/latest/download/";
        private const string DenoZip = "deno-x86_64-pc-windows-msvc.zip";
        private const int MaximumMinutes = 20;

        private static readonly HttpClient Http = CreateClient();
        private readonly string ytDlp, deno, folder;

        public LinkImporter(string toolsFolder)
        {
            folder = toolsFolder;
            ytDlp = Path.Combine(folder, "yt-dlp.exe");
            deno = Path.Combine(folder, "deno.exe");
        }

        public sealed record Song(string File, string Title, string Artwork);

        public bool IsReady => File.Exists(ytDlp) && File.Exists(deno);

        /// <summary>Asks before the helper programs are downloaded. True when they are there or allowed.</summary>
        public static bool AskToInstall()
        {
            return Hub.Importer.IsReady || Dialog.Confirm("Download two helper programs?",
                "Links need yt-dlp (24 MB) and Deno (44 MB, unpacks to about 100 MB). FragFlash gets them once from their official GitHub pages, checks them, " +
                "and keeps them in the tools folder beside your kits.\n\nOnly use songs that you are allowed to download.", "Download");
        }

        public async Task InstallAsync(IProgress<string> progress, CancellationToken cancel)
        {
            Directory.CreateDirectory(folder);
            if (!File.Exists(ytDlp))
            {
                string sums = await Http.GetStringAsync(YtDlpRelease + "SHA2-256SUMS", cancel);
                string line = sums.Split('\n').FirstOrDefault(text => text.TrimEnd().EndsWith(" yt-dlp.exe"));
                await DownloadAsync(YtDlpRelease + "yt-dlp.exe", ytDlp, FindHash(line), "yt-dlp", progress, cancel);
            }
            if (!File.Exists(deno))
            {
                string zip = Path.Combine(folder, DenoZip);
                string hash = FindHash(await Http.GetStringAsync(DenoRelease + DenoZip + ".sha256sum", cancel));
                await DownloadAsync(DenoRelease + DenoZip, zip, hash, "Deno", progress, cancel);
                try
                {
                    using ZipArchive archive = ZipFile.OpenRead(zip);
                    ZipArchiveEntry entry = archive.GetEntry("deno.exe") ?? throw new InvalidDataException("The Deno download is incomplete.");
                    entry.ExtractToFile(deno + ".tmp", true);
                    File.Move(deno + ".tmp", deno, true);
                }
                finally { File.Delete(zip); }
            }
        }

        /// <summary>Downloads the song behind a link into <paramref name="target"/>.</summary>
        public async Task<Song> GetAsync(string link, string target, IProgress<string> progress, CancellationToken cancel)
        {
            if (!Uri.TryCreate(link?.Trim(), UriKind.Absolute, out Uri uri) || uri.Scheme is not ("https" or "http"))
                throw new InvalidDataException("Paste a full link, for example from the Share button on YouTube.");
            Directory.CreateDirectory(target);

            string search = uri.AbsoluteUri, title = null, artwork = null;
            if (uri.Host.Equals("open.spotify.com", StringComparison.OrdinalIgnoreCase))
            {
                progress.Report("Reading the song name from Spotify...");
                (title, artwork) = await ReadSpotifyAsync(uri, cancel);
                // Spotify's own audio is protected, so look for the same song on YouTube.
                search = "ytsearch1:" + title + " audio";
            }

            progress.Report(title == null ? "Downloading the song..." : $"Looking for \"{title}\" on YouTube...");
            string[] result;
            try { result = await RunAsync(search, target, progress, cancel); }
            catch (InvalidOperationException first)
            {
                // Websites change often, and an update usually fixes it.
                Logger.LogError("yt-dlp failed, updating it", first);
                progress.Report("That did not work. Updating yt-dlp and trying again...");
                await StartAsync(new[] { "--ignore-config", "-U" }, null, cancel);
                result = await RunAsync(search, target, progress, cancel);
            }
            title ??= result[0];
            string thumbnail = artwork ?? result[1];
            string downloaded = Path.GetFullPath(result[2]);
            if (Path.GetDirectoryName(downloaded) != Path.GetFullPath(target).TrimEnd('\\') || !File.Exists(downloaded))
                throw new InvalidDataException("The download did not produce a song.");

            progress.Report("Converting to MP3...");
            string song = Path.Combine(target, KitStore.CleanName(title) + ".mp3");
            await Task.Run(() => KitMaker.ConvertToMp3(downloaded, song), cancel);
            File.Delete(downloaded);
            return new Song(song, title, await DownloadArtworkAsync(thumbnail, target, cancel));
        }

        private async Task<string[]> RunAsync(string source, string target, IProgress<string> progress, CancellationToken cancel)
        {
            const string marker = "FRAGFLASH:";
            var lines = new List<string>();
            var arguments = new[]
            {
                // User configuration could change where files go.
                "--ignore-config", "--no-playlist", "--no-cache-dir", "--no-simulate", "--no-warnings", "--encoding", "utf-8",
                "--js-runtimes", "deno:" + deno, "--socket-timeout", "20", "--max-filesize", "200M",
                "--match-filters", $"!is_live & duration<=?{MaximumMinutes * 60}",
                "-f", "bestaudio[ext=m4a]/bestaudio[ext=mp3]/best[ext=mp4]",
                "--newline", "--progress", "--progress-template", "download:" + marker + "progress %(progress._percent_str)s",
                "--print", "before_dl:" + marker + "title %(title)s",
                "--print", "before_dl:" + marker + "thumbnail %(thumbnail)s",
                "--print", "after_move:" + marker + "file %(filepath)s",
                "-o", Path.Combine(target.Replace("%", "%%"), "download.%(ext)s"), "--", source
            };
            await StartAsync(arguments, line =>
            {
                if (!line.StartsWith(marker)) return;
                line = line.Substring(marker.Length);
                if (line.StartsWith("progress ")) progress.Report($"Downloading the song... {line.Substring(9).Trim()}");
                else lines.Add(line);
            }, cancel);

            string Get(string key) => lines.LastOrDefault(line => line.StartsWith(key + " "))?.Substring(key.Length + 1).Trim();
            if (Get("file") == null)
                throw new InvalidDataException($"No song was found there. Live streams and videos longer than {MaximumMinutes} minutes are skipped.");
            return new[] { Get("title") ?? "Imported song", Get("thumbnail"), Get("file") };
        }

        private async Task StartAsync(IEnumerable<string> arguments, Action<string> onLine, CancellationToken cancel)
        {
            var start = new ProcessStartInfo(ytDlp)
            {
                UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = folder,
                RedirectStandardOutput = true, RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8
            };
            foreach (string argument in arguments) start.ArgumentList.Add(argument);
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            limit.CancelAfter(TimeSpan.FromMinutes(5));
            using Process process = Process.Start(start);
            try
            {
                Task<string> errors = process.StandardError.ReadToEndAsync(limit.Token);
                while (await process.StandardOutput.ReadLineAsync(limit.Token) is { } line) onLine?.Invoke(line);
                await process.WaitForExitAsync(limit.Token);
                if (process.ExitCode == 0) return;
                string problem = (await errors).Split('\n').LastOrDefault(text => text.StartsWith("ERROR:"))?.Substring(6).Trim();
                throw new InvalidOperationException(problem ?? "The song could not be downloaded.");
            }
            catch (OperationCanceledException)
            {
                try { process.Kill(true); } catch (InvalidOperationException) { }
                if (cancel.IsCancellationRequested) throw;
                throw new TimeoutException("The download took longer than 5 minutes and was stopped.");
            }
        }

        private static async Task<(string Title, string Artwork)> ReadSpotifyAsync(Uri link, CancellationToken cancel)
        {
            if (!Regex.IsMatch(link.AbsolutePath, @"^/(intl-[a-z-]+/)?track/\w+$", RegexOptions.IgnoreCase))
                throw new InvalidDataException("Only links to a single Spotify song work, not playlists or albums.");
            string page = await Http.GetStringAsync(link.GetLeftPart(UriPartial.Path), cancel);
            return ParseSpotify(page);
        }

        public static (string Title, string Artwork) ParseSpotify(string page)
        {
            string Meta(string name)
            {
                Match match = Regex.Match(page, $"<meta property=\"og:{name}\" content=\"([^\"]*)\"");
                return match.Success ? WebUtility.HtmlDecode(match.Groups[1].Value) : null;
            }
            string title = Meta("title");
            if (string.IsNullOrWhiteSpace(title)) throw new InvalidDataException("Spotify did not show the name of this song. Try a YouTube link.");
            // Looks like "Artist · Album · Song · Year".
            string artist = Meta("description")?.Split('·')[0].Trim();
            return (string.IsNullOrEmpty(artist) ? title : $"{artist} - {title}", Meta("image"));
        }

        private static async Task<string> DownloadArtworkAsync(string address, string target, CancellationToken cancel)
        {
            if (!Uri.TryCreate(address, UriKind.Absolute, out Uri uri) || uri.Scheme != "https") return null;
            try
            {
                byte[] data = await Http.GetByteArrayAsync(uri, cancel);
                bool jpeg = data.Length > 3 && data[0] == 0xFF && data[1] == 0xD8;
                bool png = data.Length > 3 && data[0] == 0x89 && data[1] == 'P';
                // Others, such as WebP, cannot be shown on every PC.
                if (!jpeg && !png) return null;
                string file = Path.Combine(target, jpeg ? "artwork.jpg" : "artwork.png");
                await File.WriteAllBytesAsync(file, data, cancel);
                return file;
            }
            catch (HttpRequestException ex)
            {
                Logger.LogError("Artwork could not be downloaded", ex);
                return null;
            }
        }

        private static async Task DownloadAsync(string address, string file, string expectedHash, string name, IProgress<string> progress, CancellationToken cancel)
        {
            string temporary = file + ".part";
            try
            {
                using HttpResponseMessage response = await Http.GetAsync(address, HttpCompletionOption.ResponseHeadersRead, cancel);
                response.EnsureSuccessStatusCode();
                long total = response.Content.Headers.ContentLength ?? 0;
                using (Stream source = await response.Content.ReadAsStreamAsync(cancel))
                using (var destination = new FileStream(temporary, FileMode.Create, FileAccess.Write))
                {
                    var buffer = new byte[131072];
                    long done = 0, shown = -1;
                    while (true)
                    {
                        // A dead connection must not hang forever.
                        using var stalled = CancellationTokenSource.CreateLinkedTokenSource(cancel);
                        stalled.CancelAfter(TimeSpan.FromSeconds(30));
                        int read;
                        try { read = await source.ReadAsync(buffer, stalled.Token); }
                        catch (OperationCanceledException) when (!cancel.IsCancellationRequested)
                        {
                            throw new TimeoutException($"The download of {name} stopped responding. Check your connection and try again.");
                        }
                        if (read == 0) break;
                        await destination.WriteAsync(buffer.AsMemory(0, read), cancel);
                        done += read;
                        long percent = total > 0 ? done * 100 / total : 0;
                        if (percent != shown) progress.Report($"Downloading {name}... {shown = percent}%");
                    }
                }
                using (FileStream check = File.OpenRead(temporary))
                {
                    string hash = Convert.ToHexString(await SHA256.HashDataAsync(check, cancel));
                    if (!hash.Equals(expectedHash, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException($"The download of {name} does not match its official checksum, so it was not used. Try again.");
                }
                File.Move(temporary, file, true);
            }
            finally { File.Delete(temporary); }
        }

        /// <summary>Checksum files come in several layouts, but all contain the 64 characters.</summary>
        private static string FindHash(string text)
        {
            Match match = Regex.Match(text ?? "", @"\b[0-9a-fA-F]{64}\b");
            return match.Success ? match.Value : throw new InvalidDataException("The official checksum could not be read. Try again later.");
        }

        private static HttpClient CreateClient()
        {
            var client = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
            client.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 FragFlash");
            return client;
        }
    }
}
