#if SHERPA
using System;
using System.IO;
using System.Text;
using System.Collections.Generic;
using System.Threading;
using System.Runtime.InteropServices;
using SherpaOnnx;

namespace DotWake
{
    // Runs one offline decoder over the selected input. The UI posts event
    // handlers asynchronously so the capture worker can finish when paused.
    internal sealed class WakeListener : IDisposable
    {
        public event Action<string, float> Woke;
        public event Action<int> Level;
        public event Action<string> Failed;
        public float Threshold { get; set; }
        public static string AssetsDirectory = AppDomain.CurrentDomain.BaseDirectory;

        private readonly ManualResetEvent stop = new ManualResetEvent(false);
        private Thread worker;
        private volatile bool disposed;
        private KeywordSpotter spotter;
        private OnlineStream stream;
        private Input input;

        public string FirstPhrase { get; set; }
        public string SecondPhrase { get; set; }
        public string ThirdPhrase { get; set; }
        public string AlternatePhrase { get; set; }
        public string[] Phones { get; set; }
        public uint DeviceId = uint.MaxValue;
        private string first, second, third, alternate;
        private const string DefaultFirst = "Hey GPT", DefaultSecond = "Hey Codex", DefaultThird = "Hey Dot", DefaultAlternate = "Hey D";
        internal static readonly object ModelLock = new object();
        private static readonly Lazy<Dictionary<string, string>> English =
            new Lazy<Dictionary<string, string>>(LoadEnglish);

        public WakeListener()
        {
            Threshold = 0.80f;
            FirstPhrase = DefaultFirst;
            SecondPhrase = DefaultSecond;
            ThirdPhrase = DefaultThird;
            AlternatePhrase = DefaultAlternate;
        }

        private static Dictionary<string, string> LoadEnglish()
        {
            var map = new Dictionary<string, string>(120000, StringComparer.Ordinal);
            foreach (string line in File.ReadLines(Path.Combine(AssetsDirectory, "model", "en.txt"), Encoding.ASCII))
            {
                int split = line.IndexOf(' ');
                if (split > 0) map[line.Substring(0, split)] = line.Substring(split + 1);
            }
            map["A"] = "EY1";
            map["CODEX"] = "K OW1 D EH0 K S";
            map["GPT"] = "JH IY1 P IY1 T IY1";
            map["CHATGPT"] = "CH AE1 T " + map["GPT"];
            map["AI"] = "EY1 AY1";
            map["OPENAI"] = "OW1 P AH0 N EY1 AY1";
            map["PC"] = "P IY1 S IY1";
            map["OK"] = "OW2 K EY1";
            return map;
        }

        private static string Pronounce(string phrase)
        {
            if (String.IsNullOrWhiteSpace(phrase)) throw new ArgumentException("唤醒词不能为空。");
            string text = phrase.Normalize(NormalizationForm.FormKC).ToUpperInvariant();
            var result = new List<string>();
            for (int i = 0; i < text.Length; ++i)
            {
                char ch = text[i];
                if (char.IsWhiteSpace(ch) || ",，。.!！?？'-".IndexOf(ch) >= 0) continue;
                string value;
                if (ch >= 'A' && ch <= 'Z')
                {
                    int start = i;
                    while (i + 1 < text.Length && text[i + 1] >= 'A' && text[i + 1] <= 'Z') ++i;
                    string word = text.Substring(start, i + 1 - start);
                    if (!English.Value.TryGetValue(word, out value))
                    {
                        // Unknown short initialisms are read letter by letter.
                        if (word.Length > 6)
                            throw new ArgumentException("词典里没有 “" + word + "”。如需逐字母拼读，请用空格隔开。");
                        foreach (char c in word) result.Add(English.Value[c.ToString()]);
                        continue;
                    }
                }
                else if (ch >= '0' && ch <= '9')
                {
                    string[] digits = { "ZERO", "ONE", "TWO", "THREE", "FOUR", "FIVE", "SIX", "SEVEN", "EIGHT", "NINE" };
                    value = English.Value[digits[ch - '0']];
                }
                else
                {
                    value = ChinesePhones.Get(ch);
                    if (value == null)
                        throw new ArgumentException("无法识别 “" + ch + "” 的发音，请改用常见汉字或英文字母。");
                }
                result.Add(value);
            }
            if (result.Count == 0) throw new ArgumentException("请填写包含汉字或英文字母的唤醒词。");
            return String.Join(" ", result);
        }

