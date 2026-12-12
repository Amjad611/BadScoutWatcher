using System.Collections.Generic;

namespace BadScoutWatcher.Detectors
{
    public sealed class ForceSpamDetector
    {
        private readonly int _minCount;
        private readonly double _window;
        private readonly float _weight;
        private readonly Dictionary<int, Queue<double>> _bySender = new Dictionary<int, Queue<double>>();

        public ForceSpamDetector(int minCount = 5, double windowSeconds = 2.0, float weight = 0.5f)
        {
            _minCount = minCount;
            _window = windowSeconds;
            _weight = weight;
        }

        public Hit? Observe(in RpcFacts f)
        {
            if ((f.Method != "RPCA_AddForceToBodyPart" && f.Method != "RPCA_AddForceAtPosition") || !f.TargetIsCharacter || f.SenderActor == f.TargetOwnerActor || f.SenderIsHost || f.SenderHoldingRescueHook || f.TargetHeldByCreature)
            {
                return null;
            }
            if (!_bySender.TryGetValue(f.SenderActor, out var value))
            {
                value = new Queue<double>();
                _bySender[f.SenderActor] = value;
            }
            value.Enqueue(f.Time);
            while (value.Count > 0 && f.Time - value.Peek() > _window)
            {
                value.Dequeue();
            }
            if (value.Count < _minCount)
            {
                return null;
            }
            int count = value.Count;
            value.Clear();
            return new Hit("ForceSpam", _weight, $"shoved {f.TargetName} {count} times in {_window:0} s", $"count={count} window={_window:0.0}s", f.Time);
        }
    }
}
