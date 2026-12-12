using System;
using System.Collections.Generic;

namespace BadScoutWatcher.Detectors
{
    public static class VoiceAnalysis
    {
        public const double BlockSeconds = 0.02;
        private const float ClipLevel = 0.98f;

        public static List<VoiceBlock> ToBlocks(float[] samples, int channels, int sampleRate, double startTime)
        {
            List<VoiceBlock> list = new List<VoiceBlock>();
            if (samples == null || channels <= 0 || sampleRate <= 0)
            {
                return list;
            }
            int num = samples.Length / channels;
            int num2 = Math.Max(1, (int)Math.Round((double)sampleRate * 0.02));
            int num3 = 0;
            int num4 = 0;
            while (num3 < num)
            {
                int num5 = Math.Min(num, num3 + num2);
                if (num5 - num3 < num2 / 2)
                {
                    break;
                }
                double num6 = 0.0;
                int num7 = 0;
                for (int i = num3; i < num5; i++)
                {
                    float num8 = 0f;
                    bool flag = false;
                    for (int j = 0; j < channels; j++)
                    {
                        float num9 = samples[i * channels + j];
                        num8 += num9;
                        if (num9 >= 0.98f || num9 <= -0.98f)
                        {
                            flag = true;
                        }
                    }
                    num8 /= (float)channels;
                    num6 += (double)(num8 * num8);
                    if (flag)
                    {
                        num7++;
                    }
                }
                int num10 = num5 - num3;
                list.Add(new VoiceBlock
                {
                    Time = startTime + (double)num4 * 0.02,
                    Db = ToDb((float)Math.Sqrt(num6 / (double)num10)),
                    ClipFraction = (float)num7 / (float)num10
                });
                num3 += num2;
                num4++;
            }
            return list;
        }

        public static float ToDb(float rms)
        {
            if (!(rms <= 1E-06f))
            {
                return 20f * (float)Math.Log10(rms);
            }
            return -120f;
        }
    }
}
