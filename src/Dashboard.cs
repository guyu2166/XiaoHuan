using System;
using System.Diagnostics;
using System.Drawing;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Win32;
using Timer = System.Windows.Forms.Timer;

namespace DotWake
{
    // All state transitions run on the WinForms thread. A stale or queued
    // recognition event cannot turn into a shortcut after pause or mode change.
    internal sealed partial class Dashboard : Form
    {
        internal EventWaitHandle RequestShow;
        Options options;
        string sentKeys, finger;
        int deviceCounter;
        StartupNote note;
        ToolStripMenuItem trayDevices;
        readonly Timer pulse = new Timer { Interval = 1000 };
        readonly Timer animate = new Timer { Interval = 65 };
        readonly Stopwatch clock = Stopwatch.StartNew();
        readonly CallGuard guard = new CallGuard();
        bool listening = true, testing, sleeping, locked, closing, checking, firing, sent;
        bool shuttingDown, started, beforeTest;
        int generation, matches;
        long retryAfter;
        WakeListener mic;
        CalibrationDialog calibration;
        readonly InputMeter meter = new InputMeter();
        readonly int[] waveform = new int[71];
        string lastHit;
        NotifyIcon tray;
        ToolStripMenuItem trayPause, trayTest;
        string state = "准备中", message = "正在加载本地语音模型…";
        bool hasError;
        bool CanRun { get { return listening && !locked && !sleeping && !closing && calibration == null; } }
        long Now { get { return clock.ElapsedMilliseconds; } }

        internal Dashboard(bool preview = false)
        {
            options = preview ? new Options() : Preferences.Read();
            LayoutWindow(preview);
            primary.Click += delegate { SetMode(!listening || (testing && !beforeTest), false); };
            test.Click += delegate { if (testing) SetMode(beforeTest, false); else if (SaveEdits(false)) SetMode(true, true); };
            save.Click += delegate { SaveEdits(true); };
            auto.CheckedChanged += delegate {
                if (preview || auto.Checked == Preferences.AutoStart) return;
                try { Preferences.AutoStart = auto.Checked; }
                catch
                {
                    auto.Checked = Preferences.AutoStart;
                    MessageBox.Show("未能更新本用户的登录启动项。", Text);
                }
            };
            pulse.Tick += delegate {
                if (RequestShow != null && RequestShow.WaitOne(0)) Reveal();
                if (++deviceCounter % 3 == 0) RefreshMicrophones();
                Check();
            };
            animate.Tick += delegate {
                if (mic != null && Visible)
                {
                    meter.CopyTo(waveform);
                    Invalidate(Box(22, 62, 472, 72));
                }
            };
            VisibleChanged += delegate { animate.Enabled = Visible && !closing; };
            Resize += delegate {
                if (started && WindowState == FormWindowState.Minimized)
                {
                    if (testing) SetMode(beforeTest, false);
                    Hide();
                }
            };
            FormClosing += ClosingWindow;
            FormClosed += delegate { Shutdown(); };
        }

        internal void InitializeTray()
        {
            IntPtr windowHandle = Handle;
            if (started) return;
            started = true;
            var menu = new ContextMenuStrip { ShowImageMargin = false };
            menu.Items.Add("打开设置", null, delegate { Reveal(); });
            trayPause = new ToolStripMenuItem("暂停监听", null, delegate { SetMode(!listening || (testing && !beforeTest), false); });
            trayTest = new ToolStripMenuItem("只测识别", null, delegate {
                Reveal();
                if (testing) SetMode(beforeTest, false); else SetMode(true, true);
            });
            trayDevices = new ToolStripMenuItem("切换麦克风");
            menu.Items.Add(trayDevices);
            var startup = new ToolStripMenuItem("登录 Windows 后自动启动", null, delegate { auto.Checked = !auto.Checked; });
            menu.Items.Add(startup);
            menu.ShowCheckMargin = true;
            menu.Opening += delegate(object sender, System.ComponentModel.CancelEventArgs e) {
                if (calibration != null) { e.Cancel = true; calibration.Activate(); return; }
                DeviceMenu(); startup.Checked = auto.Checked;
            };
            menu.Items.Add(trayPause);
            menu.Items.Add(trayTest);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("退出并释放麦克风", null, delegate { shuttingDown = true; Shutdown(); Application.ExitThread(); });
            tray = new NotifyIcon { Icon = Icon, ContextMenuStrip = menu, Text = "小唤", Visible = true };
            tray.MouseClick += delegate(object obj, MouseEventArgs ev) { if (ev.Button == MouseButtons.Left) Reveal(); };
            SystemEvents.SessionSwitch += SessionChanged;
            SystemEvents.PowerModeChanged += PowerChanged;
            finger = Microphones.Fingerprint();
            note = new StartupNote(options, Reveal);
            note.Show();
            pulse.Start();
            Check();
        }

