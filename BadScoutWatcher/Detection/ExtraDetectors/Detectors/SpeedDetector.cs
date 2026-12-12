namespace BadScoutWatcher.Detectors
{
    public sealed class SpeedDetector : ISampleDetector
    {
        private readonly float _maxSpeed;
        private readonly float _minSeconds;
        private readonly float _weight;
        private double _last = double.NaN;
        private double _over;
        public string Id => "Speed";

        public SpeedDetector(float maxSpeed = 12f, float minSeconds = 1f, float weight = 0.3f)
        {
            _maxSpeed = maxSpeed;
            _minSeconds = minSeconds;
            _weight = weight;
        }

        public Hit? Observe(Sample s)
        {
            double num = Clock.Step(ref _last, s.Time);
            if (!s.Grounded || s.DownOrCarried || s.SpeedBuffed)
            {
                _over = 0.0;
                return null;
            }
            float horizontalSpeed = s.HorizontalSpeed;
            if (horizontalSpeed <= _maxSpeed)
            {
                _over = 0.0;
                return null;
            }
            _over += num;
            if (_over < (double)_minSeconds)
            {
                return null;
            }
            _over = 0.0;
            return new Hit(Id, _weight, $"ran {horizontalSpeed:0} m/s on the ground", $"speed={horizontalSpeed:0.0} limit={_maxSpeed:0.0}", s.Time);
        }

        public void Reset()
        {
            _last = double.NaN;
            _over = 0.0;
        }
    }
}
