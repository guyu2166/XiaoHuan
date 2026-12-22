using System;
using System.IO;
using System.Collections.Generic;
using SherpaOnnx;

namespace DotWake
{
    // Obtain the phonetic spelling of a user-initiated, short calibration example.
    // The input stays in memory and is not modified. Never log or serialize samples.
    internal static class PhoneDecoder
    {
        // Only token strings in the bundled vocabulary may enter a keyword file.
        // This check also applies to edited or corrupted registry values.
        internal static void Validate(string phones)
        {
            if (String.IsNullOrWhiteSpace(phones) || phones.Length > 200)
                throw new ArgumentException("请重新校准，一次只说一条口令。");
            string[] parts = phones.Split(' ');
            if (parts.Length < 4 || parts.Length > 40)
                throw new ArgumentException("本次读音过短或过长，请清晰地说一遍完整口令。");
            var allowed = new HashSet<string>(StringComparer.Ordinal);
            foreach (string line in File.ReadLines(Path.Combine(WakeListener.AssetsDirectory, "model", "tokens.txt")))
            {
                int space = line.IndexOf(' ');
                if (space > 0 && line[0] != '<') allowed.Add(line.Substring(0, space));
            }
            foreach (string part in parts)
                if (!allowed.Contains(part)) throw new ArgumentException("有无法识别的发音，请重新校准。");
        }

        internal static string Decode(float[] samples)
        {
            if (samples == null) throw new ArgumentNullException("samples");
            if (samples.Length == 0) return String.Empty;
            var config = new OnlineRecognizerConfig();
            config.ModelConfig.Transducer.Encoder = @"model\encoder-epoch-13-avg-2-chunk-16-left-64.int8.onnx";
            config.ModelConfig.Transducer.Decoder = @"model\decoder-epoch-13-avg-2-chunk-16-left-64.onnx";
            config.ModelConfig.Transducer.Joiner = @"model\joiner-epoch-13-avg-2-chunk-16-left-64.int8.onnx";
            config.ModelConfig.Tokens = @"model\tokens.txt";
            config.ModelConfig.NumThreads = 1;
            config.DecodingMethod = "greedy_search";
            config.EnableEndpoint = 0;
            OnlineRecognizer recognizer;
            lock (WakeListener.ModelLock)
            {
                var previous = Directory.GetCurrentDirectory();
                try
                {
                    Directory.SetCurrentDirectory(WakeListener.AssetsDirectory);
                    recognizer = new OnlineRecognizer(config);
                }
                finally { Directory.SetCurrentDirectory(previous); }
            }
            using (recognizer)
            using (var stream = recognizer.CreateStream())
            {
                if (stream.Handle == IntPtr.Zero)
                    throw new InvalidOperationException("无法创建本地发音校准引擎。");
                var silence = new float[8000];
                stream.AcceptWaveform(16000, silence);
                stream.AcceptWaveform(16000, samples);
                stream.AcceptWaveform(16000, silence);
                stream.InputFinished();
                while (recognizer.IsReady(stream)) recognizer.Decode(stream);
                var tokens = recognizer.GetResult(stream).Tokens;
                return tokens == null ? String.Empty : String.Join(" ", tokens);
            }
        }
    }
}
