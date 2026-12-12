namespace BadScoutWatcher.Detectors
{
    public interface IVoiceDetector
    {
        string Id { get; }

        Hit? Observe(VoiceBlock b);

        Hit? Tick(double now);
    }
}