        private static List<string> Variants(string phrase)
        {
            string canonical = Pronounce(phrase);
            var variants = new List<string> { canonical };
            const string hey = "HH EY1 ", hei = "h ēi ";
            if (canonical.StartsWith(hey, StringComparison.Ordinal))
                variants.Add(hei + canonical.Substring(hey.Length));
            else if (canonical.StartsWith(hei, StringComparison.Ordinal))
                variants.Add(hey + canonical.Substring(hei.Length));
            return variants;
        }

        // Match the variants by sound, independently of which action owns them.
        // The two labels C and D share an action but preserve the actual alias.
        private static string Keywords(string first, string second, string third, string alternate, string[] phones = null)
        {
            var groups = new List<List<string>> { Variants(first), Variants(second) };
            if (third != null) groups.Add(Variants(third));
            if (!String.IsNullOrWhiteSpace(alternate)) groups.Add(Variants(alternate));
            var builtIn = File.ReadAllLines(Path.Combine(AssetsDirectory, "model", "keywords.txt"), Encoding.UTF8);
            var result = new StringBuilder();
            var used = new HashSet<string>(StringComparer.Ordinal);
            var active = new HashSet<string>(StringComparer.Ordinal);
            for (int index = 0; index < groups.Count; index++)
            {
                var variants = groups[index];
                string source = variants.Contains("HH EY1 JH IY1 P IY1 T IY1") ? "A_" :
                                variants.Contains("HH EY1 K OW1 D EH0 K S") ? "B_" :
                                variants.Contains("HH EY1 D AA1 T") ? "C_" :
                                variants.Contains("HH EY1 D IY1") ? "D_" : null;
                if (source != null)
                {
                    active.Add(source);
                    foreach (string line in builtIn)
                    {
                        int label = line.IndexOf(" @" + source, StringComparison.Ordinal);
                        if (label > 0 && !variants.Contains(line.Substring(0, label))) variants.Add(line.Substring(0, label));
                    }
                }
                if (phones != null && !String.IsNullOrEmpty(phones[index]))
                {
                    string custom = phones[index];
                    PhoneDecoder.Validate(custom);
                    if (!variants.Contains(custom)) variants.Add(custom);
                }
                for (int i = 0; i < variants.Count; i++)
                {
                    if (!used.Add(variants[i]))
                        throw new ArgumentException("唤醒词的发音相同，请换一个读音不同的词。");
                    result.Append(variants[i]).Append(" @").Append("ABCD"[index]).Append('_').Append(i).Append('\n');
                }
            }
            foreach (string line in builtIn)
            {
                int label = line.IndexOf(" @IGNORE_", StringComparison.Ordinal);
                if (label < 0 || used.Contains(line.Substring(0, label))) continue;
                string source = line.Contains("IGNORE_CODEC") ? "B_" :
                                line.Contains("IGNORE_DOT_") ? "C_" :
                                line.Contains("IGNORE_DEE_") ? "D_" : "A_";
                if (active.Contains(source)) result.Append(line).Append('\n');
            }
            return result.ToString();
        }

        internal static void ValidatePhrases(string first, string second) { Keywords(first, second, null, null); }

        internal static void ValidatePhrases(string first, string second, string third, string alternate, string[] phones = null)
        {
            if (String.IsNullOrWhiteSpace(third)) throw new ArgumentException("第三组唤醒词不能为空。");
            Keywords(first, second, third, alternate, phones);
        }

        internal static KeywordSpotter CreateSpotter(float sensitivity)
        {
            return CreateSpotter(sensitivity, DefaultFirst, DefaultSecond, DefaultThird, DefaultAlternate);
        }

        internal static KeywordSpotter CreateSpotter(float sensitivity, string first, string second)
        {
            return CreateSpotter(sensitivity, first, second, null, null);
        }

