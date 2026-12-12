using System;
using System.Collections.Generic;

namespace BadScoutWatcher.Detectors
{
    public sealed class FlingDetector : ISampleDetector
    {
        private readonly float _minDistance;
        private readonly float _maxGap;
        private readonly float _weight;
        private readonly int _reversals;
        private readonly double _window;
        private readonly double _cooldown;
        private readonly Queue<double> _times = new Queue<double>();
        private bool _has;
        private bool _hasDir;
        private float _x;
        private float _y;
        private float _z;
        private float _dx;
        private float _dy;
        private float _dz;
        private double _quietUntil = double.NegativeInfinity;
        public string Id => "Fling";

        public FlingDetector(float minDistance = 25f, float maxGap = 0.5f, int reversals = 8, double windowSeconds = 2.0, double cooldownSeconds = 10.0, float weight = 0.6f)
        {
            _minDistance = minDistance;
            _maxGap = maxGap;
            _reversals = reversals;
            _window = windowSeconds;
            _cooldown = cooldownSeconds;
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
                _hasDir = false;
                return null;
            }
            float num4 = (float)Math.Sqrt(num * num + num2 * num2 + num3 * num3);
            if (num4 <= _minDistance)
            {
                return null;
            }
            bool num5 = _hasDir && num * _dx + num2 * _dy + num3 * _dz < 0f;
            _dx = num;
            _dy = num2;
            _dz = num3;
            _hasDir = true;
            if (!num5 || s.Time < _quietUntil)
            {
                return null;
            }
            _times.Enqueue(s.Time);
            while (_times.Count > 0 && s.Time - _times.Peek() > _window)
            {
                _times.Dequeue();
            }
            if (_times.Count < _reversals)
            {
                return null;
            }
            double num6 = s.Time - _times.Peek();
            int count = _times.Count;
            _times.Clear();
            _quietUntil = s.Time + _cooldown;
            return new Hit(Id, _weight, $"jittered back and forth {num4:0} m, {count} times in {num6:0.0} s (fling cheat)", $"distance={num4:0.0}m reversals={count} span={num6:0.00}s gap={s.PacketGap:0.00}s", s.Time);
        }

        public void Reset()
        {
            _has = false;
            _hasDir = false;
            _times.Clear();
        }
    }
}
