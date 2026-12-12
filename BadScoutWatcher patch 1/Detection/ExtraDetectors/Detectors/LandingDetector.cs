using System;

namespace BadScoutWatcher.Detectors
{
    public sealed class LandingDetector : ISampleDetector
    {
        private readonly float _minFall;
        private readonly float _minInjury;
        private readonly float _weight;
        private readonly double _settle;
        private bool _air;
        private bool _exempt;
        private bool _pending;
        private float _peakY;
        private float _injuryBefore;
        private float _fall;
        private float _lastSupportY = float.NaN;
        private double _landTime;
        public string Id => "Landing";

        public LandingDetector(float minFall = 30f, float minInjury = 0.05f, double settleSeconds = 1.5, float weight = 0.4f)
        {
            _minFall = minFall;
            _minInjury = minInjury;
            _settle = settleSeconds;
            _weight = weight;
        }

        public Hit? Observe(Sample s)
        {
            if (s.DownOrCarried)
            {
                Reset();
                return null;
            }
            if (_pending)
            {
                if (s.Injury >= _injuryBefore + _minInjury)
                {
                    _pending = false;
                }
                else if (s.Time - _landTime >= _settle)
                {
                    _pending = false;
                    return new Hit(Id, _weight, $"landed a {_fall:0} m fall unhurt", $"fall={_fall:0.0}m injury={s.Injury:0.00}", s.Time);
                }
            }
            if (s.Climbing || s.Rope || s.Hanging)
            {
                _air = false;
                _lastSupportY = s.Y;
                return null;
            }
            if (!s.Grounded)
            {
                if (!_air)
                {
                    _air = true;
                    _peakY = (float.IsNaN(_lastSupportY) ? s.Y : Math.Max(_lastSupportY, s.Y));
                    _injuryBefore = s.Injury;
                    _exempt = false;
                }
                if (s.Y > _peakY)
                {
                    _peakY = s.Y;
                }
                if (s.LandingExempt)
                {
                    _exempt = true;
                }
                return null;
            }
            _lastSupportY = s.Y;
            if (_air)
            {
                _air = false;
                float num = _peakY - s.Y;
                if (num >= _minFall && !_exempt && !_pending)
                {
                    _pending = true;
                    _landTime = s.Time;
                    _fall = num;
                }
            }
            return null;
        }

        public void Reset()
        {
            _air = false;
            _pending = false;
            _exempt = false;
            _lastSupportY = float.NaN;
        }
    }
}
