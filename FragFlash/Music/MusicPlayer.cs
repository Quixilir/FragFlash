using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace FragFlash
{
    /// <summary>
    /// Plays the music. Tracks are mixed together, so one fades out while the next one fades in.
    /// Reopens the audio device by itself when it is unplugged or changed.
    /// </summary>
    public sealed class MusicPlayer : IDisposable
    {
        private const int FadeInMs = 60;
        private static readonly WaveFormat Format = WaveFormat.CreateIeeeFloatWaveFormat(48000, 2);

        private readonly object gate = new();
        private readonly List<Voice> voices = new();
        private readonly Timer timer;
        private WaveOutEvent output;
        private long silentSince;
        private bool disposed;

        private volatile float masterVolume = 0.7f;
        private volatile float gameVolume = 1;

        public MusicPlayer()
        {
            timer = new Timer(_ => Maintain(), null, 500, 500);
        }

        /// <summary>Raised, on any thread, when a preview starts or ends.</summary>
        public event Action PreviewChanged;

        /// <summary>Also receives the tracks played with share, before the master volume. Called on the audio thread.</summary>
        public Action<float[], int> Listener { get; set; }

        public int FadeOutMs { get; set; } = 800;

        /// <summary>From 0 to 1, for all music.</summary>
        public float MasterVolume { get => masterVolume; set => masterVolume = Math.Clamp(value, 0, 1); }

        /// <summary>From 0 to 1, for game music but not previews. Used while CS2 is not active.</summary>
        public float GameVolume { get => gameVolume; set => gameVolume = Math.Clamp(value, 0, 1); }

        /// <summary>The track being previewed, or null.</summary>
        public Track Preview { get; private set; }

        public bool IsPlaying { get { lock (gate) return voices.Any(voice => !voice.Ending); } }

        /// <summary>True while a track that is shared with teammates can be heard.</summary>
        public bool IsSharing { get { lock (gate) return voices.Any(voice => voice.Shared); } }

        public void Play(string path, Track track, bool loop = false, double maximumSeconds = 0, bool share = false)
        {
            Start(path, track, loop, track.Length > 0 ? track.Length : maximumSeconds, false, share);
        }

        /// <summary>Plays a track from the kit editor. Throws when the file cannot be played.</summary>
        public void PlayPreview(string path, Track track, double maximumSeconds = 0)
        {
            Start(path, track, false, track.Length > 0 ? track.Length : maximumSeconds, true);
            PreviewChanged?.Invoke();
        }

        /// <summary>Fades out everything.</summary>
        public void Stop()
        {
            bool preview;
            lock (gate)
            {
                preview = Preview != null;
                Preview = null;
                foreach (Voice voice in voices) voice.FadeOut(FadeOutMs);
            }
            if (preview) PreviewChanged?.Invoke();
        }

        /// <summary>Stops at once and closes all files, so that a kit's folder can be renamed or deleted.</summary>
        public void StopNow()
        {
            lock (gate)
            {
                CloseOutput();
                foreach (Voice voice in voices) voice.Dispose();
                voices.Clear();
                Preview = null;
            }
            PreviewChanged?.Invoke();
        }

        private void Start(string path, Track track, bool loop, double seconds, bool preview, bool share = false)
        {
            var voice = new Voice(this, path, track, loop, seconds, preview, FadeOutMs) { Shared = share };
            lock (gate)
            {
                if (disposed)
                {
                    voice.Dispose();
                    return;
                }
                foreach (Voice old in voices) old.FadeOut(FadeOutMs);
                voices.Add(voice);
                Preview = preview ? track : null;
                OpenOutput();
            }
            _ = MeasureAsync(voice, path);
        }

        private static async Task MeasureAsync(Voice voice, string path) => voice.Loudness = await Loudness.GetGainAsync(path);

        private void OpenOutput()
        {
            if (output != null) return;
            try
            {
                output = new WaveOutEvent { DesiredLatency = 120 };
                WaveOutEvent current = output;
                output.PlaybackStopped += (_, e) =>
                {
                    if (e.Exception == null) return;
                    Logger.LogError("Audio device stopped, trying again", e.Exception);
                    // Not on this thread, because closing the device waits for it.
                    Task.Run(() => { lock (gate) if (output == current) CloseOutput(); });
                };
                output.Init(new Mixer(this));
                output.Play();
            }
            catch (Exception ex)
            {
                // For example no device is connected. Maintain tries again.
                Logger.LogError("Audio device could not be opened", ex);
                CloseOutput();
            }
        }

        private void CloseOutput()
        {
            WaveOutEvent old = output;
            output = null;
            if (old == null) return;
            // Its thread may be waiting for our lock, so close it elsewhere.
            Task.Run(() =>
            {
                try { old.Dispose(); } catch (Exception ex) { Logger.LogError("Audio device could not be closed", ex); }
            });
        }

        /// <summary>Reopens a lost device, and closes an idle one so that it uses nothing.</summary>
        private void Maintain()
        {
            lock (gate)
            {
                if (disposed) return;
                if (voices.Count > 0)
                {
                    silentSince = 0;
                    OpenOutput();
                }
                else if (output != null)
                {
                    long now = Environment.TickCount64;
                    if (silentSince == 0) silentSince = now;
                    else if (now - silentSince > 3000) CloseOutput();
                }
            }
        }

        public void Dispose()
        {
            timer.Dispose();
            StopNow();
            lock (gate) disposed = true;
        }

        /// <summary>Adds all voices together.</summary>
        private sealed class Mixer : ISampleProvider
        {
            private readonly MusicPlayer player;
            private float[] part = Array.Empty<float>(), shared = Array.Empty<float>();
            private float master = -1;

            public Mixer(MusicPlayer player) => this.player = player;

            public WaveFormat WaveFormat => Format;

            public int Read(float[] buffer, int offset, int count)
            {
                // Not Array.Clear: NAudio passes bytes disguised as floats, and it would clear only a quarter.
                for (int n = offset; n < offset + count; n++) buffer[n] = 0;
                if (part.Length < count) part = new float[count];
                Action<float[], int> listener = player.Listener;
                if (listener != null)
                {
                    if (shared.Length < count) shared = new float[count];
                    Array.Clear(shared, 0, count);
                }
                bool previewEnded = false;
                lock (player.gate)
                {
                    for (int i = player.voices.Count - 1; i >= 0; i--)
                    {
                        Voice voice = player.voices[i];
                        int read = voice.Read(part, 0, count);
                        for (int n = 0; n < read; n++) buffer[offset + n] += part[n];
                        if (listener != null && voice.Shared)
                            for (int n = 0; n < read; n++) shared[n] += part[n];
                        if (read == count) continue;
                        player.voices.RemoveAt(i);
                        voice.Dispose();
                        if (voice.IsPreview && voice.Track == player.Preview)
                        {
                            player.Preview = null;
                            previewEnded = true;
                        }
                    }
                }
                listener?.Invoke(shared, count);
                float target = player.masterVolume;
                if (master < 0) master = target;
                for (int n = offset; n < offset + count; n++)
                {
                    // Per sample, so half the step of a single track, which counts frames.
                    master += (target - master) * 0.00025f;
                    buffer[n] = Math.Clamp(buffer[n] * master, -1f, 1f);
                }
                if (previewEnded) Task.Run(() => player.PreviewChanged?.Invoke());
                return count;
            }
        }

        /// <summary>One playing track with its own volume and fades.</summary>
        private sealed class Voice : IDisposable
        {
            private readonly MusicPlayer player;
            private readonly WaveStream reader;
            private readonly ISampleProvider source;
            private readonly long fadeInFrames = Format.SampleRate * FadeInMs / 1000;
            private long position;
            // Never, but with room to add the length of a fade.
            private long fadeOutStart = long.MaxValue / 2;
            private long fadeOutFrames = 1;
            private float volume = -1;

            public Voice(MusicPlayer player, string path, Track track, bool loop, double seconds, bool preview, int fadeOutMs)
            {
                this.player = player;
                Track = track;
                IsPreview = preview;
                reader = OpenAudio(path);
                try
                {
                    double total = reader.TotalTime.TotalSeconds;
                    double start = track.Start < total ? track.Start : 0;
                    reader.CurrentTime = TimeSpan.FromSeconds(start);
                    ISampleProvider samples = reader as ISampleProvider ?? reader.ToSampleProvider();
                    // A loop also returns to its start when a length was chosen.
                    source = ToStereo(new Loop(samples, loop ? reader : null, TimeSpan.FromSeconds(start), loop ? seconds : 0));
                    if (source.WaveFormat.SampleRate != Format.SampleRate)
                        source = new WdlResamplingSampleProvider(source, Format.SampleRate);

                    double length = seconds > 0 ? Math.Min(seconds, total - start) : total - start;
                    if (!loop && length > 0)
                    {
                        // The fade is part of the length, so a track ends when its event does.
                        double fade = Math.Min(fadeOutMs / 1000.0, length / 2);
                        fadeOutFrames = Math.Max(1, (long)(fade * Format.SampleRate));
                        fadeOutStart = (long)((length - fade) * Format.SampleRate);
                    }
                }
                catch
                {
                    reader.Dispose();
                    throw;
                }
            }

            public Track Track { get; }
            public bool IsPreview { get; }
            public bool Shared { get; init; }
            public bool Ending => position >= fadeOutStart;
            public float Loudness { get; set; } = 1;

            public void FadeOut(int milliseconds)
            {
                if (Ending) return;
                fadeOutStart = position;
                fadeOutFrames = Math.Max(1, (long)milliseconds * Format.SampleRate / 1000);
            }

            public int Read(float[] buffer, int offset, int count)
            {
                int read;
                try { read = source.Read(buffer, offset, count); }
                catch (Exception ex)
                {
                    Logger.LogError("Track could not be read", ex);
                    return 0;
                }

                float target = Loudness * Track.Volume / 100f * (IsPreview ? 1 : player.gameVolume);
                if (volume < 0) volume = target;
                int frames = read / 2;
                for (int i = 0; i < frames; i++, position++)
                {
                    if (position >= fadeOutStart + fadeOutFrames) return i * 2;
                    // Glides to a changed volume in about 50 ms, which avoids clicks.
                    volume += (target - volume) * 0.0005f;
                    float gain = volume;
                    if (position < fadeInFrames) gain *= Curve(position / (float)fadeInFrames);
                    if (position >= fadeOutStart) gain *= Curve(1 - (position - fadeOutStart) / (float)fadeOutFrames);
                    buffer[offset + i * 2] *= gain;
                    buffer[offset + i * 2 + 1] *= gain;
                }
                return read;
            }

            /// <summary>An S-curve from 0 to 1, which sounds smoother than a straight line.</summary>
            private static float Curve(float value) => 0.5f - 0.5f * MathF.Cos(MathF.PI * value);

            public void Dispose() => reader.Dispose();

            private static ISampleProvider ToStereo(ISampleProvider source) => source.WaveFormat.Channels switch
            {
                1 => new MonoToStereoSampleProvider(source),
                2 => source,
                _ => new FirstTwoChannels(source)
            };
        }

        /// <summary>Keeps front left and right of a surround file.</summary>
        private sealed class FirstTwoChannels : ISampleProvider
        {
            private readonly ISampleProvider source;
            private float[] part = Array.Empty<float>();

            public FirstTwoChannels(ISampleProvider source)
            {
                this.source = source;
                WaveFormat = WaveFormat.CreateIeeeFloatWaveFormat(source.WaveFormat.SampleRate, 2);
            }

            public WaveFormat WaveFormat { get; }

            public int Read(float[] buffer, int offset, int count)
            {
                int channels = source.WaveFormat.Channels;
                int needed = count / 2 * channels;
                if (part.Length < needed) part = new float[needed];
                int frames = source.Read(part, 0, needed) / channels;
                for (int i = 0; i < frames; i++)
                {
                    buffer[offset + i * 2] = part[i * channels];
                    buffer[offset + i * 2 + 1] = part[i * channels + 1];
                }
                return frames * 2;
            }
        }

        /// <summary>Starts again at the end when a stream to rewind is given.</summary>
        private sealed class Loop : ISampleProvider
        {
            private readonly ISampleProvider source;
            private readonly WaveStream rewind;
            private readonly TimeSpan start;
            private readonly long limit;
            private long done;

            public Loop(ISampleProvider source, WaveStream rewind, TimeSpan start, double seconds)
            {
                this.source = source;
                this.rewind = rewind;
                this.start = start;
                limit = seconds > 0 ? (long)(seconds * WaveFormat.SampleRate) * WaveFormat.Channels : long.MaxValue;
            }

            public WaveFormat WaveFormat => source.WaveFormat;

            public int Read(float[] buffer, int offset, int count)
            {
                if (rewind == null) return source.Read(buffer, offset, count);
                int total = 0;
                bool justRewound = false;
                while (total < count)
                {
                    int wanted = (int)Math.Min(count - total, limit - done);
                    int read = wanted == 0 ? 0 : source.Read(buffer, offset + total, wanted);
                    total += read;
                    done += read;
                    if (read > 0)
                    {
                        justRewound = false;
                        continue;
                    }
                    // Nothing after rewinding means that the file is empty.
                    if (justRewound) break;
                    rewind.CurrentTime = start;
                    done = 0;
                    justRewound = true;
                }
                return total;
            }
        }

        public static WaveStream OpenAudio(string path)
        {
            try { return new AudioFileReader(path); }
            catch (Exception ex) when (ex is not (FileNotFoundException or DirectoryNotFoundException))
            {
                return new MediaFoundationReader(path);
            }
        }
    }
}
