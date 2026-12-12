using System;
using System.Collections.Generic;

namespace BadScoutWatcher.Detectors
{
    public sealed class EarrapeDetector : IVoiceDetector
    {
        private readonly int _minBlocks;
        private readonly float _minSeconds;
        private readonly float _weight;
        private readonly double _window;
        private readonly Queue<double> _loud = new Queue<double>();
        public string Id => "Earrape";

        public EarrapeDetector(float minLoudSeconds = 2f, double windowSeconds = 3.0, float weight = 0.3f)
        {
            _minSeconds = minLoudSeconds;
            _minBlocks = (int)Math.Round((double)minLoudSeconds / 0.02);
            _window = windowSeconds;
            _weight = weight;
        }

        public Hit? Observe(VoiceBlock b)
        {
            if (b.ClipFraction >= 0.02f || b.Db >= -3f)
            {
                _loud.Enqueue(b.Time);
            }
            while (_loud.Count > 0 && b.Time - _loud.Peek() > _window)
            {
                _loud.Dequeue();
            }
            if (_loud.Count < _minBlocks)
            {
                return null;
            }
            _loud.Clear();
            return new Hit(Id, _weight, $"blasted clipping-loud audio for {_minSeconds:0} s", $"db={b.Db:0.0} clip={b.ClipFraction:0.00}", b.Time);
        }

        public Hit? Tick(double now)
        {
            return null;
        }
    }
}
