using System;
using System.Collections.Generic;

namespace BadScoutWatcher.Detectors
{
    public sealed class ReplayDetector : IVoiceDetector
    {
        private sealed class Print
        {
            public float[]? Shape;
            public double Seconds;
            public int Plays;
        }

        private const int Points = 64;
        private const double SilenceGap = 0.3;
        private readonly double _minSeconds;
        private readonly double _maxSeconds;
        private readonly float _minCorr;
        private readonly float _lengthTolerance;
        private readonly float _weight;
        private readonly int _historySize;
        private readonly List<Print> _history = new List<Print>();
        private readonly List<float> _run = new List<float>();
        private double _lastBlock = double.NaN;
        private int _quiet;
        public string Id => "Replay";

        public ReplayDetector(double minSeconds = 1.5, double maxSeconds = 10.0, float minCorr = 0.95f, float lengthTolerance = 0.05f, int historySize = 20, float weight = 0.5f)
        {
            _minSeconds = minSeconds;
            _maxSeconds = maxSeconds;
            _minCorr = minCorr;
            _lengthTolerance = lengthTolerance;
            _historySize = historySize;
            _weight = weight;
        }

        public Hit? Observe(VoiceBlock b)
        {
            Hit? hit = null;
            if (_run.Count > 0 && b.Time - _lastBlock > 0.3)
            {
                hit = Close(_lastBlock);
            }
            _lastBlock = b.Time;
            if (b.Active)
            {
                _run.Add(b.Db);
                _quiet = 0;
            }
            else if (_run.Count > 0)
            {
                _run.Add(b.Db);
                _quiet++;
                if ((double)_quiet * 0.02 >= 0.3)
                {
                    hit = Close(b.Time) ?? hit;
                }
            }
            return hit;
        }

        public Hit? Tick(double now)
        {
            if (_run.Count <= 0 || !(now - _lastBlock > 0.3))
            {
                return null;
            }
            return Close(now);
        }

        private Hit? Close(double time)
        {
            int val = _run.Count - _quiet;
            List<float> range = _run.GetRange(0, Math.Max(0, val));
            _run.Clear();
            _quiet = 0;
            double num = (double)range.Count * 0.02;
            if (num < _minSeconds || num > _maxSeconds)
            {
                return null;
            }
            float[]? array = Shape(range);
            if (array == null)
            {
                return null;
            }
            foreach (Print item in _history)
            {
                if (!(Math.Abs(item.Seconds - num) > (double)_lengthTolerance * Math.Max(item.Seconds, num)))
                {
                    float num2 = Correlation(item.Shape!, array);
                    if (!(num2 < _minCorr))
                    {
                        item.Plays++;
                        return new Hit(Id, _weight, $"played the same {num:0.0} s clip again ({item.Plays}x)", $"corr={num2:0.000} seconds={num:0.00}", time);
                    }
                }
            }
            _history.Add(new Print
            {
                Shape = array,
                Seconds = num,
                Plays = 1
            });
            if (_history.Count > _historySize)
            {
                _history.RemoveAt(0);
            }
            return null;
        }

        private static float[]? Shape(List<float> values)
        {
            float[] array = new float[64];
            for (int i = 0; i < 64; i++)
            {
                double num = (double)(i * (values.Count - 1)) / 63.0;
                int num2 = (int)num;
                int index = Math.Min(num2 + 1, values.Count - 1);
                array[i] = (float)((double)values[num2] + (double)(values[index] - values[num2]) * (num - (double)num2));
            }
            double num3 = 0.0;
            float[] array2 = array;
            foreach (float num4 in array2)
            {
                num3 += (double)num4;
            }
            num3 /= 64.0;
            double num5 = 0.0;
            array2 = array;
            foreach (float num6 in array2)
            {
                num5 += ((double)num6 - num3) * ((double)num6 - num3);
            }
            double num7 = Math.Sqrt(num5 / 64.0);
            if (num7 < 1.0)
            {
                return null;
            }
            for (int k = 0; k < 64; k++)
            {
                array[k] = (float)(((double)array[k] - num3) / num7);
            }
            return array;
        }

        private static float Correlation(float[] a, float[] b)
        {
            double num = 0.0;
            for (int i = 0; i < 64; i++)
            {
                num += (double)(a[i] * b[i]);
            }
            return (float)(num / 64.0);
        }
    }
}
