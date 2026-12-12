namespace BadScoutWatcher.Detectors
{
    public sealed class NoclipDetector : ISampleDetector
    {
        private readonly float _minThickness;
        private readonly float _weight;
        public string Id => "Noclip";

        public NoclipDetector(float minThickness = 0.6f, float weight = 0.3f)
        {
            _minThickness = minThickness;
            _weight = weight;
        }

        public Hit? Observe(Sample s)
        {
            if (s.Warping || s.DownOrCarried || s.SolidThickness < _minThickness)
            {
                return null;
            }
            return new Hit(Id, _weight, $"moved through solid terrain ({s.SolidThickness:0.0} m)", $"solid={s.SolidThickness:0.00}m", s.Time);
        }

        public void Reset()
        {
        }
    }
}