        internal static KeywordSpotter CreateSpotter(float sensitivity, string first, string second,
                                                    string third, string alternate, string[] phones = null)
        {
            if (third == null && !String.IsNullOrWhiteSpace(alternate))
                throw new ArgumentException("第三组唤醒词不能为空。");
            var conf = new KeywordSpotterConfig();
            conf.ModelConfig.Transducer.Encoder = @"model\encoder-epoch-13-avg-2-chunk-16-left-64.int8.onnx";
            conf.ModelConfig.Transducer.Decoder = @"model\decoder-epoch-13-avg-2-chunk-16-left-64.onnx";
            conf.ModelConfig.Transducer.Joiner = @"model\joiner-epoch-13-avg-2-chunk-16-left-64.int8.onnx";
            conf.ModelConfig.Tokens = @"model\tokens.txt";
            conf.KeywordsFile = @"model\keywords.txt";
            conf.ModelConfig.NumThreads = 1;
            conf.MaxActivePaths = 7;
            conf.NumTrailingBlanks = 5;
            conf.KeywordsScore = sensitivity >= 0.90f ? 1.05f : (sensitivity <= 0.65f ? 1.3f : 1.20f);
            conf.KeywordsThreshold = sensitivity >= 0.90f ? 0.48f : (sensitivity <= 0.65f ? 0.18f : 0.24f);
            string app = AssetsDirectory;
            foreach (string path in new[] { conf.ModelConfig.Transducer.Encoder, conf.ModelConfig.Transducer.Decoder,
                                              conf.ModelConfig.Transducer.Joiner, conf.ModelConfig.Tokens, conf.KeywordsFile })
                if (!File.Exists(Path.Combine(app, path)))
                    throw new FileNotFoundException("缺少离线唤醒文件，请将整个程序目录解压后运行。" + path);

            // The native library receives narrow strings. Resolve all model names
            // relative to the application directory, even when its path contains
            // Chinese characters. Loading is synchronous; preserve the caller's cwd.
            lock (ModelLock)
            {
                string previous = Directory.GetCurrentDirectory();
                string temporary = null;
                try
                {
                    bool normal = sensitivity < 0.90f && sensitivity > 0.65f;
                    bool calibrated = phones != null && Array.Exists(phones, p => !String.IsNullOrEmpty(p));
                    if (first != DefaultFirst || second != DefaultSecond || third != DefaultThird || alternate != DefaultAlternate || normal || calibrated)
                    {
                        string custom = Keywords(first, second, third, alternate, phones);
                        // The short initialism needs a stricter threshold than Codex.
                        if (normal) custom = custom
                            .Replace("D AA1 T @", "D AA1 T :1.35 #0.18 @")
                            .Replace("K OW1 D EH0 K S @", "K OW1 D EH0 K S :1.30 #0.18 @")
                            .Replace("K OW1 D EH1 K S @", "K OW1 D EH1 K S :1.30 #0.18 @")
                            .Replace("HH EY1 JH IY1 P IY1 T IY1 @", "HH EY1 JH IY1 P IY1 T IY1 :0.83 #0.28 @");
                        conf.KeywordsFile = Path.Combine("model", "active-" + Guid.NewGuid().ToString("N") + ".txt");
                        temporary = Path.Combine(app, conf.KeywordsFile);
                        using (var file = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write))
                        using (var writer = new StreamWriter(file, new UTF8Encoding(false))) writer.Write(custom);
                    }
                    Directory.SetCurrentDirectory(app);
                    return new KeywordSpotter(conf);
                }
                finally
                {
                    Directory.SetCurrentDirectory(previous);
                    if (temporary != null) File.Delete(temporary);
                }
            }
        }

        internal static OnlineStream CreateStream(KeywordSpotter decoder)
        {
            var result = decoder.CreateStream();
            if (result.Handle == IntPtr.Zero)
            {
                result.Dispose();
                throw new InvalidOperationException("离线唤醒模型加载失败。请检查程序文件是否齐全。");
            }
            return result;
        }

        internal static string Detect(KeywordSpotter decoder, OnlineStream state, float[] samples)
        {
            return Detect(decoder, state, samples, DefaultFirst, DefaultSecond, DefaultThird, DefaultAlternate);
        }

