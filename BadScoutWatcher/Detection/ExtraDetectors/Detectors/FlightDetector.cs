using System;

namespace BadScoutWatcher.Detectors
{
    public sealed class FlightDetector : ISampleDetector
    {
        private const float LaunchSpeed = 10f;
        private const double LaunchSeconds = 5.0;
        private readonly float _minSeconds;
        private readonly float _weight;
        private double _last = double.NaN;
        private double _airborne;
        private double _launchedUntil = double.NegativeInfinity;
        private int _reported;
        public string Id => "Flight";

        public FlightDetector(float minSeconds = 6f, float weight = 0.15f)
        {
            _minSeconds = minSeconds;
            _weight = weight;
        }

        public Hit? Observe(Sample s)
        {
            double num = Clock.Step(ref _last, s.Time);
            if (s.Grounded || s.Climbing || s.Rope || s.Hanging || s.DownOrCarried || s.FlightExempt)
            {
                _airborne = 0.0;
                _reported = 0;
                return null;
            }
            if (s.VY > 10f)
            {
                _launchedUntil = s.Time + 5.0;
            }
            if (s.VY >= -1f && s.Time > _launchedUntil)
            {
                _airborne += num;
            }
            if (_airborne < (double)_minSeconds)
            {
                return null;
            }
            int num2 = (int)Math.Floor(_airborne - (double)_minSeconds) + 1;
            if (num2 <= _reported)
            {
                return null;
            }
            _reported = num2;
            return new Hit(Id, _weight, $"airborne {Math.Floor(_airborne):0} s without falling", $"airborne={_airborne:0.0}s vy={s.VY:0.0}", s.Time);
        }

        public void Reset()
        {
            _last = double.NaN;
            _airborne = 0.0;
            _reported = 0;
            _launchedUntil = double.NegativeInfinity;
        }
    }
}
