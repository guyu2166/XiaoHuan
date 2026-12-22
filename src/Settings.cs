using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace DotWake
{
    internal static class Look
    {
        internal static readonly Color Ink = Color.FromArgb(24, 47, 50);
        internal static readonly Color Green = Color.FromArgb(0, 111, 99);
        internal static readonly Color Muted = Color.FromArgb(72, 99, 103);
        internal static readonly Color Pale = Color.FromArgb(222, 246, 238);
        internal static readonly Color Edge = Color.FromArgb(212, 225, 222);
        internal static readonly Color Paper = Color.FromArgb(247, 250, 249);
        internal static Font Font(float pixels, bool bold)
        {
            return new Font("Microsoft YaHei UI", pixels, bold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel);
        }
        internal static void Card(Graphics g, Rectangle r, int radius, Color bg, Color border)
        {
            int d = radius * 2;
            using (var path = new GraphicsPath())
            using (var fill = new SolidBrush(bg))
            using (var pen = new Pen(border, Math.Max(1,radius/9f)))
            {
                path.AddArc(r.Left, r.Top, d,d,180,90);
                path.AddArc(r.Right-d, r.Top, d,d,270,90);
                path.AddArc(r.Right-d, r.Bottom-d, d,d,0,90);
                path.AddArc(r.Left, r.Bottom-d, d,d,90,90);
                path.CloseFigure(); g.FillPath(fill, path); g.DrawPath(pen,path);
            }
        }
        internal static void Text(Graphics g, string text, Font font, Color color, Rectangle box, bool center)
        {
            TextRenderer.DrawText(g,text,font,box,color,TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix |
                TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis |
                (center ? TextFormatFlags.HorizontalCenter : TextFormatFlags.Left));
        }
        internal static string Pretty(string keys)
        {
            return keys.Replace("Space","空格").Replace("+"," + ");
        }
    }

    internal sealed class SoftButton : Button
    {
        internal bool Accent, Selected;
        internal int ArtId = -1;
        bool hovering;
        internal SoftButton()
        {
            FlatStyle = FlatStyle.Flat;
            FlatAppearance.BorderSize = 0;
            Cursor = Cursors.Hand;
            DoubleBuffered = true;
        }
        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); hovering = true; Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hovering = false; Invalidate(); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Parent.BackColor);
            Color bg = Accent ? (hovering ? Color.FromArgb(0,85,74) : Look.Green) :
                     (Selected || hovering ? Look.Pale : Color.White);
            Look.Card(g, new Rectangle(1,1,Width-3,Height-3), Math.Max(4,Height/5), bg,
                Accent || Selected || Focused ? Look.Green : Look.Edge);
            if (ArtId >= 0)
            {
                int inset = (int)(Height*.16);
                Art.Draw(g,new Rectangle((Width-Height)/2 + inset, inset,Height-2*inset,Height-2*inset),ArtId);
            }
            else Look.Text(g,Text,Font,Accent ? Color.White : Look.Ink,ClientRectangle,true);
            if (Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(g,Rectangle.Inflate(ClientRectangle,-5,-5));
        }
    }

    internal sealed partial class Dashboard
    {
        readonly Color muted = Look.Muted;
        SoftButton primary, test, save;
        readonly SoftButton[] choices = new SoftButton[6];
        CheckBox auto;
        TextBox first,second,third,alias,key1,key2,key3;
        ComboBox devices,sense;
        Label liveStatus;
        readonly ToolTip tips = new ToolTip();
        Font titleFont,labelFont,smallFont;
        bool resetCalibration;
        int artIndex;
        Icon currentIcon;
        float scale;
        int D(int px) { return (int)Math.Round(px * scale); }
        Rectangle Box(int x,int y,int w,int h) { return new Rectangle(D(x),D(y),D(w),D(h)); }

        T Put<T>(T widget,int x,int y,int w,int h,string label) where T:Control
        {
            widget.AccessibleName = label;
            widget.Bounds = Box(x,y,w,h);
            Controls.Add(widget);
            return widget;
        }

        SoftButton ActionButton(string text,int x,int y,int width,bool accent)
        {
            return Put(new SoftButton { Text=text, Font=labelFont, Accent=accent },x,y,width,42,text);
        }

        TextBox Field(int x,int y,int w, string label, bool chord)
        {
            var field = Put(new TextBox { BorderStyle = BorderStyle.None, ForeColor = Look.Ink,
                BackColor=Color.White, MaxLength=chord?50:32, ReadOnly=chord, ShortcutsEnabled=!chord },x+10,y+8,w-20,25,label);
            if (chord)
            {
                field.Cursor=Cursors.Hand;
                field.ImeMode=ImeMode.Disable;
                tips.SetToolTip(field,"点击后按下组合键，也可以从 ChatGPT 读取。");
                field.KeyDown += delegate(object sender,KeyEventArgs e) {
                    e.SuppressKeyPress = true;
                    if (e.KeyCode == Keys.ControlKey || e.KeyCode == Keys.Menu || e.KeyCode == Keys.ShiftKey) return;
                    string key = VoiceHotkey.Normalize((e.Control?"Ctrl+":"")+(e.Alt?"Alt+":"")+
                                                        (e.Shift?"Shift+":"")+e.KeyCode);
                    if (key != null) { field.Text=Look.Pretty(key); field.SelectAll(); }
                    else Hint("请使用 Ctrl、Alt 或 Shift 搭配字母、数字或功能键。",true);
                };
            }
            field.Enter += delegate { Invalidate(); };
            field.Leave += delegate { Invalidate(); };
            return field;
        }

        void LayoutWindow(bool preview)
        {
            AutoScaleMode = AutoScaleMode.None;
            using (var g = Graphics.FromHwnd(IntPtr.Zero))
                scale = Math.Min(g.DpiX / 96f, Math.Max(.76f,(Screen.PrimaryScreen.WorkingArea.Height-58)/689f));
            Font=Look.Font(14*scale,false);
            titleFont=Look.Font(21*scale,true);
            labelFont=Look.Font(14*scale,true);
            smallFont=Look.Font(13*scale,false);
            Text="小唤  ·  语音唤醒设置";
            BackColor=Look.Paper;
            ForeColor=Look.Ink;
            DoubleBuffered=true;
            FormBorderStyle=FormBorderStyle.FixedSingle;
            StartPosition=FormStartPosition.CenterScreen;
            MaximizeBox=false;
            ClientSize=new Size(D(516),D(689));
            liveStatus=Put(new Label { AutoEllipsis=true,TextAlign=ContentAlignment.MiddleLeft,
                Font=smallFont, ForeColor=muted,Text=message, UseMnemonic=false },24,133,468,44,"语音状态");
            var train=Put(new SoftButton { Text="校准读音",Font=labelFont },261,15,102,35,"校准读音");
            train.Click+=delegate { Calibrate(); };
            tips.SetToolTip(train,"保存当前设置后，逐条学习你的读音。仅保存发音符号。");
            first=Field(116,216,174,"聊天唤醒词",false);
            key1=Field(302,216,178,"聊天快捷键",true);
            second=Field(116,261,174,"听写唤醒词",false);
            key2=Field(302,261,178,"听写快捷键",true);
            third=Field(116,306,174,"打开 Dot 唤醒词",false);
            key3=Field(302,306,178,"打开 Dot 快捷键",true);
            alias=Field(116,351,174,"Dot 备用唤醒词，可以留空",false);
            tips.SetToolTip(first,"支持常用中英文。建议选择读音差别明显的短语。");
            tips.SetToolTip(third,"请在 ChatGPT 桌面版中为「打开 Dot」设置相同的快捷键。");
            tips.SetToolTip(alias,"可选的第二种叫法。留空即只使用上面的 Dot 唤醒词。");
            tips.SetToolTip(second,"识别后会尝试切回 ChatGPT，开启当前聊天的听写。");
            var sync=Put(new LinkLabel { Text="读取 ChatGPT 快捷键",LinkColor=Look.Green, BackColor=Color.White,
                ActiveLinkColor=Look.Ink, Font=smallFont, TextAlign=ContentAlignment.MiddleRight,
                LinkBehavior=LinkBehavior.HoverUnderline },322,391,158,27,"读取 ChatGPT 快捷键");
            sync.Click+=delegate {
                var a=VoiceHotkey.Binding(false); var b=VoiceHotkey.Binding(true);
                if(a!=null) key1.Text=Look.Pretty(a);
                if(b!=null) key2.Text=Look.Pretty(b);
                var c=VoiceHotkey.Binding(false,true);
                if(c!=null) key3.Text=Look.Pretty(c);
                Hint(a==null || b==null ? "部分绑定无法读取，请检查 ChatGPT 快捷键设置。" :
                    c==null ? "已读取聊天和听写快捷键。ChatGPT 尚未绑定「打开 Dot」。" :
                    "已读取桌面版的三组快捷键，点击「保存设置」生效。", a==null || b==null || c==null);
            };
            devices=Put(new ComboBox { DropDownStyle=ComboBoxStyle.DropDownList, DropDownWidth=D(450) },23,456,308,34,"唤醒麦克风");
            sense=Put(new ComboBox { DropDownStyle=ComboBoxStyle.DropDownList },345,456,148,34,"灵敏度");
            sense.Items.AddRange(new object[]{"低 · 少误唤醒","标准","高 · 适合轻声"});
            tips.SetToolTip(devices,"这里只设置小唤使用的麦克风。通话和听写的设备由 ChatGPT 选择。");
            devices.DropDown += delegate { PopulateDevices(SelectedDeviceKey()); };
            devices.SelectionChangeCommitted += delegate {
                if (!testing) { Hint("点击「保存设置」或「只测识别」使用所选麦克风。",false); return; }
                var device=devices.SelectedItem as Microphones;
                if (device!=null) SelectMicrophone(device);
            };
            sense.SelectionChangeCommitted += delegate {
                if (testing) SaveEdits(true);
            };
            for(int i=0;i<6;i++)
            {
                int slot=i;
                var button=Put(new SoftButton { ArtId=i },111+65*i,502,56,47,Art.Names[i]);
                choices[i]=button;
                tips.SetToolTip(button,Art.Names[i]);
                button.Click+=delegate { SelectArt(slot); };
            }
            auto=Put(new CheckBox { Text="登录 Windows 后自动启动", AutoSize=false, Checked=!preview && Preferences.AutoStart },23,560,269,31,"登录后自动启动");
            var reset=Put(new LinkLabel { Text="恢复默认设置",LinkColor=Look.Green,
                Font=smallFont,TextAlign=ContentAlignment.MiddleRight, LinkBehavior=LinkBehavior.HoverUnderline },349,560,143,31,"恢复默认值");
            reset.Click+=delegate { FillValues(new Options()); resetCalibration=true; Hint("保存后将恢复默认值并清除校准。登录启动项保持不变。",false); };
            primary=ActionButton("暂停监听",22,603,144,false);
            test=ActionButton("只测识别",177,603,142,false);
            save=ActionButton("保存设置",330,603,164,true);
            tips.SetToolTip(test,"保存当前三组设置并进入测试，只确认口令，不发送快捷键。");
            FillValues();
            ApplyIcon();
        }

        void Hint(string text,bool error)
        {
            liveStatus.Text=text;
            liveStatus.ForeColor=error ? Color.FromArgb(169,64,27) : Look.Green;
        }

        void SelectArt(int index)
        {
            artIndex=index;
            for(int i=0;i<choices.Length;i++) { choices[i].Selected=i==index; choices[i].Invalidate(); }
        }

        void ApplyIcon()
        {
            var old=currentIcon;
            currentIcon=Art.Make(options.ArtId);
            Icon=currentIcon;
            if(tray!=null) tray.Icon=currentIcon;
            if(old!=null) old.Dispose();
            Invalidate();
        }

        void FillValues() { resetCalibration=false; FillValues(options); }
        void FillValues(Options data)
        {
            first.Text=data.First; second.Text=data.Second;
            third.Text=data.Third; alias.Text=data.Alias;
            key3.Text=Look.Pretty(data.Dot);
            key1.Text=Look.Pretty(data.Voice); key2.Text=Look.Pretty(data.Dictation);
            sense.SelectedIndex=data.Level;
            PopulateDevices(data.Device);
            SelectArt(data.ArtId);
        }

        bool SaveEdits(bool restart)
        {
            try
            {
                var dev=devices.SelectedItem as Microphones;
                var data=new Options { First=first.Text, Second=second.Text, Voice=key1.Text, Dictation=key2.Text,
                    Third=third.Text, Alias=alias.Text, Dot=key3.Text,
                    Device=dev==null ? options.Device : dev.Key, DeviceName=dev==null ? options.DeviceName : dev.Name,
                    Level=sense.SelectedIndex, ArtId=artIndex };
                if (!resetCalibration) data.KeepPronunciations(options);
                data.Validate();
                if ((data.Voice!=options.Voice && VoiceHotkey.Binding(false)!=data.Voice) ||
                    (data.Dictation!=options.Dictation && VoiceHotkey.Binding(true)!=data.Dictation) ||
                    (data.Dot!=options.Dot && VoiceHotkey.Binding(false,true)!=data.Dot))
                {
                    if (MessageBox.Show(this,"你选择的组合键与当前 ChatGPT 设置不同。小唤只会发送按键，不会改动 ChatGPT。请在桌面版中设置相同的快捷键，避免触发其他操作。\n\n仍要保存吗？",
                        "检查快捷键",MessageBoxButtons.YesNo,MessageBoxIcon.Information,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)
                        return false;
                }
                Preferences.Save(data);
                options=data;
                FillValues();
                ApplyIcon();
                if (restart)
                {
                    SetMode(listening,testing);
                    if (!listening) Hint("已保存。恢复监听后，新设置将生效。",false);
                    else if (!testing) Hint("已保存，正在应用唤醒设置。",false);
                }
                return true;
            }
            catch(Exception ex)
            {
                MessageBox.Show(this,ex.Message,"请检查设置",MessageBoxButtons.OK,MessageBoxIcon.Information);
                return false;
            }
        }

        string SelectedDeviceKey()
        {
            var item=devices.SelectedItem as Microphones;
            return item == null ? options.Device : item.Key;
        }

        void PopulateDevices(string key)
        {
            var list=Microphones.All();
            devices.BeginUpdate();
            devices.Items.Clear();
            foreach(var item in list) devices.Items.Add(item);
            int i=list.FindIndex(m=>m.Key==key);
            if (i<0) i=devices.Items.Add("已断开 · " + options.DeviceName);
            devices.SelectedIndex=i;
            devices.EndUpdate();
        }

        void SelectMicrophone(Microphones device)
        {
            options.Device=device.Key;
            options.DeviceName=device.Name;
            SetMode(listening,testing);
            try { Preferences.Save(options); }
            catch { Status("存储异常","当前麦克风选择仅对本次运行有效。",true); }
        }

        void DeviceMenu()
        {
            trayDevices.DropDownItems.Clear();
            foreach (var item in Microphones.All())
            {
                var current=item;
                trayDevices.DropDownItems.Add(new ToolStripMenuItem(current.Name.Replace("&","&&"),null,delegate {
                    SelectMicrophone(current);
                    PopulateDevices(current.Key);
                }) { Checked=current.Key==options.Device });
            }
        }

        void RefreshMicrophones()
        {
            if (sleeping || locked) return;
            string updated=Microphones.Fingerprint();
            if (updated==finger) return;
            finger=updated;
            if (!devices.DroppedDown) PopulateDevices(SelectedDeviceKey());
            if (CanRun && !firing)
            {
                StopMic();
                retryAfter=Now+600;
                Status("切换设备","正在重新连接所选麦克风。",false);
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            var g=e.Graphics;
            g.SmoothingMode=SmoothingMode.AntiAlias;
            Art.Draw(g,Box(22,14,36,36),options.ArtId);
            Look.Text(g,"小唤",titleFont,Look.Ink,Box(68,12,75,40),false);
            Look.Text(g,"本地唤醒  1.2.0",smallFont,muted,Box(128,14,130,40),false);
            Look.Card(g,Box(377,18,116,28),D(14),hasError?Color.MistyRose:Look.Pale,hasError?Color.MistyRose:Look.Pale);
            Look.Text(g,state,smallFont,hasError?Color.Maroon:Look.Green,Box(377,18,116,28),true);
            Look.Card(g,Box(23,63,470,69),D(13),Look.Ink,Look.Ink);
            DrawWave(g);
            Look.Card(g,Box(23,180,470,243),D(13),Color.White,Look.Edge);
            Look.Text(g,"功能",smallFont,muted,Box(37,186,80,25),false);
            Look.Text(g,"唤醒词",smallFont,muted,Box(117,186,114,25),false);
            Look.Text(g,"快捷键  ·  点击后按键",smallFont,muted,Box(303,186,178,25),false);
            Look.Text(g,"语音聊天",labelFont,Look.Ink,Box(37,216,79,36),false);
            Look.Text(g,"语音输入",labelFont,Look.Ink,Box(37,261,79,36),false);
            Look.Text(g,"打开 Dot",labelFont,Look.Ink,Box(37,306,79,36),false);
            Look.Text(g,"备用叫法",smallFont,muted,Box(37,351,79,36),false);
            Look.Text(g,"共用上方的 Dot 快捷键",smallFont,muted,Box(303,351,176,36),false);
            foreach (var c in new[]{ first,second,key1,key2,third,alias,key3 })
                if (c!=null) Look.Card(g,new Rectangle(c.Left-D(10),c.Top-D(8),c.Width+D(20),D(36)),
                    D(7),Color.White,c.Focused?Look.Green:Look.Edge);
            Look.Text(g,"快捷键请与 ChatGPT 桌面版保持一致",smallFont,muted,Box(37,391,277,27),false);
            Look.Text(g,"唤醒麦克风",labelFont,Look.Ink,Box(23,428,252,26),false);
            Look.Text(g,"识别灵敏度",labelFont,Look.Ink,Box(345,428,150,26),false);
            Look.Text(g,"托盘图标",labelFont,Look.Ink,Box(23,500,85,48),false);
            Look.Text(g,"唤醒词在本机识别，不保存录音。右键托盘图标可退出。",smallFont,muted,Box(20,648,476,33),true);
        }

        void DrawWave(Graphics g)
        {
            using(var p=new Pen(Color.FromArgb(112,234,204),Math.Max(2,D(3))))
            {
                p.StartCap=p.EndCap=LineCap.Round;
                for(int i=0;i<waveform.Length;i++)
                {
                    int level=waveform[i];
                    float amp=(float)((.5+Math.Min(25,level*.39))*scale);
                    float pos=(float)((48+6*i)*scale);
                    p.Color=level>0 ? Color.FromArgb(144+Math.Min(111,level*3),107,244,203) : Color.FromArgb(118,164,163);
                    g.DrawLine(p,pos,D(97)-amp,pos,D(97)+amp);
                }
            }
        }
    }
}