        internal static string Detect(KeywordSpotter decoder, OnlineStream state, float[] samples, string first, string second)
        {
            return Detect(decoder, state, samples, first, second, null, null);
        }

        internal static string Detect(KeywordSpotter decoder, OnlineStream state, float[] samples, string first, string second,
                                      string third, string alternate)
        {
            string detected = null;
            state.AcceptWaveform(16000, samples);
            while (decoder.IsReady(state))
            {
                decoder.Decode(state);
                string word = decoder.GetResult(state).Keyword;
                if (String.IsNullOrEmpty(word)) continue;
                // Labels map different pronunciations to the chosen phrases. Similar
                // phrases have separate labels and are deliberately discarded.
                if (word.StartsWith("A_", StringComparison.Ordinal)) detected = first;
                if (word.StartsWith("B_", StringComparison.Ordinal)) detected = second;
                if (word.StartsWith("C_", StringComparison.Ordinal)) detected = third;
                if (word.StartsWith("D_", StringComparison.Ordinal)) detected = alternate;
                decoder.Reset(state);
            }
            return detected;
        }

        public void Start()
        {
            if (disposed) throw new ObjectDisposedException("WakeListener");
            if (worker != null) throw new InvalidOperationException("正在监听。");
            try
            {
                first = FirstPhrase;
                second = SecondPhrase;
                third = ThirdPhrase;
                alternate = AlternatePhrase;
                if (String.IsNullOrWhiteSpace(third)) throw new ArgumentException("第三组唤醒词不能为空。");
                spotter = CreateSpotter(Threshold, first, second, third, alternate, Phones);
                stream = CreateStream(spotter);
                input = new Input();
                input.Open(DeviceId);
                worker = new Thread(Run) { IsBackground = true, Name = "Hey GPT" };
                worker.Start();
            }
            catch
            {
                disposed = true;
                Release();
                throw;
            }
        }

        private void Run()
        {
            string error = null;
            try
            {
                var waits = new WaitHandle[] { stop, input.Ready };
                var frame = new float[Input.FrameSize];
                var gain = new SignalGain();
                while (!disposed)
                {
                    int signalled = WaitHandle.WaitAny(waits, 6000);
                    if (signalled == 0) break;
                    if (signalled == WaitHandle.WaitTimeout)
                        throw new IOException("麦克风没有返回音频。请检查输入设备并重新开启监听。");
                    while (!disposed && input.Read(frame))
                    {
                        var onLevel = Level;
                        if (onLevel != null)
                        {
                            double power = 0;
                            for (int i = 0; i < frame.Length; ++i) power += frame[i] * frame[i];
                            // Logarithmic scale from -60 dBFS to full scale.
                            onLevel((int)Math.Max(0, Math.Min(100, 100 + 100.0 / 60 * 10 * Math.Log10(power / frame.Length + 1e-12))));
                        }
                        gain.Apply(frame);
                        string hit = disposed ? null : Detect(spotter, stream, frame, first, second, third, alternate);
                        if (hit != null)
                        {
                            var onWake = Woke;
                            // sherpa-onnx exposes the matched label, not a confidence.
                            if (!disposed && onWake != null) onWake(hit, float.NaN);
                        }
                    }
                }
            }
            catch (Exception ex) { error = ex.Message; }
            finally
            {
                Release();
                var onError = Failed;
                if (!disposed && error != null && onError != null) onError(error);
            }
        }

        private void Release()
        {
            if (input != null) input.Dispose();
            if (stream != null) stream.Dispose();
            if (spotter != null) spotter.Dispose();
            stop.Dispose();
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            if (worker == null) { Release(); return; }
            try { stop.Set(); }
            catch (ObjectDisposedException) { } // Worker already exited on failure.
            if (worker != Thread.CurrentThread) worker.Join(2000);
        }

        // CALLBACK_EVENT avoids managed code inside the waveIn driver callback.
        // Queue eight 80 ms buffers. No recording is written to disk.
        internal sealed class Input : IDisposable
        {
            internal const int FrameSize = 1280;
            const int HeaderCount = 8;
            const uint Done = 1;
            const uint EventCallback = 0x50000;
            static readonly uint Size = (uint)Marshal.SizeOf(typeof(Header));
            internal readonly AutoResetEvent Ready = new AutoResetEvent(false);
            private readonly IntPtr[] headers = new IntPtr[HeaderCount];
            private readonly IntPtr[] buffers = new IntPtr[HeaderCount];
            private readonly short[] pcm = new short[FrameSize];
            private IntPtr device;
            private int prepared, next;

