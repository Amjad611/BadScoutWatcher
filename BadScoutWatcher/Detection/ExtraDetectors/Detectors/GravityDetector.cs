using System.Collections.Generic;

namespace BadScoutWatcher.Detectors
{
    public sealed class GravityDetector : ISampleDetector
    {
        private readonly double _minAir;
        private readonly double _step;
        private readonly double _hold;
        private readonly double _cooldown;
        private readonly float _minDecel;
        private readonly float _maxSink;
        private readonly float _weight;
        private readonly List<KeyValuePair<double, float>> _air = new List<KeyValuePair<double, float>>();
        private double _airStart = double.NaN;
        private double _defySince = double.NaN;
        private double _quietUntil = double.NegativeInfinity;
        public string Id => "DefyGravity";

        public GravityDetector(double minAir = 1.5, double step = 0.6, float minDecel = 0.5f, float maxSink = 2f, double hold = 0.6, double cooldownSeconds = 5.0, float weight = 0.5f)
        {
            _minAir = minAir;
            _step = step;
            _minDecel = minDecel;
            _maxSink = maxSink;
            _hold = hold;
            _cooldown = cooldownSeconds;
            _weight = weight;
        }

        public Hit? Observe(Sample s)
        {
            if (s.Grounded || s.Climbing || s.Rope || s.Hanging || s.DownOrCarried || s.Warping || s.FlightExempt || s.JumpExempt || s.AtCheckpoint || !(s.PacketGap <= 0.5f))
            {
                Reset();
                return null;
            }
            if (double.IsNaN(_airStart))
            {
                _airStart = s.Time;
            }
            _air.Add(new KeyValuePair<double, float>(s.Time, s.Y));
            while (_air.Count > 0 && _air[0].Key < s.Time - 3.0)
            {
                _air.RemoveAt(0);
            }
            double num = s.Time - _airStart;
            if (num < _minAir)
            {
                _defySince = double.NaN;
                return null;
            }
            float y = s.Y;
            float num2 = YAt(s.Time - _step);
            float num3 = YAt(s.Time - 2.0 * _step);
            float num4 = num2 - num3;
            float num5 = y - num2;
            if (!(num5 > 0f - _maxSink) || !(num5 - num4 > 0f - _minDecel))
            {
                _defySince = double.NaN;
                return null;
            }
            if (double.IsNaN(_defySince))
            {
                _defySince = s.Time;
            }
            if (s.Time - _defySince < _hold || s.Time < _quietUntil)
            {
                return null;
            }
            _quietUntil = s.Time + _cooldown;
            float num6 = num5 / (float)_step;
            string reason = ((num5 > 0.3f) ? $"kept rising in the air ({num6:0.0} m/s up, {num:0} s off the ground)" : ((num5 > -0.3f) ? $"floated in the air without falling ({num:0} s off the ground)" : $"sank through the air at a steady {0f - num6:0.0} m/s instead of falling"));
            return new Hit(Id, _weight, reason, $"rise1={num4:0.00}m rise2={num5:0.00}m step={_step:0.0}s in_air={num:0.0}s", s.Time);
        }

        private float YAt(double t)
        {
            float result = ((_air.Count > 0) ? _air[0].Value : 0f);
            foreach (KeyValuePair<double, float> item in _air)
            {
                if (item.Key > t)
                {
                    break;
                }
                result = item.Value;
            }
            return result;
        }

        public void Reset()
        {
            _air.Clear();
            _airStart = double.NaN;
            _defySince = double.NaN;
        }
    }
}
