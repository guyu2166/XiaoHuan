using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;
using System.Web.Script.Serialization;
using System.Runtime.CompilerServices;

[assembly: System.Reflection.AssemblyTitle("小唤")]
[assembly: System.Reflection.AssemblyDescription("小唤 · 本地语音唤醒与听写快捷键")]
[assembly: System.Reflection.AssemblyVersion("1.2.0.0")]

namespace DotWake
{
    internal static class Program
    {
        internal const string AppName = "小唤";
        [STAThread]
        static void Main(string[] args)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            bool isFirst;
            using (var mutex = new Mutex(true, @"Local\HeyGPT.Wake.v1.Instance", out isFirst))
            using (var show = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\HeyGPT.Wake.v1.Show"))
            {
                if (!isFirst) { show.Set(); return; }
                try
                {
                    Run(show, EngineBundle.Load());
                }
                catch (Exception ex)
                {
                    MessageBox.Show("程序遇到问题，已停止唤醒。\n" + ex.Message, AppName,
                        MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
                finally { mutex.ReleaseMutex(); }
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static void Run(EventWaitHandle show, string path)
        {
            WakeListener.AssetsDirectory = path;
            using (var main = new Dashboard())
            {
                main.RequestShow = show;
                main.InitializeTray();
                Application.Run();
            }
        }
    }

    public sealed class Options
    {
        public string First { get; set; }
        public string Second { get; set; }
        public string Third { get; set; }
        public string Alias { get; set; }
        public string Voice { get; set; }
        public string Dictation { get; set; }
        public string Dot { get; set; }
        public string Device { get; set; }
        public string DeviceName { get; set; }
        public int Level { get; set; }
        public int ArtId { get; set; }
        public string[] Phones { get; set; }
        public Options()
        {
            First = "Hey GPT"; Second = "Hey Codex"; Voice = "Ctrl+Space";
            Third = "Hey Dot"; Alias = "Hey D"; Dot = "Ctrl+Shift+D";
            Dictation = "Alt+Z"; Device = ""; DeviceName = ""; Level = 1;
            Phones = new string[4];
        }
        internal Options Copy()
        {
            var copy = (Options)MemberwiseClone();
            copy.Phones = (string[])Phones.Clone();
            return copy;
        }
        internal void KeepPronunciations(Options previous)
        {
            var prior = new[] { previous.First, previous.Second, previous.Third, previous.Alias };
            var current = new[] { First, Second, Third, Alias };
            for (int i = 0; i < current.Length; i++)
                Phones[i] = String.Equals(prior[i], current[i].Trim(), StringComparison.OrdinalIgnoreCase)
                          ? previous.Phones[i] : null;
        }
        public void Validate()
        {
            First = (First ?? "").Trim();
            Second = (Second ?? "").Trim();
            Third = (Third ?? "").Trim();
            Alias = (Alias ?? "").Trim();
            Voice = VoiceHotkey.Normalize(Voice);
            Dictation = VoiceHotkey.Normalize(Dictation);
            Dot = VoiceHotkey.Normalize(Dot);
            if (Voice == null || Dictation == null || Dot == null) throw new ArgumentException("请设置带 Ctrl、Shift 或 Alt 的组合键。");
            if (Voice == Dictation || Dictation == Dot || Voice == Dot) throw new ArgumentException("三项功能需要使用不同的快捷键。");
            if (First == "" || Second == "" || Third == "" || First.Length > 32 || Second.Length > 32 || Third.Length > 32 || Alias.Length > 32)
                throw new ArgumentException("请为三项功能分别填入不超过 32 个字符的唤醒词。Dot 备用词可以留空。");
            if (Device == null || Level < 0 || Level > 2) throw new ArgumentException("请选择麦克风和灵敏度。");
            if (ArtId < 0 || ArtId > 5) ArtId = 0;
            if (Phones == null || Phones.Length != 4) Phones = new string[4];
            if (Alias.Length == 0) Phones[3] = null;
            WakeListener.ValidatePhrases(First, Second, Third, Alias, Phones);
        }
        public string Chord(string phrase)
        {
            if (First == phrase) return Voice;
            if (Second == phrase) return Dictation;
            if (Third == phrase || (Alias.Length != 0 && phrase == Alias)) return Dot;
            return null;
        }
    }

    internal static class Preferences
    {
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        const string AppKey = @"Software\HeyGPTWake";
        const string StartupName = "HeyGPTWake";

        static string RunValue { get { return "\"" + Application.ExecutablePath + "\" --listen"; } }

        internal static bool AutoStart
        {
            get
            {
                try
                {
                    using (var k = Registry.CurrentUser.OpenSubKey(RunKey))
                        return k != null && String.Equals(RunValue, k.GetValue(StartupName) as string,
                                                          StringComparison.OrdinalIgnoreCase);
                }
                catch { return false; }
            }
            set
            {
                using (var k = Registry.CurrentUser.CreateSubKey(RunKey))
                {
                    if (value) k.SetValue(StartupName, RunValue);
                    else k.DeleteValue(StartupName, false);
                }
            }
        }

        internal static Options Read()
        {
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(AppKey))
                {
                    if (k != null)
                    {
                        var data = (string)k.GetValue("Options");
                        if (!String.IsNullOrEmpty(data))
                        {
                            var opt = new JavaScriptSerializer().Deserialize<Options>(data);
                            try { opt.Validate(); }
                            catch (ArgumentException)
                            {
                                // An obsolete calibration must not discard the user's bindings.
                                opt.Phones = new string[4];
                                opt.Validate();
                            }
                            return opt;
                        }
                    }
                }
            }
            catch { }
            return new Options();
        }

        internal static void Save(Options opt)
        {
            using (var k = Registry.CurrentUser.CreateSubKey(AppKey))
                k.SetValue("Options", new JavaScriptSerializer().Serialize(opt));
        }
    }

    // Elapsed time comes from a monotonic clock. No second toggle while the
    // app is capturing, while the previous call starts, or on an unknown reading.
    internal sealed class CallGuard
    {
        private long resumeAt;
        private bool inUse;
        internal bool InUse { get { return inUse; } }
        internal void OnSent(long now) { resumeAt = now + 18000; }
        internal bool MayListen(bool? active, long now)
        {
            if (active == true)
            {
                inUse = true;
                resumeAt = now + 3500;
                return false;
            }
            if (active == null || now < resumeAt) return false;
            inUse = false;
            return true;
        }
    }

    internal static class DesktopClient
    {
        // Use the Windows app execution alias. Do not start a browser, run a
        // model, open a new text chat, or pass any user text to the client.
        internal static void Start()
        {
            string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                                       @"Microsoft\WindowsApps\chatgpt-desktop.exe");
            if (!File.Exists(path)) throw new FileNotFoundException("请先打开 ChatGPT 桌面版。");
            using (var process = Process.Start(new ProcessStartInfo(path) { UseShellExecute = true })) { }
        }
    }
}
