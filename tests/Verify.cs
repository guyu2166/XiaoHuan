using System;
using System.IO;
using System.Drawing;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Windows.Forms;
using System.Web.Script.Serialization;

namespace DotWake
{
    internal sealed partial class Dashboard
    {
        internal void Preview()
        {
            // Public screenshots must never include a local device or custom wake phrase.
            devices.Items.Clear();
            devices.Items.Add("跟随系统默认麦克风");
            devices.SelectedIndex = 0;
            Status("正在监听","正在本机等待唤醒，关闭设置窗口后仍会监听。",false);
            // Render without starting any input device, application or tray instance.
            ShowInTaskbar=false; Opacity=0; Show();
            using(var b=new Bitmap(Width,Height))
            {
                DrawToBitmap(b,new Rectangle(Point.Empty,b.Size));
                b.Save("build/settings.png");
            }
            using(var popup=new StartupNote(options,delegate{}))
            using(var b=new Bitmap(popup.Width,popup.Height))
            {
                popup.Opacity=0; popup.Show();
                popup.DrawToBitmap(b,new Rectangle(Point.Empty,b.Size));
                b.Save("build/notice.png");
            }
            using (var dialog = new CalibrationDialog(options.Copy(),uint.MaxValue))
            using (var b = new Bitmap(dialog.Width,dialog.Height))
            {
                dialog.Opacity=0; dialog.Show();
                dialog.DrawToBitmap(b,new Rectangle(Point.Empty,b.Size));
                b.Save("build/calibration.png");
            }
        }
    }
    internal static class Verify
    {
        static void Assert(bool ok) { if(!ok) throw new Exception("Assertion failed"); }
        [STAThread]
        static void Main()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            string path=EngineBundle.LoadAt(Path.GetFullPath(@"build\离线 验证"));
            Check(path);
        }
        [MethodImpl(MethodImplOptions.NoInlining)]
        static void Check(string path)
        {
            WakeListener.AssetsDirectory=path;
            var cfg=new Options();
            cfg.Validate();
            var json = new JavaScriptSerializer();
            cfg=json.Deserialize<Options>(json.Serialize(cfg));
            cfg.Validate();
            Assert(cfg.First == "Hey GPT" && cfg.Second=="Hey Codex");
            Assert(cfg.Chord("Hey Dot")=="Ctrl+Shift+D" && cfg.Chord("Hey D")=="Ctrl+Shift+D");
            Assert(cfg.Chord("Hey Walk")==null && cfg.Chord("Hey Codex")=="Alt+Z");
            var open=VoiceHotkey.Sequence(cfg.Dot);
            Assert(open.Length==6 && open[0].VirtualKey==0x11 && open[1].VirtualKey==0x10 && open[2].VirtualKey==0x44);
            Assert(VoiceHotkey.ParseBinding("[{\"command\":\"openOrbit\",\"key\":\"Ctrl+Shift+D\"}]",false,true)==cfg.Dot);
            Console.WriteLine("Current Open Dot key: " + (VoiceHotkey.Binding(false,true) ?? "(not configured)"));
            Assert(VoiceHotkey.Normalize(cfg.Voice)=="Ctrl+Space" && VoiceHotkey.Normalize(cfg.Dictation)=="Alt+Z");
            Assert(VoiceHotkey.Sequence(cfg.Dictation)[1].VirtualKey==0x5A);
            Assert(VoiceHotkey.Sequence(cfg.Voice)[1].VirtualKey==0x20);
            var gate=new CallGuard();
            Assert(gate.MayListen(false,0));
            gate.OnSent(20);
            Assert(!gate.MayListen(false,40) && !gate.MayListen(null,19000));
            Assert(!gate.MayListen(true,20000) && !gate.MayListen(false,23000) && gate.MayListen(false,24000));
            var mics=Microphones.All();
            Assert(mics[0].Id==uint.MaxValue && mics.Select(x=>x.Key).Distinct().Count()==mics.Count);
            Console.WriteLine("Devices: {0}; bindings: {1}, {2}; desktop client: {3}",mics.Count-1,VoiceHotkey.Binding(false),VoiceHotkey.Binding(true),VoiceHotkey.IsRunning());
            using(var model=WakeListener.CreateSpotter(.8f))
            using(var stream=WakeListener.CreateStream(model))
                Assert(WakeListener.Detect(model,stream,new float[16000])==null);
            cfg.First="你好小明"; cfg.Second="Hey Jarvis"; cfg.Voice="Ctrl+Shift+K";cfg.ArtId=5;
            cfg.Third="你好小助手";cfg.Alias="";cfg.Dot="Ctrl+Alt+X";
            cfg.Validate();
            Assert(cfg.Chord("你好小助手")=="Ctrl+Alt+X" && cfg.Chord("")==null && cfg.Chord("Hey D")==null);
            using(var custom=WakeListener.CreateSpotter(.8f,cfg.First,cfg.Second))
            using(var stream=WakeListener.CreateStream(custom))
                Assert(WakeListener.Detect(custom,stream,new float[16000],cfg.First,cfg.Second)==null);
            foreach(var i in Enumerable.Range(0,6)) using(var icon=Art.Make(i)) Assert(icon.Handle!=IntPtr.Zero);
            using(var form=new Dashboard(true)) form.Preview();
            Console.WriteLine("PASS: single file bundle, defaults, custom grammar, icons, shortcuts, audio guard and rendering.");
            HotkeyTest.Main(new string[0]);
            SignalTests.Run();
            CalibrationTests.Run();
            Environment.ExitCode = SpeechTests.Main(new[]{path});
        }
    }
}
