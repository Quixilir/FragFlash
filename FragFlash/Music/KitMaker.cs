using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NAudio.MediaFoundation;
using NAudio.Wave;

namespace FragFlash
{
    /// <summary>
    /// Turns one song into a whole kit. It measures how loud every moment of the song is, then gives
    /// the drop to the MVP, calm parts to freeze time, and so on. The song is not cut up: each event
    /// only remembers which part to play, so everything can be adjusted afterwards.
    /// </summary>
    public static class KitMaker
    {
        /// <summary>Measurements per second.</summary>
        public const int Rate = 10;

        public static void Fill(MusicKit kit, string song)
        {
            string name = KitStore.AddFile(kit, song);
            Dictionary<MusicEvent, (double Start, double Length)> parts = Choose(Measure(kit.PathOf(new Track { File = name })));
            foreach (var part in parts)
            {
                List<Track> tracks = kit.For(part.Key);
                tracks.Clear();
                tracks.Add(new Track { File = name, Start = part.Value.Start, Length = part.Value.Length });
            }
        }

        /// <summary>Average loudness (RMS) of every tenth of a second.</summary>
        public static float[] Measure(string path, bool wholeSong = true)
        {
            using WaveStream reader = MusicPlayer.OpenAudio(path);
            if (reader.TotalTime.TotalMinutes > 30) throw new InvalidDataException("This file is longer than 30 minutes. Choose a single song.");
            ISampleProvider samples = reader as ISampleProvider ?? reader.ToSampleProvider();
            var buffer = new float[samples.WaveFormat.SampleRate / Rate * samples.WaveFormat.Channels];
            var levels = new List<float>();
            int filled = 0, read;
            while ((read = samples.Read(buffer, filled, buffer.Length - filled)) > 0)
            {
                filled += read;
                if (filled < buffer.Length) continue;
                levels.Add(MathF.Sqrt(buffer.Sum(sample => sample * sample) / filled));
                filled = 0;
            }
            if (!wholeSong && filled > 0) levels.Add(MathF.Sqrt(buffer.Take(filled).Sum(sample => sample * sample) / filled));
            if (levels.Count == 0) throw new InvalidDataException("There is no sound in this file.");
            if (wholeSong && levels.Count < 5 * Rate) throw new InvalidDataException("This file is too short. Use a song of at least 5 seconds.");
            return levels.ToArray();
        }

        public static Dictionary<MusicEvent, (double Start, double Length)> Choose(float[] levels)
        {
            // Compare with the loud parts of this song, not with one single peak.
            float loud = Math.Max(0.0001f, levels.OrderBy(level => level).ElementAt(levels.Length * 95 / 100));
            double[] sums = new double[levels.Length + 1];
            for (int i = 0; i < levels.Length; i++) sums[i + 1] = sums[i] + Math.Min(1.2, levels[i] / loud);
            double Average(int from, int to)
            {
                from = Math.Clamp(from, 0, levels.Length);
                to = Math.Clamp(to, from, levels.Length);
                return to == from ? 0 : (sums[to] - sums[from]) / (to - from);
            }

            // Ignore silence before and after the song.
            int first = Array.FindIndex(levels, level => level > loud * 0.05f);
            int last = Array.FindLastIndex(levels, level => level > loud * 0.05f) + 1;
            if (first < 0) (first, last) = (0, levels.Length);

            var result = new Dictionary<MusicEvent, (double, double)> { [MusicEvent.MainMenu] = (first / (double)Rate, 0) };
            var used = new List<(int From, int To)>();

            // energy: 1 looks for the loudest part, 0 for a quiet one. rise: how much a sudden drop counts.
            void Pick(MusicEvent musicEvent, int seconds, double energy, double rise)
            {
                int length = Math.Min(seconds * Rate, last - first);
                int best = first;
                double bestScore = double.MinValue;
                for (int start = first; start + length <= last; start++)
                {
                    // Compares every moment, so that half loud and half silent does not count as medium.
                    double score = 0;
                    for (int i = start; i < start + length; i++) score -= Math.Abs(sums[i + 1] - sums[i] - energy);
                    score /= length;
                    score += rise * Math.Max(0, Average(start, start + Rate) - Average(start - 2 * Rate, start));
                    int overlap = used.Sum(part => Math.Max(0, Math.Min(part.To, start + length) - Math.Max(part.From, start)));
                    score -= 0.6 * Math.Min(1, overlap / (double)length);
                    if (score <= bestScore) continue;
                    bestScore = score;
                    best = start;
                }
                used.Add((best, best + length));
                result[musicEvent] = (best / (double)Rate, length / (double)Rate);
            }

            // The most important events choose first.
            Pick(MusicEvent.Mvp, 10, 1.1, 1);
            Pick(MusicEvent.RoundStart, 8, 1, 0.8);
            Pick(MusicEvent.BombTenSeconds, 10, 1, 0.3);
            Pick(MusicEvent.RoundWon, 8, 1, 0.5);
            Pick(MusicEvent.FreezeTime, 20, 0.5, 0);
            Pick(MusicEvent.BombPlanted, 30, 0.8, 0.3);
            Pick(MusicEvent.RoundTenSeconds, 10, 0.9, 0.2);
            Pick(MusicEvent.RoundLost, 8, 0.35, 0);
            Pick(MusicEvent.PlayerDeath, 5, 0.25, 0);
            return result;
        }

        /// <summary>Rewrites downloaded audio as an MP3, which can be played from any point.</summary>
        public static void ConvertToMp3(string source, string target)
        {
            HideEditList(source);
            MediaFoundationApi.Startup();
            using var reader = new MediaFoundationReader(source);
            MediaFoundationEncoder.EncodeToMp3(reader, target, 192000);
        }

        /// <summary>
        /// Some YouTube files say in an "edit list" that they are zero seconds long, and Windows then
        /// plays nothing. This renames that list inside the file, so that it is ignored.
        /// </summary>
        public static void HideEditList(string path)
        {
            using var file = new FileStream(path, FileMode.Open, FileAccess.ReadWrite);
            var header = new byte[8];

            void Visit(long end)
            {
                while (file.Position + 8 <= end)
                {
                    long start = file.Position;
                    file.ReadExactly(header);
                    long size = System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(header);
                    string name = System.Text.Encoding.ASCII.GetString(header, 4, 4);
                    // The parts of interest come first and never use the special sizes 0 and 1.
                    if (size < 8 || start + size > end) return;
                    if (name is "moov" or "trak") Visit(start + size);
                    else if (name == "edts")
                    {
                        file.Position = start + 4;
                        file.Write("free"u8);
                    }
                    file.Position = start + size;
                    if (name == "moov") return;
                }
            }
            Visit(file.Length);
        }
    }
}
