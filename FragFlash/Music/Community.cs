using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;

namespace FragFlash
{
    /// <summary>A kit that was approved for the community page.</summary>
    public sealed class CommunityKit
    {
        public string Id { get; set; } = "";
        public string Name { get; set; } = "";
        public string Author { get; set; } = "";
        public string Description { get; set; } = "";
        public string License { get; set; } = "";
        public string Credits { get; set; } = "";
        public long Size { get; set; }
        public string Sha256 { get; set; } = "";
        /// <summary>File name of the picture, or empty.</summary>
        public string Cover { get; set; } = "";
        public int Tracks { get; set; }
    }

    /// <summary>
    /// The list of community kits. It lives on the "community" branch of the project, and only
    /// changes when the owner of the project approves or removes a kit.
    /// </summary>
    public static class Community
    {
        public const string SubmitPage = Updates.Page + "/issues/new?template=submit-kit.yml";
        private const long MaximumBytes = 30 * 1024 * 1024;
        private const int MaximumListBytes = 2 * 1024 * 1024;
        private static readonly HttpClient Http = CreateClient();

        /// <summary>Where the list is. Another place is only used for testing.</summary>
        public static string Address { get; set; } = "https://raw.githubusercontent.com/Quixilir/FragFlash/community/";

        public static string ReportPage(CommunityKit kit) => Updates.Page + "/issues/new?template=report-kit.yml&kit=" + Uri.EscapeDataString(kit.Id);

        public static async Task<List<CommunityKit>> LoadAsync()
        {
            using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            byte[] json = await GetAsync("index.json", MaximumListBytes, null, stop.Token);
            // Nothing has been approved yet.
            if (json == null) return new();
            var list = JsonConvert.DeserializeObject<Index>(System.Text.Encoding.UTF8.GetString(json));
            return (list?.Kits ?? new()).Where(IsUsable).ToList();
        }

        /// <summary>Returns the picture's bytes, or null.</summary>
        public static async Task<byte[]> GetCoverAsync(CommunityKit kit)
        {
            if (string.IsNullOrEmpty(kit.Cover)) return null;
            using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            return await GetAsync("covers/" + kit.Cover, MaximumListBytes, null, stop.Token);
        }

        /// <summary>Downloads a kit, checks that it is the approved file, and imports it.</summary>
        public static async Task<MusicKit> InstallAsync(CommunityKit kit, KitStore store, string folder, IProgress<double> progress, CancellationToken cancel)
        {
            byte[] data = await GetAsync($"kits/{kit.Id}.zip", Math.Min(kit.Size, MaximumBytes), progress, cancel)
                ?? throw new InvalidDataException("This kit is no longer available.");
            if (!Convert.ToHexString(SHA256.HashData(data)).Equals(kit.Sha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("The download is not the approved file, so it was not used. Refresh the page and try again.");
            string file = Path.Combine(folder, "community-" + Guid.NewGuid().ToString("N") + ".zip");
            try
            {
                return await Task.Run(() =>
                {
                    File.WriteAllBytes(file, data);
                    MusicKit added = store.ReadPackage(file);
                    added.CommunityId = kit.Id;
                    store.Save(added);
                    return added;
                }, CancellationToken.None);
            }
            finally
            {
                try { File.Delete(file); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            }
        }

        // Names become part of addresses, so only plain ones are accepted.
        private static bool IsUsable(CommunityKit kit) => kit != null && !string.IsNullOrWhiteSpace(kit.Name) &&
            Regex.IsMatch(kit.Id ?? "", @"\A[a-z0-9-]{1,80}\z") && Regex.IsMatch(kit.Sha256 ?? "", @"\A[0-9a-fA-F]{64}\z") &&
            (string.IsNullOrEmpty(kit.Cover) || Regex.IsMatch(kit.Cover, @"\A[a-z0-9-]{1,80}\.(png|jpg)\z")) &&
            kit.Size is > 0 and <= MaximumBytes;

        /// <summary>Returns null when the file does not exist.</summary>
        private static async Task<byte[]> GetAsync(string file, long maximum, IProgress<double> progress, CancellationToken cancel)
        {
            using HttpResponseMessage response = await Http.GetAsync(Address + file, HttpCompletionOption.ResponseHeadersRead, cancel);
            if (response.StatusCode == System.Net.HttpStatusCode.NotFound) return null;
            response.EnsureSuccessStatusCode();
            using Stream source = await response.Content.ReadAsStreamAsync(cancel);
            using var data = new MemoryStream();
            var buffer = new byte[81920];
            int read;
            while ((read = await source.ReadAsync(buffer, cancel)) > 0)
            {
                if (data.Length + read > maximum) throw new InvalidDataException("The file is larger than it should be.");
                data.Write(buffer, 0, read);
                progress?.Report(data.Length / (double)maximum);
            }
            return data.ToArray();
        }

        private static HttpClient CreateClient()
        {
            var client = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
            client.DefaultRequestHeaders.UserAgent.ParseAdd("FragFlash");
            return client;
        }

        private sealed class Index
        {
            public List<CommunityKit> Kits { get; set; }
        }
    }
}
