using System.Collections.Generic;

namespace BadScoutWatcher.Detectors
{
    public sealed class NonstopDetector : IVoiceDetector
    {
        private readonly double _window;
        private readonly float _minActive;
        private readonly float _weight;
        private readonly Queue<double> _active = new Queue<double>();
        private double _since = double.NaN;
        public string Id => "Nonstop";

        public NonstopDetector(double windowSeconds = 30.0, float minActive = 0.9f, float weight = 0.25f)
        {
            _window = windowSeconds;
            _minActive = minActive;
            _weight = weight;
        }

        public Hit? Observe(VoiceBlock b)
        {
            if (double.IsNaN(_since))
            {
                _since = b.Time;
            }
            if (b.Active)
            {
                _active.Enqueue(b.Time);
            }
            while (_active.Count > 0 && _active.Peek() < b.Time - _window)
            {
                _active.Dequeue();
            }
            if (b.Time - _since < _window - 1E-09)
            {
                return null;
            }
            double num = (double)_active.Count * 0.02;
            if (num < (double)_minActive * _window)
            {
                return null;
            }
            _active.Clear();
            _since = b.Time;
            return new Hit(Id, _weight, $"mic never paused for {_window:0} s", $"active={num:0.0}s", b.Time);
        }

        public Hit? Tick(double now)
        {
            return null;
        }
    }
}
