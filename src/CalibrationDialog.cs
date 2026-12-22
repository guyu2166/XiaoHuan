using System;
using System.Diagnostics;
using System.Drawing;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace DotWake
{
    internal sealed class CalibrationDialog : Form
    {
        readonly Options data;
        readonly uint deviceId;
        readonly string[] phrases, pending;
        readonly ComboBox choice;
        readonly Label status;
        readonly SoftButton start, clear, save;
        readonly ProgressBar progress;
        readonly float scale;
        volatile bool closed;
        bool busy;

        int D(int n) { return (int)Math.Round(scale * n); }

        T Place<T>(T c, int x, int y, int w, int h) where T : Control
        {
            c.Bounds = new Rectangle(D(x), D(y), D(w), D(h));
            Controls.Add(c);
            return c;
        }

        Label Caption(string text, int y, int height, int size, bool bold)
        {
            return Place(new Label { Text = text, UseMnemonic = false, AutoEllipsis = true,
                TextAlign = ContentAlignment.MiddleLeft, Font = Look.Font(size * scale, bold),
                ForeColor = bold ? Look.Ink : Look.Muted }, 24, y, 424, height);
        }

        internal CalibrationDialog(Options data, uint deviceId)
        {
            this.data = data;
            this.deviceId = deviceId;
            phrases = new[] { data.First, data.Second, data.Third, data.Alias };
            pending = (string[])data.Phones.Clone();
            using (var g = Graphics.FromHwnd(IntPtr.Zero))
                scale = Math.Min(g.DpiX / 96f, Math.Max(.78f, (Screen.PrimaryScreen.WorkingArea.Height - 60) / 354f));
            AutoScaleMode = AutoScaleMode.None;
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            ShowInTaskbar = MaximizeBox = MinimizeBox = false;
            BackColor = Look.Paper;
            ForeColor = Look.Ink;
            Font = Look.Font(14 * scale, false);
            ClientSize = new Size(D(472), D(354));
            Text = "小唤  ·  校准读音";
            Caption("让小唤记住你的读法", 16, 32, 20, true);
            Caption("选择一个唤醒词，点击开始后，在 3 秒内自然地读一遍。", 50, 28, 14, false);
            choice = Place(new ComboBox { AccessibleName = "要校准的唤醒词",
                DropDownStyle = ComboBoxStyle.DropDownList, DropDownWidth = D(420) }, 24, 92, 281, 32);
            var names = new[] { "语音聊天", "语音输入", "打开 Dot", "备用叫法" };
            for (int i = 0; i < phrases.Length; i++)
                if (!String.IsNullOrWhiteSpace(phrases[i])) choice.Items.Add(names[i] + "    ·    " + phrases[i]);
            clear = Place(new SoftButton { Text = "清除此项" }, 317, 86, 131, 36);
            progress = Place(new ProgressBar { Maximum = 37, AccessibleName = "采集进度" }, 24, 142, 424, 8);
            status = Caption("", 155, 52, 14, false);
            status.AccessibleName = "校准状态";
            start = Place(new SoftButton { Text = "开始校准", Accent = true }, 24, 211, 424, 42);
            Caption("仅在本机保存发音符号。校准时不保存录音、不发送快捷键。", 256, 31, 13, false);
            var cancel = Place(new SoftButton { Text = "取消", DialogResult = DialogResult.Cancel }, 177, 294, 119, 40);
            save = Place(new SoftButton { Text = "保存校准" }, 307, 294, 141, 40);
            CancelButton = cancel;
            choice.SelectedIndexChanged += delegate { RefreshChoice(); };
            choice.SelectedIndex = 0;
            clear.Click += delegate {
                pending[choice.SelectedIndex] = null;
                RefreshChoice();
                ShowStatus("已清除此项。保存后将使用原有的默认读音。", false);
            };
            start.Click += delegate { Calibrate(); };
            save.Click += delegate {
                try
                {
                    data.Phones = (string[])pending.Clone();
                    data.Validate();
                    DialogResult = DialogResult.OK;
                }
                catch (Exception ex) { ShowStatus(ex.Message, true); }
            };
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            closed = true;
            base.OnFormClosing(e);
        }

        protected override void Dispose(bool disposing)
        {
            closed = true;
            base.Dispose(disposing);
        }

        void ShowStatus(string text, bool error)
        {
            status.ForeColor = error ? Color.FromArgb(166, 61, 27) : Look.Green;
            status.Text = text;
        }

        void RefreshChoice()
        {
            bool has = !String.IsNullOrEmpty(pending[choice.SelectedIndex]);
            progress.Value = 0;
            clear.Enabled = has;
            start.Text = has ? "重新校准" : "开始校准";
            ShowStatus(has ? "已有校准读音。你可以重新读一遍，或清除此项。" :
                             "当前使用默认读音。请在安静的环境下校准。", false);
        }

        async void Calibrate()
        {
            if (busy || closed) return;
            int slot = choice.SelectedIndex;
            busy = true;
            start.Enabled = save.Enabled = choice.Enabled = clear.Enabled = false;
            start.Text = "正在校准…";
            progress.Value = 0;
            ShowStatus("正在准备麦克风…", false);
            var updates = new Progress<int>(count => {
                if (closed || !busy) return;
                progress.Value = count;
                ShowStatus(count == 37 ? "正在本机分析发音…" :
                    "请读一遍「" + phrases[slot] + "」    ·    还剩 " + (3 - count * 80 / 1000) + " 秒", false);
            });
            try
            {
                string phones = await Task.Run(() => CapturePhrase(updates));
                if (closed) return;
                PhoneDecoder.Validate(phones);
                var candidate = data.Copy();
                candidate.Phones = (string[])pending.Clone();
                candidate.Phones[slot] = phones;
                candidate.Validate();
                pending[slot] = phones;
                ShowStatus("已取得读音。可继续选择其他口令，或保存后用「只测识别」验证。", false);
            }
            catch (Exception ex)
            {
                if (!closed) ShowStatus(ex.Message, true);
            }
            finally
            {
                busy = false;
                if (!closed)
                {
                    start.Enabled = save.Enabled = choice.Enabled = true;
                    clear.Enabled = !String.IsNullOrEmpty(pending[slot]);
                    start.Text = clear.Enabled ? "重新校准" : "开始校准";
                }
            }
        }

        string CapturePhrase(IProgress<int> updates)
        {
            // 37 frames at 80 ms each. Release the microphone before inference.
            const int size = WakeListener.Input.FrameSize;
            var frame = new float[size];
            var samples = new float[37 * size];
            var gain = new SignalGain();
            int count = 0, audible = 0;
            try
            {
                using (var input = new WakeListener.Input())
                {
                    if (closed) return null;
                    input.Open(deviceId);
                    var watch = Stopwatch.StartNew();
                    updates.Report(0);
                    while (!closed && count < 37)
                    {
                        int left = 3000 - (int)watch.ElapsedMilliseconds;
                        if (left <= 0) break;
                        if (!input.Ready.WaitOne(Math.Min(left, 60))) continue;
                        while (!closed && count < 37 && watch.ElapsedMilliseconds < 3000 && input.Read(frame))
                        {
                            double power = 0;
                            foreach (float v in frame) power += v * v;
                            if (power / size > 0.000001) audible++;
                            gain.Apply(frame);
                            Array.Copy(frame, 0, samples, count * size, size);
                            updates.Report(++count);
                        }
                    }
                }
                if (closed) return null;
                if (audible < 2)
                    throw new InvalidOperationException("声音太小。请检查静音开关，或返回设置切换唤醒麦克风。");
                updates.Report(37);
                return PhoneDecoder.Decode(samples);
            }
            finally
            {
                Array.Clear(frame, 0, frame.Length);
                Array.Clear(samples, 0, samples.Length);
            }
        }
    }
}
