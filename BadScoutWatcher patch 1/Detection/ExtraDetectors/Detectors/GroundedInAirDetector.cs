namespace BadScoutWatcher.Detectors
{
    public sealed class GroundedInAirDetector : ISampleDetector
    {
        private readonly float _minFloor;
        private readonly float _weight;
        private readonly double _seconds;
        private readonly double _cooldown;
        private double _since = double.NaN;
        private double _quietUntil = double.NegativeInfinity;
        public string Id => "GroundedInAir";

        public GroundedInAirDetector(float minFloor = 2.5f, double seconds = 1.0, double cooldownSeconds = 10.0, float weight = 0.6f)
        {
            _minFloor = minFloor;
            _seconds = seconds;
            _cooldown = cooldownSeconds;
            _weight = weight;
        }

        public Hit? Observe(Sample s)
        {
            if (!s.Grounded || s.Climbing || s.Rope || s.Hanging || s.DownOrCarried || s.Warping || !(s.PacketGap <= 0.5f) || !(s.FloorBelow > _minFloor))
            {
                _since = double.NaN;
                return null;
            }
            if (double.IsNaN(_since))
            {
                _since = s.Time;
            }
            if (s.Time - _since < _seconds || s.Time < _quietUntil)
            {
                return null;
            }
            _quietUntil = s.Time + _cooldown;
            return new Hit(Id, _weight, $"walked or stood in mid-air: their game says they're on the ground, {s.FloorBelow:0} m up", $"floor_below={s.FloorBelow:0.0}m held={s.Time - _since:0.0}s", s.Time);
        }

        public void Reset()
        {
            _since = double.NaN;
            _quietUntil = double.NegativeInfinity;
        }
    }
}
