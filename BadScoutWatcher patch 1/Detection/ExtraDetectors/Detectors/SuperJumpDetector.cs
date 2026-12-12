namespace BadScoutWatcher.Detectors
{
    public sealed class SuperJumpDetector : ISampleDetector
    {
        private readonly float _minRise;
        private readonly float _weight;
        private bool _air;
        private bool _done;
        private bool _exempt;
        private bool _ownJump;
        private float _takeoffY;
        private float _peakY;
        private float _lastGroundY = float.NaN;
        public string Id => "SuperJump";

        public SuperJumpDetector(float minRise = 4f, float weight = 0.25f)
        {
            _minRise = minRise;
            _weight = weight;
        }

        public Hit? Observe(Sample s)
        {
            if (s.DownOrCarried || s.Warping || s.AtCheckpoint || s.PacketGap > 0.5f)
            {
                _air = false;
                _lastGroundY = float.NaN;
                return null;
            }
            if (s.Climbing || s.Rope || s.Hanging)
            {
                _air = false;
                _lastGroundY = float.NaN;
                return null;
            }
            if (s.Grounded)
            {
                _air = false;
                _lastGroundY = s.Y;
                return null;
            }
            if (!_air)
            {
                _air = true;
                _takeoffY = _lastGroundY;
                _peakY = s.Y;
                _exempt = false;
                _ownJump = false;
                _done = float.IsNaN(_lastGroundY);
            }
            if (s.Y > _peakY)
            {
                _peakY = s.Y;
            }
            if (s.JumpExempt)
            {
                _exempt = true;
            }
            if (s.OwnJump)
            {
                _ownJump = true;
            }
            if (_done || _exempt || s.VY >= 0f)
            {
                return null;
            }
            if (!_ownJump)
            {
                _done = true;
                return null;
            }
            _done = true;
            float num = _peakY - _takeoffY;
            if (num < _minRise)
            {
                return null;
            }
            return new Hit(Id, _weight, $"jumped {num:0} m high from flat ground", $"rise={num:0.0}m", s.Time);
        }

        public void Reset()
        {
            _air = false;
            _lastGroundY = float.NaN;
        }
    }
}
