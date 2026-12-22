#if !SHERPA
using System;
using System.Globalization;
using System.Speech.Recognition;

namespace DotWake
{
    // The small build uses the local Chinese SAPI recognizer. No audio is saved.
    internal sealed class WakeListener : IDisposable
    {
        public event Action<string, float> Woke;
        public event Action<int> Level;
        public event Action<string> Failed;
        public float Threshold { get; set; }
        private SpeechRecognitionEngine engine;
        private volatile bool disposed;

        public WakeListener() { Threshold = 0.80f; }

        internal static SpeechRecognitionEngine CreateEngine()
        {
            SpeechRecognitionEngine result;
            try { result = new SpeechRecognitionEngine(CultureInfo.GetCultureInfo("zh-CN")); }
            catch (ArgumentException ex)
            {
                throw new InvalidOperationException("未找到 Windows 简体中文语音识别器。请安装中文语音包。", ex);
            }
            try
            {
                try { result.UpdateRecognizerSetting("AdaptationOn", 0); }
                catch (ArgumentException) { } // Older engines may lack this setting.
                var phrases = new GrammarBuilder { Culture = result.RecognizerInfo.Culture };
                // Include common near-misses so that SAPI can select them and discard them.
                phrases.Append(new Choices("Hey GPT", "嘿GPT", "嘿鸡批踢", "嘿吉皮踢", "黑鸡皮替", "黑吉皮题",
                                           "嘿吉皮替", "嘿鸡皮踢", "嘿鸡批题", "嗨吉皮踢", "诶鸡皮踢",
                                           "GPT", "打开GPT", "你好GPT", "嘿吉皮弟", "嘿机闭踢", "嘿GP", "嘿鸡批地", "嘿鸡皮笛"));
                result.LoadGrammar(new Grammar(phrases) { Name = "Wake" });
                return result;
            }
            catch { result.Dispose(); throw; }
        }

        internal string Match(RecognitionResult result)
        {
            if (result == null || result.Grammar == null || result.Grammar.Name != "Wake"
                || result.Audio == null || result.Audio.Duration.TotalMilliseconds < 490
                || result.Audio.Duration.TotalMilliseconds > 2400) return null;
            switch (result.Text)
            {
                case "Hey GPT": case "嘿GPT":
                    return result.Confidence >= Threshold * 0.89f ? "Hey GPT" : null;
                case "嘿鸡批踢": case "嘿吉皮踢": case "黑鸡皮替": case "黑吉皮题":
                case "嘿吉皮替": case "嘿鸡皮踢": case "嘿鸡批题": case "嗨吉皮踢": case "诶鸡皮踢":
                    return result.Confidence >= Threshold ? "Hey GPT" : null;
                default: return null;
            }
        }

        public void Start()
        {
            if (disposed) throw new ObjectDisposedException("WakeListener");
            if (engine != null) throw new InvalidOperationException("正在监听。");
            engine = CreateEngine();
            try
            {
                engine.SpeechRecognized += OnSpeech;
                engine.AudioLevelUpdated += OnLevel;
                engine.RecognizeCompleted += OnEnd;
                engine.SetInputToDefaultAudioDevice();
                engine.RecognizeAsync(RecognizeMode.Multiple);
            }
            catch { Dispose(); throw; }
        }

        private void OnSpeech(object sender, SpeechRecognizedEventArgs e)
        {
            if (disposed) return;
            string word = Match(e.Result);
            var callback = Woke;
            if (word != null && callback != null && !disposed) callback(word, e.Result.Confidence);
        }

        private void OnLevel(object sender, AudioLevelUpdatedEventArgs e)
        {
            var callback = Level;
            if (!disposed && callback != null) callback(e.AudioLevel);
        }

        private void OnEnd(object sender, RecognizeCompletedEventArgs e)
        {
            var callback = Failed;
            if (!disposed && callback != null)
                callback(e.Error == null ? "监听已中断，请检查麦克风。" : e.Error.Message);
        }

        public void Dispose()
        {
            disposed = true;
            var active = engine;
            engine = null;
            if (active == null) return;
            active.SpeechRecognized -= OnSpeech;
            active.AudioLevelUpdated -= OnLevel;
            active.RecognizeCompleted -= OnEnd;
            try { active.RecognizeAsyncCancel(); }
            catch (InvalidOperationException) { }
            finally { active.Dispose(); }
        }
    }
}
#endif

