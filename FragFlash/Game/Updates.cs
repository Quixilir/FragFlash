using System;
using System.Net.Http;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;

namespace FragFlash
{
    public static class Updates
    {
        public const string Page = "https://github.com/Quixilir/FragFlash";

        public static Version Current => typeof(Updates).Assembly.GetName().Version;

        /// <summary>Returns the newer version, or null.</summary>
        public static async Task<string> FindAsync()
        {
            using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
            client.DefaultRequestHeaders.UserAgent.ParseAdd("FragFlash");
            using HttpResponseMessage response = await client.GetAsync("https://api.github.com/repos/Quixilir/FragFlash/releases/latest");
            // Not found means that there is no release yet.
            if (response.StatusCode == System.Net.HttpStatusCode.NotFound) return null;
            response.EnsureSuccessStatusCode();
            string tag = (string)JObject.Parse(await response.Content.ReadAsStringAsync())["tag_name"];
            return Version.TryParse(tag?.TrimStart('v', 'V'), out Version latest) &&
                latest > new Version(Current.Major, Current.Minor, Math.Max(0, Current.Build)) ? tag : null;
        }
    }
}
