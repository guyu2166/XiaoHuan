using System;
using System.IO;
using System.Globalization;
using System.Speech.Synthesis;
using System.Speech.AudioFormat;
using DotWake;

// Synthesizes in memory. No microphone or speaker, UI, or actual call is used.
internal static class SpeechTests
{
    [STAThread]
    internal static int Main(string[] args)
    {
        int errors = 0, passed = 0;
        string[] yes = {
#if SHERPA
            "Hey GPT", "Hey G P T", "Hey, GPT!", "Hey GPT?",
#endif
            "~Hey GPT", "~Hey G P T", "嘿GPT", "嘿吉皮踢", "嘿鸡批踢"
        };
        string[] no = { "GPT", "~GPT", "嘿", "小D", "Dot", "Hey Siri", "Hey Google", "hey GPD", "hey GBT",
                        "Chat GPT", "hello GPT", "嘿 G P", "喂你好", "你好GPT", "小度小度", "打开GPT", "今天怎么样" };
#if SHERPA
        if (args.Length > 0) WakeListener.AssetsDirectory = Path.GetFullPath(args[0]);
        WakeListener.ValidatePhrases("HEY GPT", "Hey Codex");
        WakeListener.ValidatePhrases("Hey Jack", "小D");
        foreach (string duplicate in new [] { "Hey GPT", "嘿 GPT", "hey g p t", "HEy gpT", "...", "☄" })
        {
            try
            {
                WakeListener.ValidatePhrases("Hey GPT", duplicate);
                throw new Exception("Failed to reject duplicate or invalid phrase " + duplicate);
            }
            catch (ArgumentException) { }
        }
        WakeListener.ValidatePhrases("Hey GPT", "Hey Codex", "Hey Dot", "Hey D");
        WakeListener.ValidatePhrases("Hey GPT", "Hey Codex", "Hey Dot", "");
        foreach (var phrases in new [] {
            new [] { "Hey GPT", "Hey Codex", "hey g p t", "Hey D" },
            new [] { "Hey GPT", "Hey Codex", "Hey Dot", "嘿达特" },
            new [] { "Hey Dee", "Hey Codex", "Hey Dot", "Hey D" },
            new [] { "Hey GPT", "Hey Codex", "Hey Dot", "嘿扣德克斯" },
            new [] { "Hey GPT", "Hey Codex", "", "Hey D" }
        })
        {
            try
            {
                WakeListener.ValidatePhrases(phrases[0], phrases[1], phrases[2], phrases[3]);
                throw new Exception("Expected a pronunciation conflict or missing phrase.");
            }
            catch (ArgumentException) { }
        }
        string[] dot = { "Hey Dot", "Hey, Dot!", "~Hey Dot", "嘿Dot", "嘿达特", "嘿道特", "嘿多特" };
        string[] dee = { "Hey D", "~Hey D", "嘿D", "嘿迪", "嘿弟" };
        string[] codex = { "Hey Codex", "Hey Code X", "Hey Codex?", "~Hey Codex", "嘿扣代克斯", "嘿扣德克斯" };
        var reject = new System.Collections.Generic.List<string>(no);
        reject.AddRange(new [] { "Hey Walk", "Hey Work", "Codex", "Hey Code", "Hey Cody", "Hello Codex" });
        reject.AddRange(new [] { "okay GPT", "okay Codex", "play Codex", "hi GPT", "hello Chat GPT",
            "好的谢谢你", "看看这个怎么样", "开始录音", "Codex please", "今天阳光很好", "Hey G P" });
        reject.AddRange(new [] { "Hey dog", "Hey dock", "Hey duck", "Hey day", "Hey G", "Hey B", "Hey T", "Hey P", "D" });
        var rates = new [] { 0, -2, 2 };
        string before = Directory.GetCurrentDirectory();
        foreach (int mode in new [] { 1, 2, 0 })
        {
        string first = mode == 1 ? "Hey Jarvis" : (mode == 2 ? "Hey Codex" : "Hey GPT");
        string second = mode == 1 ? "你好小明" : (mode == 2 ? "Hey GPT" : "Hey Codex");
        string third = mode == 1 ? "Hey Google" : "Hey Dot";
        string alternate = mode == 1 ? "你好助手" : (mode == 2 ? "" : "Hey D");
        Console.WriteLine("Testing " + first + " / " + second + " / " + third + " / " + alternate);
        using (var engine = WakeListener.CreateSpotter(0.8f, first, second, third, alternate))
#else
        var rates = new [] { 0 };
        using (var matcher = new WakeListener())
        using (var engine = WakeListener.CreateEngine())
#endif
        using (var synth = new SpeechSynthesizer())
        {
#if SHERPA
            foreach (int rate in mode == 0 ? rates : new [] { 0 })
            foreach (string expected in !String.IsNullOrEmpty(alternate) ? new [] { first, second, third, alternate, null } : new [] { first, second, third, null })
            foreach (string word in mode == 0 ? (expected == first ? yes : expected == second ? codex : expected == third ? dot : expected == alternate ? dee : reject.ToArray())
                : expected == null ? (mode == 1 ? new [] { "Hey GPT", "Hey Codex", "你好小红", "Hello computer", "Hey Dot", "Hey D" } : new[] { "Hello", "Hey D" })
                                     : new [] { expected })
#else
            foreach (int rate in rates)
            foreach (bool expected in new [] { true, false })
            foreach (string word in expected ? yes : no)
#endif
            using (var audio = new MemoryStream())
            {
                synth.Rate = rate;
                var lang = CultureInfo.GetCultureInfo(word[0] > 127 || word[0] == '~' ? "zh-CN" : "en-US");
                synth.SelectVoiceByHints(VoiceGender.Female, VoiceAge.Adult, 0, lang);
#if SHERPA
                synth.SetOutputToAudioStream(audio, new SpeechAudioFormatInfo(16000, AudioBitsPerSample.Sixteen, AudioChannel.Mono));
#else
                synth.SetOutputToWaveStream(audio);
#endif
                var prompt = new PromptBuilder(lang);
                prompt.AppendBreak(TimeSpan.FromMilliseconds(400));
                prompt.AppendText(word.TrimStart('~'));
                prompt.AppendBreak(TimeSpan.FromMilliseconds(1400));
                synth.Speak(prompt);
                synth.SetOutputToNull();
#if SHERPA
                string detected = null;
                using (var state = WakeListener.CreateStream(engine))
                {
                    byte[] data = audio.ToArray();
                    var frame = new float[1280];
                    var gain = new SignalGain();
                    for (int pos = 0; pos < data.Length; pos += frame.Length * 2)
                    {
                        Array.Clear(frame, 0, frame.Length);
                        for (int j = 0; j < frame.Length && pos + j * 2 + 1 < data.Length; ++j)
                            frame[j] = BitConverter.ToInt16(data, pos + j * 2) / 32768f;
                        gain.Apply(frame);
                        detected = WakeListener.Detect(engine, state, frame, first, second, third, alternate) ?? detected;
                    }
                }
#else
                audio.Position = 0;
                engine.SetInputToWaveStream(audio);
                bool detected = matcher.Match(engine.Recognize()) == "Hey GPT";
                engine.SetInputToNull();
#endif
                if (detected != expected)
                {
                    errors++;
                    Console.WriteLine("Mismatch {0} {1} rate {2}, detected = {3}", lang, word, rate, detected);
                }
                else passed++;
            }
        }
#if SHERPA
        }
        if (Directory.GetCurrentDirectory() != before) throw new Exception("CWD was not restored.");
#endif
        Console.WriteLine("Passed {0}, failed {1}", passed, errors);
        return errors == 0 ? 0 : 1;
    }
}


