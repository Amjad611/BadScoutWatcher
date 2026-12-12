using System;

namespace BadScoutWatcher.Detectors
{
    // A position far below the whole map, held for a couple of seconds, is a hidden (invisible) player: nobody can stand
    // there. Skipped when the game itself moved them there (a warp, a revive, a checkpoint): a cheater can teleport someone
    // else into the void, and that victim must not be flagged. The excuse lasts until they leave the void.
    public sealed class VoidPositionDetector : ISampleDetector
    {
        private const float BelowMap = -1000f;
        private const double HoldSeconds = 2.0;
        private double _since = double.NegativeInfinity;
        private bool _excused;
        private bool _reported;

        public string Id => DetectorIds.VoidPosition;

        public Hit? Observe(Sample s)
        {
            if (s.Y >= BelowMap)
            {
                Reset();
                return null;
            }
            if (s.AtCheckpoint || s.Warping || s.DownOrCarried) _excused = true;
            if (_excused || _reported) return null;
            if (double.IsNegativeInfinity(_since))
            {
                _since = s.Time;
                return null;
            }
            if (s.Time - _since < HoldSeconds) return null;
            _reported = true;
            return new Hit(Id, 0.6f, $"is {-s.Y:0} m below the map (position hidden in the void)", $"y={s.Y:0.0}", s.Time);
        }

        public void Reset()
        {
            _since = double.NegativeInfinity;
            _excused = false;
            _reported = false;
        }
    }
}
