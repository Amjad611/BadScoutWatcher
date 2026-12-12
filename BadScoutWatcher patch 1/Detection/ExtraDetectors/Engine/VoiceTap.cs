using System;
using System.Collections.Concurrent;
using UnityEngine;

namespace BadScoutWatcher.Detectors
{
    /// <summary>Monotonic clock shared by every extra detector (thread-safe, so the audio thread can read it).</summary>
    internal static class WatchClock
    {
        private static readonly double Frequency = System.Diagnostics.Stopwatch.Frequency;
        public static double Now => System.Diagnostics.Stopwatch.GetTimestamp() / Frequency;
    }

    /// <summary>
    /// Listens to one remote player's voice AudioSource. It sits on the same GameObject as PEAK's own
    /// CharacterVoiceHandler, so Unity hands it the same audio blocks. The audio thread only converts blocks
    /// to loudness values and queues them; the main thread runs the detectors.
    /// </summary>
    public sealed class VoiceTap : MonoBehaviour
    {
        private const int MaxQueuedBlocks = 4000;

        internal readonly ConcurrentQueue<VoiceBlock> Blocks = new ConcurrentQueue<VoiceBlock>();
        internal volatile bool Active;
        private int sampleRate = 48000;
        private double lastEnd;

        private void Awake()
        {
            sampleRate = AudioSettings.outputSampleRate;
            if (sampleRate <= 0) sampleRate = 48000;
        }

        // Runs on Unity's audio thread: no Unity API calls and no logging here.
        private void OnAudioFilterRead(float[] data, int channels)
        {
            if (!Active || data == null || channels <= 0 || Blocks.Count > MaxQueuedBlocks) return;
            try
            {
                double end = WatchClock.Now;
                double duration = (double)(data.Length / channels) / sampleRate;
                double start = Math.Max(end - duration, lastEnd);
                lastEnd = end;
                foreach (VoiceBlock block in VoiceAnalysis.ToBlocks(data, channels, sampleRate, start))
                    Blocks.Enqueue(block);
            }
            catch { }
        }
    }
}