            [StructLayout(LayoutKind.Sequential, Pack=2)]
            struct Format
            {
                public ushort Tag, Channels;
                public uint Rate, Bytes;
                public ushort Align, Bits, Extra;
            }
            [StructLayout(LayoutKind.Sequential)]
            struct Header
            {
                public IntPtr Data;
                public uint Length, Recorded;
                public IntPtr User;
                public uint Flags, Loops;
                public IntPtr Next, Reserved;
            }

            [DllImport("winmm.dll")] static extern uint waveInOpen(out IntPtr handle, uint id, ref Format format, IntPtr callback, IntPtr instance, uint flags);
            [DllImport("winmm.dll")] static extern uint waveInPrepareHeader(IntPtr handle, IntPtr ptr, uint size);
            [DllImport("winmm.dll")] static extern uint waveInUnprepareHeader(IntPtr handle, IntPtr ptr, uint size);
            [DllImport("winmm.dll")] static extern uint waveInAddBuffer(IntPtr handle, IntPtr ptr, uint size);
            [DllImport("winmm.dll")] static extern uint waveInStart(IntPtr handle);
            [DllImport("winmm.dll")] static extern uint waveInReset(IntPtr handle);
            [DllImport("winmm.dll")] static extern uint waveInClose(IntPtr handle);

            static void Check(uint result)
            {
                if (result != 0)
                    throw new IOException("无法使用所选麦克风。请检查输入设备、麦克风权限或其他应用是否独占设备（错误 " + result + "）。");
            }

            internal void Open(uint id)
            {
                var format = new Format { Tag = 1, Channels = 1, Rate = 16000, Bytes = 32000, Align = 2, Bits = 16 };
                Check(waveInOpen(out device, id, ref format, Ready.SafeWaitHandle.DangerousGetHandle(), IntPtr.Zero, EventCallback));
                for (int i = 0; i < HeaderCount; i++)
                {
                    buffers[i] = Marshal.AllocHGlobal(FrameSize * 2);
                    headers[i] = Marshal.AllocHGlobal((int)Size);
                    Marshal.StructureToPtr(new Header { Data = buffers[i], Length = FrameSize * 2 }, headers[i], false);
                    Check(waveInPrepareHeader(device, headers[i], Size));
                    prepared++;
                    Check(waveInAddBuffer(device, headers[i], Size));
                }
                Check(waveInStart(device));
            }

            internal bool Read(float[] frame)
            {
                IntPtr ptr = headers[next];
                var h = (Header)Marshal.PtrToStructure(ptr, typeof(Header));
                if ((h.Flags & Done) == 0) return false;
                if (h.Recorded == 0 || h.Recorded > FrameSize * 2)
                    throw new IOException("麦克风已中断，请检查输入设备。");
                int count = (int)h.Recorded / 2;
                Marshal.Copy(h.Data, pcm, 0, count);
                Check(waveInAddBuffer(device, ptr, Size));
                next = (next + 1) % HeaderCount;
                for (int i = 0; i < count; ++i) frame[i] = pcm[i] / 32768f;
                if (count < FrameSize) Array.Clear(frame, count, FrameSize - count);
                return true;
            }

            public void Dispose()
            {
                if (device != IntPtr.Zero)
                {
                    waveInReset(device);
                    for (int i = 0; i < prepared; i++)
                    {
                        // Never free buffers still owned by the driver.
                        if (waveInUnprepareHeader(device, headers[i], Size) == 33)
                            buffers[i] = headers[i] = IntPtr.Zero;
                    }
                    waveInClose(device);
                }
                foreach (IntPtr ptr in headers) if (ptr != IntPtr.Zero) Marshal.FreeHGlobal(ptr);
                foreach (IntPtr ptr in buffers) if (ptr != IntPtr.Zero) Marshal.FreeHGlobal(ptr);
                Ready.Dispose();
            }
        }
    }
}
#endif





