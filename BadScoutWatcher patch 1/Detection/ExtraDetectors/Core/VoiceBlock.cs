namespace BadScoutWatcher.Detectors
{
    public struct VoiceBlock
    {
        public const float ActiveDb = -45f;
        public double Time;
        public float Db;
        public float ClipFraction;
        public bool Active => Db > -45f;
    }
}
