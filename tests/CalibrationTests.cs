using System;
using System.IO;
using System.Globalization;
using System.Speech.AudioFormat;
using System.Speech.Synthesis;
using System.Web.Script.Serialization;

namespace DotWake
{
    internal static class CalibrationTests
    {
        static void Assert(bool value, string why)
        {
            if (!value) throw new InvalidOperationException(why);
        }

        static void Reject(string phones)
        {
            var sample = new Options();
            sample.Phones[0] = phones;
            try { sample.Validate(); }
            catch (ArgumentException) { return; }
            throw new InvalidOperationException("Invalid or colliding calibration was accepted.");
        }

        internal static void Run()
        {
            var meter = new InputMeter();
            var trace = new int[71];
            for (int i=0;i<60;i++) meter.Push(0);
            meter.CopyTo(trace);
            Assert(Array.TrueForAll(trace,v=>v==0) && meter.Diagnose().Contains("几乎无输入"),"Static meter");
            for (int i=0;i<5;i++) meter.Push(8);
            Assert(meter.Diagnose().Contains("偏轻"),"Quiet input");
            for (int i=0;i<5;i++) meter.Push(60);
            Assert(meter.Diagnose().Contains("未匹配"),"Audible input");
            meter.RestartCheck();
            Assert(meter.Diagnose()==null,"Stale alert");
            Assert(String.IsNullOrEmpty(PhoneDecoder.Decode(new float[48000])), "Silence trained a word");
            Reject("HH EY1"); Reject("HH EY1 D IY1"); Reject("HH EY1 K S @C_0");
            Reject("HH EY1 D AO1 T"); Reject("HH EY1\nK S"); Reject("HH EY1 <unk> S");
            var json = new JavaScriptSerializer();
            Options opt = json.Deserialize<Options>("{\"First\":\"Hey GPT\"}");
            opt.Validate();
            Assert(opt.Phones.Length==4,"Legacy profile migration");
            using (var synth = new SpeechSynthesizer())
            using (var memory = new MemoryStream())
            {
                var culture = CultureInfo.GetCultureInfo("zh-CN");
                synth.SelectVoiceByHints(VoiceGender.Female, VoiceAge.Adult, 0, culture);
                synth.SetOutputToAudioStream(memory, new SpeechAudioFormatInfo(16000,AudioBitsPerSample.Sixteen,AudioChannel.Mono));
                var prompt = new PromptBuilder(culture);
                prompt.AppendText("你好小助手");
                synth.Speak(prompt);
                synth.SetOutputToNull();
                byte[] pcm = memory.ToArray();
                var samples = new float[8000+pcm.Length/2+22400];
                for(int i=0; i<pcm.Length/2; i++) samples[8000+i]=BitConverter.ToInt16(pcm,2*i)/32768f;
                // Force a pronunciation outside the base grammar to test the actual insertion.
                var variant = opt.Copy();
                variant.Phones[1] = PhoneDecoder.Decode(samples);
                Assert(!String.IsNullOrEmpty(variant.Phones[1]), "Empty phonetic result");
                variant.Validate();
                Assert(opt.Phones[1]==null,"Editing changed saved profile");
                var restored = json.Deserialize<Options>(json.Serialize(variant));
                restored.Validate();
                Assert(restored.Phones[1]==variant.Phones[1],"Lost calibration after restart");
                foreach(float level in new float[]{0.60f,0.80f,0.95f})
                using(var engine=WakeListener.CreateSpotter(level,opt.First,opt.Second,opt.Third,opt.Alias,restored.Phones))
                using(var stream=WakeListener.CreateStream(engine))
                {
                    var gain = new SignalGain();
                    var frame=new float[1280];
                    string hit=null;
                    for(int pos=0;pos<samples.Length;pos+=1280)
                    {
                        Array.Clear(frame,0,frame.Length);
                        Array.Copy(samples,pos,frame,0,Math.Min(samples.Length-pos,1280));
                        gain.Apply(frame);
                        hit=WakeListener.Detect(engine,stream,frame) ?? hit;
                    }
                    Assert(hit==opt.Second,"Calibrated word failed at "+level);
                }
                opt.KeepPronunciations(restored);
                Assert(opt.Phones[1]!=null,"Settings dropped calibration");
                opt.Second="Hey Jarvis"; opt.KeepPronunciations(restored);
                Assert(opt.Phones[1]==null,"Changed word retained old calibration");
            }
            Console.WriteLine("PASS: input diagnostics, legacy profile, phonetic calibration and replay at three sensitivities.");
        }
    }
}