        void Reveal()
        {
            if (closing) return;
            if (calibration != null) { calibration.Activate(); return; }
            if (note != null && !note.IsDisposed) note.Close();
            Show();
            WindowState = FormWindowState.Normal;
            Activate();
            Invalidate();
        }

        void ClosingWindow(object sender, FormClosingEventArgs e)
        {
            if (!shuttingDown && e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                if (testing) SetMode(beforeTest, false);
                FillValues();
                Hide();
            }
            else { Shutdown(); Application.ExitThread(); }
        }

        void Shutdown()
        {
            if (closing) return;
            closing = true;
            if (calibration != null) calibration.Close();
            generation++;
            SystemEvents.PowerModeChanged -= PowerChanged;
            SystemEvents.SessionSwitch -= SessionChanged;
            pulse.Stop(); animate.Stop();
            StopMic();
            if (note != null) note.Dispose();
            if (tray != null) { tray.Visible = false; tray.ContextMenuStrip.Dispose(); tray.Dispose(); tray = null; }
            if (currentIcon != null) currentIcon.Dispose();
            tips.Dispose();
            pulse.Dispose(); animate.Dispose();
        }

        void Post(Action a)
        {
            try { if (IsHandleCreated && !IsDisposed) BeginInvoke((Action)delegate { if (!closing) a(); }); }
            catch (InvalidOperationException) { }
        }

        void SessionChanged(object sender, SessionSwitchEventArgs e)
        {
            if (e.Reason == SessionSwitchReason.SessionLock || e.Reason == SessionSwitchReason.SessionUnlock)
                Post(delegate { locked = e.Reason == SessionSwitchReason.SessionLock; Interrupt(); });
        }

        void PowerChanged(object sender, PowerModeChangedEventArgs e)
        {
            if (e.Mode == PowerModes.Suspend || e.Mode == PowerModes.Resume)
                Post(delegate { sleeping = e.Mode == PowerModes.Suspend; Interrupt(); });
        }

        void Interrupt()
        {
            generation++;
            StopMic();
            if (calibration != null) calibration.Close();
            retryAfter = Now + 1200;
            if (listening) Status("暂时休眠", "解锁或唤醒电脑后会自动恢复。", false);
        }

        void Calibrate()
        {
            if (calibration != null || firing || locked || sleeping || closing) return;
            if (!SaveEdits(false)) return;
            var data = options.Copy();
            generation++;
            StopMic();
            try
            {
                var device = Microphones.All().Find(m => m.Key == data.Device);
                if (device == null)
                {
                    MessageBox.Show(this, "所选设备已断开，请换一个麦克风后再校准。", "校准读音");
                    return;
                }
                using (calibration = new CalibrationDialog(data, device.Id))
                {
                    Status("校准读音", "已暂停常规监听，校准期间不会发送快捷键。", false);
                    if (calibration.ShowDialog(this) == DialogResult.OK && !closing && !locked && !sleeping)
                    {
                        data.Validate();
                        Preferences.Save(data);
                        options = data;
                    }
                }
            }
            catch (Exception ex) { if (!closing) MessageBox.Show(this,ex.Message,"未能完成校准"); }
            finally
            {
                calibration = null;
                if (!closing && !locked && !sleeping) SetMode(listening, testing);
            }
        }

