namespace BadScoutWatcher.Detectors
{
    public sealed class HungerDetector : ISampleDetector
    {
        private readonly float _window;
        private readonly float _minRise;
        private readonly float _weight;
        private double _start = double.NaN;
        private float _min;
        public string Id => "Hunger";

        public HungerDetector(float windowSeconds = 480f, float minRise = 0.005f, float weight = 0.5f)
        {
            _window = windowSeconds;
            _minRise = minRise;
            _weight = weight;
        }

        public Hit? Observe(Sample s)
        {
            if (!s.InRun || s.DownOrCarried || s.HungerBlocked)
            {
                _start = double.NaN;
                return null;
            }
            if (double.IsNaN(_start) || s.Hunger > _min + _minRise)
            {
                _start = s.Time;
                _min = s.Hunger;
                return null;
            }
            if (s.Hunger < _min)
            {
                _min = s.Hunger;
            }
            if (s.Time - _start < (double)_window)
            {
                return null;
            }
            Hit result = new Hit(Id, _weight, $"hunger didn't rise for {_window / 60f:0} min", $"hunger={s.Hunger:0.000}", s.Time);
            _start = s.Time;
            _min = s.Hunger;
            return result;
        }

        public void Reset()
        {
            _start = double.NaN;
        }
    }
}
