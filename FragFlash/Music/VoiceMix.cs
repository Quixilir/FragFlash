using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace FragFlash
{
    public sealed record AudioDevice(string Id, string Name);

    /// <summary>What the voice mix should do. A copy, so that it can be used on any thread.</summary>
    public sealed record VoiceMixOptions(bool Enabled, string Microphone, string Cable,
        bool Voice, bool Music, int VoiceVolume, int MusicVolume);

    /// <summary>
    /// Lets teammates hear the MVP music. Mixes the real microphone with that music, and plays the
    /// result into a virtual audio cable, whose other end the game uses as its microphone.
    /// Nothing is opened, and nothing is recorded, until the user switches it on.
    /// </summary>
    public sealed class VoiceMix : IDisposable
    {
        public const string CableWebsite = "https://vb-audio.com/Cable/";
        public static readonly WaveFormat Format = WaveFormat.CreateIeeeFloatWaveFormat(48000, 2);
        private static readonly string[] CableNames = { "VB-Audio", "Virtual Cable", "VoiceMeeter", "Virtual Audio Cable" };

        // Held while devices open and close. The audio threads never take it.
        private readonly object deviceGate = new();
        private readonly Timer timer;
        // The microphone must be quick. Music arrives in larger pieces, and nobody notices its delay.
        private readonly AudioBuffer voice = new(30, 120);
        private readonly AudioBuffer music = new(90, 320);

        private volatile VoiceMixOptions options = new(false, "", "", true, true, 100, 35);
        private WasapiCapture capture;
        private WasapiOut output;
        private string openMicrophone, openCable;
        private volatile bool captureLost, outputLost;
        private volatile bool running;
        private volatile float voiceLevel;
        private bool disposed;

        public VoiceMix()
        {
            timer = new Timer(_ => Maintain(), null, Timeout.Infinite, Timeout.Infinite);
        }

        /// <summary>Raised, on any thread, when the state or the problem changes.</summary>
        public event Action Changed;

        public bool Running => running;

        /// <summary>Why it does not work, or null.</summary>
        public string Problem { get; private set; }

        /// <summary>Loudness of the microphone right now, from 0 to 1.</summary>
        public float VoiceLevel => running ? voiceLevel : 0;

        public void Apply(VoiceMixOptions wanted)
        {
            options = wanted;
            if (!wanted.Music) music.Clear();
            // Not on the UI thread, because devices can take a moment to open.
            timer.Change(0, wanted.Enabled ? 2000 : Timeout.Infinite);
        }

        /// <summary>Receives the music as stereo at 48 kHz.</summary>
        public void AddMusic(float[] samples, int count)
        {
            if (running && options.Music) music.Write(samples, 0, count);
        }

        /// <summary>Real microphones. Virtual cables are left out, because the mix would feed itself.</summary>
        public static List<AudioDevice> Microphones() => List(DataFlow.Capture).Where(device => !IsCable(device)).ToList();

        /// <summary>Virtual cables to play into, the usual one first.</summary>
        public static List<AudioDevice> Cables() => List(DataFlow.Render)
            .Where(device => IsCable(device) && !device.Name.Contains("16ch", StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(device => device.Name.StartsWith("CABLE Input", StringComparison.OrdinalIgnoreCase)).ToList();

        /// <summary>The microphone to choose in the game for a cable.</summary>
        public static string MicrophoneNameOf(AudioDevice cable) => cable.Name.Replace("Input", "Output");

        private static bool IsCable(AudioDevice device) =>
            CableNames.Any(name => device.Name.Contains(name, StringComparison.OrdinalIgnoreCase));

        private static List<AudioDevice> List(DataFlow flow)
        {
            var found = new List<AudioDevice>();
            try
            {
                using var enumerator = new MMDeviceEnumerator();
                foreach (MMDevice device in enumerator.EnumerateAudioEndPoints(flow, DeviceState.Active))
                    using (device) found.Add(new AudioDevice(device.ID, device.FriendlyName));
            }
            catch (Exception ex) { Logger.LogError("Audio devices could not be listed", ex); }
            return found;
        }

        /// <summary>The chosen microphone, or the one Windows uses for calls. Null when it is missing.</summary>
        private static string FindMicrophone(string chosen)
        {
            List<AudioDevice> all = Microphones();
            if (chosen != "") return all.Find(device => device.Id == chosen)?.Id;
            foreach (Role role in new[] { Role.Communications, Role.Console })
            {
                try
                {
                    using var enumerator = new MMDeviceEnumerator();
                    using MMDevice standard = enumerator.GetDefaultAudioEndpoint(DataFlow.Capture, role);
                    string id = standard.ID;
                    if (all.Exists(device => device.Id == id)) return id;
                }
                catch (System.Runtime.InteropServices.COMException) { }
            }
            // The cable itself may be the standard microphone.
            return all.FirstOrDefault()?.Id;
        }

        private static string FindCable(string chosen)
        {
            List<AudioDevice> all = Cables();
            return chosen != "" ? all.Find(device => device.Id == chosen)?.Id : all.FirstOrDefault()?.Id;
        }

        /// <summary>Opens, reopens and closes the devices to match the options.</summary>
        private void Maintain()
        {
            // The next tick looks again when one is still busy.
            if (!Monitor.TryEnter(deviceGate, 1500)) return;
            string before = Problem;
            bool wasRunning = running;
            try
            {
                VoiceMixOptions wanted = options;
                if (disposed || !wanted.Enabled)
                {
                    CloseCapture();
                    CloseOutput();
                    Problem = null;
                    return;
                }

                string cable = FindCable(wanted.Cable);
                if (output != null && (outputLost || cable != openCable)) CloseOutput();
                string outputProblem = null;
                if (cable == null) outputProblem = "The virtual microphone was not found.";
                else if (output == null) outputProblem = Try(() => OpenOutput(cable), CloseOutput, "The virtual microphone could not be opened");

                // Without a cable nobody hears the microphone, so leave it closed.
                string microphone = wanted.Voice && output != null ? FindMicrophone(wanted.Microphone) : null;
                if (capture != null && (captureLost || microphone != openMicrophone)) CloseCapture();
                string captureProblem = null;
                if (wanted.Voice && output != null)
                {
                    if (microphone == null) captureProblem = "Your microphone was not found, so teammates cannot hear your voice.";
                    else if (capture == null) captureProblem = Try(() => OpenCapture(microphone), CloseCapture, "Your microphone could not be opened");
                }
                Problem = outputProblem ?? captureProblem;
            }
            finally
            {
                Monitor.Exit(deviceGate);
                if (Problem != before || running != wasRunning) Changed?.Invoke();
            }
        }

        private string Try(Action open, Action close, string problem)
        {
            try
            {
                open();
                return null;
            }
            catch (Exception ex)
            {
                // It is tried again every two seconds. Log only the first time.
                string text = ex is UnauthorizedAccessException || ex.HResult == unchecked((int)0x80070005)
                    ? problem + ". Allow desktop apps to use it in the Windows privacy settings."
                    : problem + ". Another program may be using it alone.";
                if (Problem != text) Logger.LogError(problem, ex);
                close();
                return text;
            }
        }

        private void OpenOutput(string id)
        {
            using var enumerator = new MMDeviceEnumerator();
            outputLost = false;
            voice.Clear();
            music.Clear();
            output = new WasapiOut(enumerator.GetDevice(id), AudioClientShareMode.Shared, true, 40);
            WasapiOut current = output;
            output.PlaybackStopped += (_, e) =>
            {
                if (output != current) return;
                if (e.Exception != null) Logger.LogError("Virtual microphone stopped, trying again", e.Exception);
                outputLost = true;
            };
            output.Init(new Mix(this));
            output.Play();
            openCable = id;
            running = true;
        }

        private void OpenCapture(string id)
        {
            using var enumerator = new MMDeviceEnumerator();
            captureLost = false;
            // Windows converts whatever the microphone delivers.
            capture = new WasapiCapture(enumerator.GetDevice(id), true, 30) { WaveFormat = Format };
            WasapiCapture current = capture;
            var samples = new float[Format.SampleRate * 2];
            capture.DataAvailable += (_, e) =>
            {
                int count = Math.Min(e.BytesRecorded / 4, samples.Length);
                Buffer.BlockCopy(e.Buffer, 0, samples, 0, count * 4);
                float peak = 0;
                for (int i = 0; i < count; i++) peak = Math.Max(peak, Math.Abs(samples[i]));
                voiceLevel = Math.Min(1, Math.Max(peak, voiceLevel * 0.93f));
                voice.Write(samples, 0, count);
            };
            capture.RecordingStopped += (_, e) =>
            {
                if (capture != current) return;
                if (e.Exception != null) Logger.LogError("Microphone stopped, trying again", e.Exception);
                captureLost = true;
            };
            capture.StartRecording();
            openMicrophone = id;
        }

        private void CloseCapture()
        {
            WasapiCapture old = capture;
            capture = null;
            openMicrophone = null;
            voiceLevel = 0;
            voice.Clear();
            try { old?.Dispose(); } catch (Exception ex) { Logger.LogError("Microphone could not be closed", ex); }
        }

        private void CloseOutput()
        {
            WasapiOut old = output;
            output = null;
            openCable = null;
            running = false;
            try { old?.Dispose(); } catch (Exception ex) { Logger.LogError("Virtual microphone could not be closed", ex); }
        }

        public void Dispose()
        {
            timer.Dispose();
            lock (deviceGate)
            {
                disposed = true;
                CloseCapture();
                CloseOutput();
            }
        }

        /// <summary>Adds everything together.</summary>
        private sealed class Mix : ISampleProvider
        {
            private readonly VoiceMix owner;
            private float[] part = Array.Empty<float>();
            private float voiceGain, musicGain;

            public Mix(VoiceMix owner) => this.owner = owner;

            public WaveFormat WaveFormat => Format;

            public int Read(float[] buffer, int offset, int count)
            {
                VoiceMixOptions options = owner.options;
                if (part.Length < count) part = new float[count];
                // Not Array.Clear: NAudio passes bytes disguised as floats, and it would clear only a quarter.
                for (int n = offset; n < offset + count; n++) buffer[n] = 0;
                Array.Clear(part, 0, count);

                owner.voice.Read(part, count);
                voiceGain = Add(part, buffer, offset, count, voiceGain, options.Voice ? options.VoiceVolume / 100f : 0);

                Array.Clear(part, 0, count);
                owner.music.Read(part, count);
                musicGain = Add(part, buffer, offset, count, musicGain, options.MusicVolume / 100f);
                for (int i = offset; i < offset + count; i++) buffer[i] = Limit(buffer[i]);
                return count;
            }

            /// <summary>Glides to a changed volume, which avoids clicks. Returns the volume it reached.</summary>
            private static float Add(float[] source, float[] target, int offset, int count, float gain, float wanted)
            {
                for (int i = 0; i + 1 < count; i += 2)
                {
                    gain += (wanted - gain) * 0.001f;
                    target[offset + i] += source[i] * gain;
                    target[offset + i + 1] += source[i + 1] * gain;
                }
                return gain;
            }

            /// <summary>Bends loud peaks instead of cutting them off, so a shout over music does not crackle.</summary>
            private static float Limit(float value)
            {
                const float knee = 0.8f;
                float size = Math.Abs(value);
                return size <= knee ? value : MathF.CopySign(knee + (1 - knee) * MathF.Tanh((size - knee) / (1 - knee)), value);
            }
        }

        /// <summary>
        /// Connects two devices whose clocks differ a little. It collects some audio before it starts,
        /// and skips ahead when it falls behind.
        /// </summary>
        public sealed class AudioBuffer
        {
            private readonly float[] data = new float[Format.SampleRate * 2];
            private readonly int cushion, maximum;
            private int start, length;
            private bool flowing;

            public AudioBuffer(int cushionMs, int maximumMs)
            {
                cushion = Format.SampleRate / 1000 * 2 * cushionMs;
                maximum = Format.SampleRate / 1000 * 2 * maximumMs;
            }

            public void Write(float[] samples, int offset, int count)
            {
                lock (data)
                {
                    if (count > maximum)
                    {
                        offset += count - maximum;
                        count = maximum;
                    }
                    if (length + count > maximum)
                    {
                        int skip = Math.Min(length, length + count - Math.Max(cushion, count));
                        start = (start + skip) % data.Length;
                        length -= skip;
                    }
                    for (int i = 0; i < count; i++) data[(start + length + i) % data.Length] = samples[offset + i];
                    length += count;
                }
            }

            /// <summary>Fills the start of the target and leaves the rest as it is.</summary>
            public int Read(float[] target, int count)
            {
                lock (data)
                {
                    if (!flowing && length < cushion) return 0;
                    int read = Math.Min(count, length);
                    for (int i = 0; i < read; i++) target[i] = data[(start + i) % data.Length];
                    start = (start + read) % data.Length;
                    length -= read;
                    flowing = read == count;
                    return read;
                }
            }

            public void Clear()
            {
                lock (data)
                {
                    start = length = 0;
                    flowing = false;
                }
            }
        }
    }
}
