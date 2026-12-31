using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using NAudio.Wave;

namespace FragFlash
{
    /// <summary>
    /// Plays short sounds from memory. It is separate from the music player,
    /// so a kill sound never cuts off the current track.
    /// </summary>
    public sealed class KillSoundPlayer : IDisposable
    {
        public const int MaximumSeconds = 15;

        private readonly Dictionary<string, Sound> sounds = new(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<WaveOutEvent> playing = new();
        private bool disposed;

        public async Task PreloadAsync(params string[] paths)
        {
            foreach (string path in paths) await GetSoundAsync(path);
        }

        public async Task PlayAsync(string path, int volume, double rate = 1)
        {
            Sound sound = await GetSoundAsync(path);
            if (sound == null || disposed) return;

            WaveOutEvent output = null;
            try
            {
                output = new WaveOutEvent { DesiredLatency = 100 };
                WaveOutEvent current = output;
                output.PlaybackStopped += (_, _) =>
                {
                    if (playing.Remove(current)) current.Dispose();
                };
                output.Init(new Playback(sound, volume / 100f, rate));
                playing.Add(output);
                output.Play();
            }
            catch (Exception ex)
            {
                // For example, no audio device is connected.
                Logger.LogError("Kill sound could not be played", ex);
                if (output != null)
                {
                    playing.Remove(output);
                    output.Dispose();
                }
            }
        }

        private async Task<Sound> GetSoundAsync(string path)
        {
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return null;
            if (sounds.TryGetValue(path, out Sound cached)) return cached;
            try
            {
                Sound sound = await Task.Run(() => Load(path));
                sounds[path] = sound;
                return sound;
            }
            catch (Exception ex)
            {
                Logger.LogError($"Kill sound could not be loaded: {path}", ex);
                return null;
            }
        }

        private static Sound Load(string path)
        {
            using var reader = new AudioFileReader(path);
            int limit = reader.WaveFormat.SampleRate * reader.WaveFormat.Channels * MaximumSeconds;
            var samples = new List<float>();
            var buffer = new float[reader.WaveFormat.SampleRate * reader.WaveFormat.Channels];
            int read;
            while (samples.Count < limit && (read = reader.Read(buffer, 0, buffer.Length)) > 0)
                samples.AddRange(new ArraySegment<float>(buffer, 0, read));
            return new Sound(reader.WaveFormat, samples.ToArray());
        }

        public void Dispose()
        {
            disposed = true;
            foreach (WaveOutEvent output in new List<WaveOutEvent>(playing)) output.Dispose();
            playing.Clear();
        }

        private sealed record Sound(WaveFormat Format, float[] Samples);

        private sealed class Playback : ISampleProvider
        {
            private readonly Sound sound;
            private readonly float volume;
            private readonly double rate;
            private double position;

            public Playback(Sound sound, float volume, double rate)
            {
                this.rate = rate;
                this.sound = sound;
                this.volume = volume;
            }

            public WaveFormat WaveFormat => sound.Format;

            public int Read(float[] buffer, int offset, int count)
            {
                // Position counts frames (one sample per channel). Stepping through them
                // faster raises the pitch; in-between values are blended.
                int channels = sound.Format.Channels;
                int frames = sound.Samples.Length / channels;
                int written = 0;
                while (written + channels <= count && position < frames)
                {
                    int current = (int)position;
                    int next = Math.Min(current + 1, frames - 1);
                    float blend = (float)(position - current);
                    for (int channel = 0; channel < channels; channel++)
                    {
                        float a = sound.Samples[current * channels + channel];
                        float b = sound.Samples[next * channels + channel];
                        buffer[offset + written++] = (a + (b - a) * blend) * volume;
                    }
                    position += rate;
                }
                return written;
            }
        }
    }
}
