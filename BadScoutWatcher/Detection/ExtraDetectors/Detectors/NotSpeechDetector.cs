using System.Collections.Generic;

namespace BadScoutWatcher.Detectors
{
    public sealed class NotSpeechDetector : IVoiceDetector
    {
        private readonly double _window;
        private readonly float _minActive;
        private readonly float _maxDepth;
        private readonly float _weight;
        private readonly Queue<VoiceBlock> _blocks = new Queue<VoiceBlock>();
        private double _since = double.NaN;
        public string Id => "NotSpeech";

        public NotSpeechDetector(double windowSeconds = 8.0, float minActive = 0.8f, float maxDepthDb = 10f, float weight = 0.3f)
        {
            _window = windowSeconds;
            _minActive = minActive;
            _maxDepth = maxDepthDb;
            _weight = weight;
        }

        public Hit? Observe(VoiceBlock b)
        {
            if (double.IsNaN(_since))
            {
                _since = b.Time;
            }
            _blocks.Enqueue(b);
            while (_blocks.Count > 0 && _blocks.Peek().Time < b.Time - _window)
            {
                _blocks.Dequeue();
            }
            if (b.Time - _since < _window - 1E-09)
            {
                return null;
            }
            List<float> list = new List<float>(_blocks.Count);
            int num = 0;
            foreach (VoiceBlock block in _blocks)
            {
                list.Add(block.Db);
                if (block.Active)
                {
                    num++;
                }
            }
            if ((double)num * 0.02 < (double)_minActive * _window)
            {
                return null;
            }
            list.Sort();
            float num2 = list[(int)((double)list.Count * 0.9) - 1] - list[(int)((double)list.Count * 0.1)];
            if (num2 >= _maxDepth)
            {
                return null;
            }
            _blocks.Clear();
            _since = b.Time;
            return new Hit(Id, _weight, $"{_window:0} s of audio with no speech rhythm", $"depth={num2:0.0}dB", b.Time);
        }

        public Hit? Tick(double now)
        {
            return null;
        }
    }
}
