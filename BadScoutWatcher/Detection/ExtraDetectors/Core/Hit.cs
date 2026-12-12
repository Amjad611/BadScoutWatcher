namespace BadScoutWatcher.Detectors
{
    public sealed class Hit
    {
        public string Detector;
        public float Weight;
        public string Reason;
        public string Raw;
        public double Time;
        public bool Proof;

        public Hit(string detector, float weight, string reason, string raw, double time, bool proof = false)
        {
            Detector = detector;
            Weight = weight;
            Reason = reason;
            Raw = raw;
            Time = time;
            Proof = proof;
        }
    }
}
