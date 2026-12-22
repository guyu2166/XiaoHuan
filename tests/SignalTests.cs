using System;
using System.Globalization;
using System.IO;
using System.Speech.AudioFormat;
using System.Speech.Synthesis;

namespace DotWake
{
    internal static class SignalTests
    {
        private const int FrameSize = 1280;

        private static void Check(bool valid, string reason)
        {
            if (!valid) throw new InvalidOperationException(reason);
        }

        internal static void Run()
        {
            var gain = new SignalGain();
            var silence = new float[FrameSize];
            gain.Apply(silence);
            foreach (float sample in silence) Check(sample == 0f, "Silence must stay silent.");
            var weak = new[] { -0.001f, 0.002f };
            gain.Apply(weak);
            Check(Math.Abs(weak[0] + 0.012f) < 0.000001f && Math.Abs(weak[1] - 0.024f) < 0.000001f,
                  "Gain must preserve polarity and stop at 12x.");
            var loud = new[] { -0.98f, 0.015f };
            gain.Apply(loud);
            Check(loud[0] == -0.98f && loud[1] == 0.015f, "Strong input must pass unchanged.");
            var afterPeak = new[] { 0.001f };
            gain.Apply(afterPeak);
            Check(afterPeak[0] == 0.001f, "A short pause must not immediately raise gain.");
            for (int n = 0; n < 360; ++n) gain.Apply(silence);
            gain.Apply(afterPeak);
            Check(afterPeak[0] > 0.01f, "Gain did not recover after sustained silence.");

            // Synthesize in memory. Keep one stream and gain state across all
            // utterances, as the listener does in identification-only mode.
            gain = new SignalGain();
            using (var engine = WakeListener.CreateSpotter(0.80f))
            using (var stream = WakeListener.CreateStream(engine))
            using (var synth = new SpeechSynthesizer())
            {
                var culture = CultureInfo.GetCultureInfo("en-US");
                synth.SelectVoiceByHints(VoiceGender.Female, VoiceAge.Adult, 0, culture);
                for (int n = 0; n < 25; ++n)
                    Check(WakeListener.Detect(engine, stream, silence) == null, "Unexpected wake on silence.");

                foreach (string phrase in new[] { "Hey GPT", "Hey Codex", "Hey Dot", "Hey D" })
                {
                    float[] samples = QuietSpeech(synth, culture, phrase);
                    var frame = new float[FrameSize];
                    int matches = 0;
                    for (int pos = 0; pos < samples.Length; pos += FrameSize)
                    {
                        Array.Clear(frame, 0, FrameSize);
                        Array.Copy(samples, pos, frame, 0, Math.Min(FrameSize, samples.Length - pos));
                        gain.Apply(frame);
                        string hit = WakeListener.Detect(engine, stream, frame);
                        if (hit == null) continue;
                        Check(hit == phrase, "Unexpected wake: " + hit + " for " + phrase);
                        matches++;
                    }
                    Check(matches == 1, "Expected one low-level wake for " + phrase + ", got " + matches);
                }
            }
            Console.WriteLine("PASS: gain limits, silence and four quiet commands on one continuous stream.");
        }

        private static float[] QuietSpeech(SpeechSynthesizer synth, CultureInfo culture, string phrase)
        {
            using (var memory = new MemoryStream())
            {
                synth.SetOutputToAudioStream(memory,
                    new SpeechAudioFormatInfo(16000, AudioBitsPerSample.Sixteen, AudioChannel.Mono));
                var prompt = new PromptBuilder(culture);
                prompt.AppendText(phrase);
                synth.Speak(prompt);
                synth.SetOutputToNull();
                byte[] bytes = memory.ToArray();
                int length = bytes.Length / 2;
                double power = 0;
                for (int n = 0; n < length; ++n)
                {
                    double x = BitConverter.ToInt16(bytes, 2 * n);
                    power += x * x;
                }
                Check(power > 0, "The installed speech synthesizer returned no sound.");
                // 0.002 RMS is approximately -54 dBFS. Requantize like 16-bit input.
                double scale = 32768 * 0.002 / Math.Sqrt(power / length);
                const int lead = 4100, tail = 22400;
                var result = new float[lead + length + tail];
                for (int n = 0; n < length; ++n)
                    result[lead + n] = (float)Math.Round(BitConverter.ToInt16(bytes, 2 * n) * scale) / 32768f;
                return result;
            }
        }
    }
}
