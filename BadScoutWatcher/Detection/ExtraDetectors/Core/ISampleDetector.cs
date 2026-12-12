namespace BadScoutWatcher.Detectors
{
    public interface ISampleDetector
    {
        string Id { get; }

        Hit? Observe(Sample s);

        void Reset();
    }
}
