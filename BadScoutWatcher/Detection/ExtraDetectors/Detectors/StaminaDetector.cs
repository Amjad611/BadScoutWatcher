namespace BadScoutWatcher.Detectors
{
    public sealed class StaminaDetector : ISampleDetector
    {
        private readonly float _window;
        private readonly float _minDrop;
        private readonly float _weight;
        private double _start = double.NaN;
        private double _last = double.NaN;
        private float _startStamina;
        public string Id => "Stamina";

        public StaminaDetector(float windowSeconds = 15f, float minDrop = 0.05f, float weight = 0.5f)
        {
            _window = windowSeconds;
            _minDrop = minDrop;
            _weight = weight;
        }

        public Hit? Observe(Sample s)
        {
            bool flag = !double.IsNaN(_last) && s.Time - _last > 1.0;
            _last = s.Time;
            if (s.DownOrCarried || ((!s.Sprinting || !s.Grounded || !(s.HorizontalSpeed > 2f)) && !s.Climbing && !s.Rope) || s.ExtraStamina > 0.001f || s.StaminaBuffed || flag)
            {
                _start = double.NaN;
                return null;
            }
            if (double.IsNaN(_start) || s.Stamina < _startStamina - _minDrop)
            {
                _start = s.Time;
                _startStamina = s.Stamina;
                return null;
            }
            if (s.Time - _start < (double)_window)
            {
                return null;
            }
            Hit result = new Hit(Id, _weight, $"stamina never dropped during {_window:0} s of sprinting or climbing", $"start={_startStamina:0.00} end={s.Stamina:0.00} max={s.MaxStamina:0.00}", s.Time);
            _start = s.Time;
            _startStamina = s.Stamina;
            return result;
        }

        public void Reset()
        {
            _start = double.NaN;
            _last = double.NaN;
        }
    }
}
