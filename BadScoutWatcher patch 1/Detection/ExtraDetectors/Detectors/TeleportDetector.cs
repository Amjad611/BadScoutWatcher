using System;

namespace BadScoutWatcher.Detectors
{
    public sealed class TeleportDetector : ISampleDetector
    {
        private readonly float _minDistance;
        private readonly float _maxGap;
        private readonly float _weight;
        private bool _has;
        private float _x;
        private float _y;
        private float _z;
        private double _lastHit = double.NegativeInfinity;
        private int _since;
        public string Id => "Teleport";

        public TeleportDetector(float minDistance = 25f, float maxGap = 0.5f, float weight = 0.35f)
        {
            _minDistance = minDistance;
            _maxGap = maxGap;
            _weight = weight;
        }

        public Hit? Observe(Sample s)
        {
            bool has = _has;
            float num = s.X - _x;
            float num2 = s.Y - _y;
            float num3 = s.Z - _z;
            _x = s.X;
            _y = s.Y;
            _z = s.Z;
            _has = true;
            if (!has || s.Warping || s.DownOrCarried || s.AtCheckpoint || s.PacketGap > _maxGap)
            {
                return null;
            }
            float num4 = (float)Math.Sqrt(num * num + num2 * num2 + num3 * num3);
            if (num4 <= _minDistance)
            {
                return null;
            }
            if (s.Time - _lastHit < 1.0)
            {
                _since++;
                return null;
            }
            string arg = ((_since > 0) ? $" (+{_since} more since the last one)" : "");
            string raw = $"distance={num4:0.0}m gap={s.PacketGap:0.00}s" + ((_since > 0) ? $" unreported={_since}" : "");
            _lastHit = s.Time;
            _since = 0;
            return new Hit(Id, _weight, $"jumped {num4:0} m in one update{arg}", raw, s.Time);
        }

        public void Reset()
        {
            _has = false;
            _since = 0;
            _lastHit = double.NegativeInfinity;
        }
    }
}
