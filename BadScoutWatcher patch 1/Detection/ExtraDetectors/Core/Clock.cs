namespace BadScoutWatcher.Detectors
{
    public static class Clock
    {
        public static double Step(ref double last, double now, double maxDt = 0.5)
        {
            double num = last;
            last = now;
            if (double.IsNaN(num))
            {
                return 0.0;
            }
            double num2 = now - num;
            if (!(num2 < 0.0) && !(num2 > maxDt))
            {
                return num2;
            }
            return 0.0;
        }
    }
}