        void SetMode(bool on, bool testOnly)
        {
            generation++;
            if (testOnly && !testing) beforeTest = listening;
            testing = testOnly;
            listening = on;
            matches = 0;
            lastHit = null;
            retryAfter = 0;
            StopMic();
            if (!on) Status("已暂停", "麦克风已释放。点击「开始监听」即可恢复。", false);
            else
            {
                Status(testing ? "识别测试" : "准备中", "正在准备麦克风…", false);
                Check();
            }
        }

        void Status(string title, string detail, bool error)
        {
            bool alert = error && (!hasError || message != detail);
            state = title; message = detail; hasError = error;
            primary.Text = testing && !beforeTest ? "启用语音唤醒" : listening ? "暂停监听" : "开始监听";
            test.Text = testing ? (beforeTest ? "恢复监听" : "结束测试") : "只测识别";
            if (tray != null)
            {
                tray.Text = "小唤  ·  " + title;
                trayPause.Text = primary.Text;
                trayTest.Text = test.Text;
                if (alert && !Visible) tray.ShowBalloonTip(5000, "小唤", detail, ToolTipIcon.Warning);
            }
            liveStatus.Text = detail;
            liveStatus.ForeColor = error ? Color.FromArgb(166, 61, 27) : muted;
            Invalidate();
        }

        void StopMic()
        {
            var old = mic;
            mic = null;
            if (old != null) { try { old.Dispose(); } catch { } }
            meter.Reset();
            Array.Clear(waveform, 0, waveform.Length);
        }

        void Retry(string reason, int delay)
        {
            StopMic();
            retryAfter = Now + delay;
            Status("等待重试", reason, true);
        }

        void StartMic()
        {
            try
            {
                var current = new WakeListener();
                mic = current;
                var device = Microphones.All().Find(m => m.Key == options.Device);
                if (device == null)
                {
                    Retry("所选麦克风已断开，请重新接入或在托盘中切换设备。", 5000);
                    return;
                }
                current.DeviceId = device.Id;
                current.FirstPhrase = options.First;
                current.SecondPhrase = options.Second;
                current.ThirdPhrase = options.Third;
                current.AlternatePhrase = options.Alias;
                current.Phones = options.Phones;
                current.Threshold = new float[] { 0.95f, 0.80f, 0.60f }[options.Level];
                current.Level += v => { if (mic == current) meter.Push(v); };
                current.Woke += (word, score) => Post(delegate {
                    if (mic == current && CanRun && !firing && options.Chord(word) != null) OnWake(word);
                });
                current.Failed += err => Post(delegate {
                    if (mic == current) Retry("录音设备已断开，稍后会自动重连。", 5000);
                });
                current.Start();
                Status(testing ? "识别测试" : "正在监听",
                       testing ? "请说出一句唤醒词。测试不发按键，收起窗口结束测试。" :
                       "正在本机等待唤醒，关闭设置窗口后仍会监听。", false);
            }
            catch (Exception ex)
            {
                string reason = ex.Message;
                if (reason.Length > 39) reason = reason.Substring(0, 39) + "…";
                Retry("无法监听。请检查默认麦克风或权限。\n" + reason, 8000);
            }
        }

