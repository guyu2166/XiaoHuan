using System;

namespace DotWake
{
    // Only a short history of raw levels. No PCM data is retained by the UI.
    internal sealed class InputMeter
    {
        readonly int[] levels = new int[71];
        int samples;

        internal void Push(int level)
        {
            lock (levels)
            {
                Array.Copy(levels, 1, levels, 0, levels.Length - 1);
                levels[levels.Length - 1] = Math.Max(0, Math.Min(100, level));
                if (samples < levels.Length) samples++;
            }
        }
        internal void Reset()
        {
            lock (levels) { Array.Clear(levels, 0, levels.Length); samples = 0; }
        }
        internal void CopyTo(int[] targets)
        {
            lock (levels) levels.CopyTo(targets, 0);
        }
        internal void RestartCheck()
        {
            lock (levels) samples = 0;
        }
        internal string Diagnose()
        {
            // Give the streaming decoder time to finish a word before suggesting changes.
            lock (levels)
            {
                if (samples < 45) return null;
                int audible = 0, strong = 0;
                for (int i = levels.Length - samples; i < levels.Length; i++)
                {
                    if (levels[i] > 0) audible++;
                    if (levels[i] >= 25) strong++;
                }
                if (audible < 3) return "几乎无输入，请检查静音或切换麦克风。";
                if (strong < 3) return "输入偏轻，请靠近麦克风或检查输入音量。";
                return "收到声音，未匹配口令。请完整说一遍或校准读音。";
            }
        }
    }
}
