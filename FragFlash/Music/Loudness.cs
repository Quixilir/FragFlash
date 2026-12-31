using System;
using System.Collections.Concurrent;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using NAudio.Wave;

namespace FragFlash
{
    /// <summary>Works out how much to turn a file up or down, so that kits sound equally loud.</summary>
    public static class Loudness
    {
        private const float TargetPeak = 0.6f;
        private static readonly ConcurrentDictionary<string, float> Known = new(StringComparer.OrdinalIgnoreCase);
        private static readonly SemaphoreSlim OneAtATime = new(1, 1);

        public static async Task<float> GetGainAsync(string path)
        {
            try
            {
                string key = $"{path}|{new FileInfo(path).Length}|{File.GetLastWriteTimeUtc(path).Ticks}";
                if (Known.TryGetValue(key, out float gain)) return gain;
                await OneAtATime.WaitAsync();
                try
                {
                    if (!Known.TryGetValue(key, out gain)) Known[key] = gain = await Task.Run(() => Measure(path));
                    return gain;
                }
                finally { OneAtATime.Release(); }
            }
            catch (Exception ex)
            {
                Logger.LogError("Loudness could not be measured", ex);
                return 1;
            }
        }

        private static float Measure(string path)
        {
            using WaveStream reader = MusicPlayer.OpenAudio(path);
            ISampleProvider samples = reader as ISampleProvider ?? reader.ToSampleProvider();
            var buffer = new float[samples.WaveFormat.SampleRate * samples.WaveFormat.Channels];
            float peak = 0;
            int read;
            for (int second = 0; second < 900 && (read = samples.Read(buffer, 0, buffer.Length)) > 0; second++)
                for (int i = 0; i < read; i++) peak = Math.Max(peak, Math.Abs(buffer[i]));
            return peak <= 0 ? 1 : Math.Clamp(TargetPeak / peak, 0.1f, 3f);
        }
    }
}