        async void Check()
        {
            if (checking || firing || !CanRun || Now < retryAfter) return;
            // Test mode receives levels and labels only, even during a call or cooldown.
            if (testing)
            {
                if (mic == null) StartMic();
                if (mic != null)
                {
                    string diagnostic = meter.Diagnose();
                    if (!String.IsNullOrEmpty(diagnostic))
                        Hint((lastHit == null ? "测试不发送快捷键。" : lastHit + "\n") + diagnostic, false);
                }
                return;
            }
            checking = true;
            int id = generation;
            try
            {
                bool? active = await Task.Run((Func<bool?>)ChatMic.IsActive);
                if (closing || id != generation || firing || !CanRun || Now < retryAfter) return;
                if (!guard.MayListen(active, Now))
                {
                    StopMic();
                    if (!active.HasValue) Status("等待设备", "暂时无法确认麦克风状态，已停止触发快捷键。", true);
                    else if (active.Value)
                    {
                        sent = false;
                        Status("语音使用中", "ChatGPT 正在使用麦克风，结束后自动恢复监听。", false);
                    }
                    else if (guard.InUse) Status("即将恢复", "麦克风已释放，几秒后重新开始监听。", false);
                    else Status("等待语音", "已发送 " + sentKeys + "，正在等待 ChatGPT 使用麦克风。", false);
                    return;
                }
                bool unconfirmed = sent;
                sent = false;
                if (mic == null) StartMic();
                if (unconfirmed && mic != null)
                    Status("正在监听", "未检测到语音启动，请确认登录状态和快捷键是否一致。", true);
            }
            catch (Exception) { if (!closing && id == generation) Retry("无法检查麦克风状态，稍后将重试。", 5000); }
            finally { checking = false; }
        }

        async void OnWake(string word)
        {
            if (testing)
            {
                matches++;
                lastHit = String.Format("命中 {0} 次 ·「{1}」→ {2}（未发送）", matches, word, Look.Pretty(options.Chord(word)));
                meter.RestartCheck();
                Status("识别测试", lastHit, false);
                return;
            }
            firing = true;
            int id = ++generation;
            string chord = options.Chord(word);
            bool dot = chord == options.Dot;
            bool dictation = chord == options.Dictation;
            StopMic();
            Status("已唤醒", "听到了「" + word + "」，正在准备" + (dot ? "打开 Dot。" : dictation ? "听写。" : "语音对话。"), false);
            try
            {
                // A user-defined unregistered combination must never hit a different app.
                bool appOnly = dot || dictation || VoiceHotkey.Binding(false) != chord;
                if (!VoiceHotkey.IsRunning())
                {
                    Status("正在启动", "正在打开 ChatGPT 桌面版…", false);
                    DesktopClient.Start();
                    long deadline = Now + 12000;
                    while (!VoiceHotkey.IsRunning() && Now < deadline && id == generation)
                        await Task.Delay(350);
                    if (generation != id || !CanRun) return;
                    if (!VoiceHotkey.IsRunning()) { Retry("未找到 ChatGPT 桌面版，请先打开应用。", 5000); return; }
                    await Task.Delay(4800);
                }
                if (generation != id || !CanRun) return;
                if (appOnly && !VoiceHotkey.InFront())
                {
                    using (var p = Process.Start(new ProcessStartInfo("codex://launch") { UseShellExecute = true })) { }
                    long deadline = Now + 3200;
                    while (Now < deadline && id == generation && !VoiceHotkey.InFront()) await Task.Delay(120);
                    await Task.Delay(250);
                }
                if (generation != id || !CanRun) return;
                bool? active = await Task.Run((Func<bool?>)ChatMic.IsActive);
                if (generation != id || !CanRun) return;
                if (!guard.MayListen(active, Now))
                {
                    Status("暂缓唤醒", "无法确认 ChatGPT 麦克风空闲，本次未发送快捷键。", false);
                    return;
                }
                string error = VoiceHotkey.Trigger(appOnly, chord);
                if (error != null) { Retry(error, 4500); return; }
                sentKeys = chord.Replace("Space", "空格").Replace("+", " + ");
                if (dot)
                {
                    // Dot navigation has no microphone handoff. Debounce only the wake phrase.
                    retryAfter = Now + 2400;
                    bool configured = VoiceHotkey.Binding(false,true) == chord;
                    Status("已发送按键", "已发送 " + sentKeys + (configured ? "，正在恢复监听。" : "。请在 ChatGPT 中将其绑定为「打开 Dot」。"), !configured);
                    return;
                }
                sent = true;
                guard.OnSent(Now);
                Status("等待语音", "已发送 " + sentKeys + "，正在等待 ChatGPT 使用麦克风。", false);
            }
            catch (Exception)
            {
                if (generation == id && !closing) Retry("无法启动 ChatGPT，请手动打开桌面版后再试。", 5000);
            }
            finally { firing = false; }
        }
    }
}
