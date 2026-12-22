using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace DotWake
{
    internal sealed class StartupNote : Form
    {
        readonly Timer timeout = new Timer { Interval = 8500 };
        readonly Options options;
        readonly float scale;
        readonly Font heading,bold;
        int D(int v) { return (int)Math.Round(v*scale); }
        Rectangle R(int x,int y,int w,int h) { return new Rectangle(D(x),D(y),D(w),D(h)); }
        protected override bool ShowWithoutActivation { get { return true; } }
        protected override CreateParams CreateParams
        {
            get
            {
                var c=base.CreateParams;
                c.ExStyle |= 0x08000000 | 0x80; // NOACTIVATE, TOOLWINDOW
                c.ClassStyle |= 0x20000;
                return c;
            }
        }
        internal StartupNote(Options data,Action settings)
        {
            options=data;
            FormBorderStyle=FormBorderStyle.None;
            StartPosition=FormStartPosition.Manual;
            ShowInTaskbar=false;
            TopMost=true;
            BackColor=Color.White;
            DoubleBuffered=true;
            Text="小唤正在运行";
            var work=Screen.PrimaryScreen.WorkingArea;
            using(var g=Graphics.FromHwnd(IntPtr.Zero)) scale=Math.Min(g.DpiX/96f,(work.Width-36)/374f);
            ClientSize=new Size(D(374),D(229));
            Location=new Point(work.Right-Width-D(15),work.Bottom-Height-D(15));
            Font=Look.Font(13*scale,false);
            bold=Look.Font(14*scale,true);
            heading=Look.Font(17*scale,true);
            var open=new SoftButton { Text="打开设置", Bounds=R(251,179,105,36), Accent=true };
            open.Click+=delegate { settings(); };
            var dismiss=new SoftButton { Text="知道了", Bounds=R(161,179,82,36) };
            dismiss.Click+=delegate { Close(); };
            Controls.Add(open); Controls.Add(dismiss);
            timeout.Tick+=delegate { Close(); };
            Shown+=delegate { timeout.Start(); };
        }
        protected override void Dispose(bool disposing)
        {
            if (disposing) { timeout.Dispose(); bold.Dispose(); heading.Dispose(); }
            base.Dispose(disposing);
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            var g=e.Graphics;
            g.SmoothingMode=SmoothingMode.AntiAlias;
            using(var b=new SolidBrush(Look.Green))g.FillRectangle(b,R(0,0,374,4));
            Art.Draw(g,R(17,16,41,41),options.ArtId);
            Look.Text(g,"我在这里！小唤已在后台运行",heading,Look.Ink,R(68,14,301,29),false);
            Look.Text(g,"右键点击托盘图标就能修改设置。",Font,Look.Muted,R(68,42,300,22),false);
            Look.Card(g,R(18,75,337,93),D(9),Look.Paper,Look.Edge);
            Look.Text(g,"想语音聊天，说",Font,Look.Muted,R(33,81,110,25),false);
            Look.Text(g,options.First,bold,Look.Green,R(146,81,195,25),false);
            Look.Text(g,"想语音输入，说",Font,Look.Muted,R(33,109,110,25),false);
            Look.Text(g,options.Second,bold,Look.Green,R(146,109,195,25),false);
            Look.Text(g,"想打开 Dot，说",Font,Look.Muted,R(33,137,110,25),false);
            Look.Text(g,options.Third+(options.Alias.Length>0?"  或  "+options.Alias:""),bold,Look.Green,R(146,137,195,25),false);
            Look.Text(g,"唤醒词仅在本机识别",Font,Look.Muted,R(19,178,138,38),false);
        }
    }
}
