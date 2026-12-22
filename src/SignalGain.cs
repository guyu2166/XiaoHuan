using System;

namespace DotWake
{
    // One envelope per capture stream. Call after measuring the input level.
    internal sealed class SignalGain
    {
        // At 80 ms per frame, a peak takes roughly 3.7 seconds to decay by half.
        // Fast attack prevents clipping, slow release avoids pumping between syllables.
        private double envelope = 0.001;

        internal void Apply(float[] frame)
        {
            double peak = 0;
            for (int i = 0; i < frame.Length; ++i)
                peak = Math.Max(peak, Math.Abs(frame[i]));

            envelope = Math.Max(peak, envelope * 0.985);
            float gain = (float)Math.Min(12.0, Math.Max(1.0, 0.08 / Math.Max(envelope, 0.001)));
            if (gain == 1f) return;
            for (int i = 0; i < frame.Length; ++i) frame[i] *= gain;
        }
    }
}
