using System.Collections.Generic;

namespace BadScoutWatcher.Detectors
{
    public sealed class StatusPeerDetector
    {
        private const float PeerRise = 0.02f;
        private const float TargetMaxRise = 0.001f;
        private const int MinPeers = 2;
        private const int WindowsNeeded = 6;
        private readonly float _weight;
        private readonly Dictionary<string, int> _streak = new Dictionary<string, int>();

        public StatusPeerDetector(float weight = 0.4f)
        {
            _weight = weight;
        }

        public Hit? Observe(double time, string status, float targetRise, float targetValue, IList<float> peerRises, bool exempt)
        {
            int num = 0;
            foreach (float peerRise in peerRises)
            {
                if (peerRise >= 0.02f)
                {
                    num++;
                }
            }
            // Their status just went DOWN: something took it away (Cure-All, Scout's Tenacity, a Heat Pack tick ...). That is not immunity.
            if (targetRise < -0.0005f) { _streak[status] = 0; return null; }
            if (exempt || num < 2 || !(targetRise <= 0.001f) || !(targetValue <= 0.0001f))
            {
                _streak[status] = 0;
                return null;
            }
            int value;
            int num2 = (_streak.TryGetValue(status, out value) ? value : 0) + 1;
            if (num2 < 6)
            {
                _streak[status] = num2;
                return null;
            }
            _streak[status] = 0;
            string arg = ((status == "Hot") ? "overheating" : "freezing");
            return new Hit("ColdHeat", _weight, $"{status.ToLowerInvariant()} never rose while {num} scouts nearby were {arg}", $"status={status} target_rise={targetRise:0.000} rising_peers={num}", time);
        }

        public void Reset()
        {
            _streak.Clear();
        }
    }
}
