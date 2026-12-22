using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Web.Script.Serialization;

namespace DotWake
{
    internal static class VoiceHotkey
    {
        const int MaxSize = 1024 * 1024;

        // Only known Windows virtual keys are allowed. In particular, don't parse
        // a user-provided numeric string as an arbitrary key code or key sequence.
        sealed class Button
        {
            public string Name;
            public ushort Code;
        }

        static readonly Dictionary<string, Button> Buttons =
            new Dictionary<string, Button>(StringComparer.OrdinalIgnoreCase);

        static void Register(int code, string name, params string[] aliases)
        {
            var button = new Button { Code = (ushort)code, Name = name };
            Buttons.Add(name, button);
            foreach (string alias in aliases) Buttons.Add(alias, button);
        }

        static VoiceHotkey()
        {
            for (char c = 'A'; c <= 'Z'; c++) Register(c, c.ToString());
            for (int i = 0; i < 10; i++)
            {
                Register(0x30 + i, i.ToString(), "D" + i, "Digit" + i);
                Register(0x60 + i, "NumPad" + i, "Num" + i);
            }
            for (int i = 1; i <= 24; i++) Register(0x6F + i, "F" + i);
            Register(0x08, "Backspace", "Back");
            Register(0x09, "Tab");
            Register(0x0D, "Enter", "Return");
            Register(0x1B, "Escape", "Esc");
            Register(0x20, "Space", "Spacebar", "空格", "空格键");
            Register(0x21, "PageUp", "PgUp", "Prior");
            Register(0x22, "PageDown", "PgDn", "Next");
            Register(0x23, "End");
            Register(0x24, "Home");
            Register(0x25, "Left", "ArrowLeft");
            Register(0x26, "Up", "ArrowUp");
            Register(0x27, "Right", "ArrowRight");
            Register(0x28, "Down", "ArrowDown");
            Register(0x2D, "Insert", "Ins");
            Register(0x2E, "Delete", "Del");
            Register(0x6A, "Multiply", "NumMult");
            Register(0x6B, "Add", "NumAdd");
            Register(0x6D, "Subtract", "NumSub");
            Register(0x6E, "Decimal", "NumDec");
            Register(0x6F, "Divide", "NumDiv");
            Register(0xBA, ";", "Oem1", "OemSemicolon", "Semicolon");
            Register(0xBB, "=", "OemPlus", "Equal");
            Register(0xBC, ",", "OemComma", "Comma");
            Register(0xBD, "-", "OemMinus", "Minus");
            Register(0xBE, ".", "OemPeriod", "Period");
            Register(0xBF, "/", "Oem2", "OemQuestion", "Slash");
            Register(0xC0, "\u0060", "Oem3", "OemTilde", "Backquote");
            Register(0xDB, "[", "Oem4", "OemOpenBrackets");
            Register(0xDC, "\\", "Oem5", "OemPipe", "Backslash");
            Register(0xDD, "]", "Oem6", "OemCloseBrackets");
            Register(0xDE, "'", "Oem7", "OemQuotes", "Quote");
        }

        internal static string Normalize(string keys)
        {
            if (String.IsNullOrWhiteSpace(keys) || keys.Length > 100) return null;
            string[] parts = keys.Split('+');
            if (parts.Length < 2 || parts.Length > 4) return null;
            bool ctrl = false, alt = false, shift = false;
            for (int i = 0; i < parts.Length - 1; i++)
            {
                switch (parts[i].Trim().ToLowerInvariant())
                {
                    case "ctrl": case "control": case "cmdorctrl": case "commandorcontrol":
                        if (ctrl) return null;
                        ctrl = true;
                        break;
                    case "alt":
                        if (alt) return null;
                        alt = true;
                        break;
                    case "shift":
                        if (shift) return null;
                        shift = true;
                        break;
                    default: return null;
                }
            }
            Button key;
            if (!Buttons.TryGetValue(parts[parts.Length - 1].Trim(), out key)) return null;
            // Avoid security dialogs, window switching, closing and permanent deletion.
            if ((ctrl && alt && (key.Name == "Delete" || key.Name == "End")) ||
                ((ctrl || alt) && (key.Name == "F4" || key.Name == "Escape")) ||
                (shift && key.Name == "Delete") || (alt && key.Name == "Tab")) return null;
            return (ctrl ? "Ctrl+" : "") + (alt ? "Alt+" : "") + (shift ? "Shift+" : "") + key.Name;
        }

        // Report unambiguous app bindings for display and comparison. The user's
        // selected shortcut is validated separately when it is sent.
        internal static string ParseBinding(string json, bool dictation = false, bool dot = false)
        {
            if (String.IsNullOrWhiteSpace(json) || json.Length > MaxSize) return null;
            try
            {
                var jsonReader = new JavaScriptSerializer { MaxJsonLength = MaxSize, RecursionLimit = 16 };
                object[] entries = jsonReader.DeserializeObject(json) as object[];
                if (entries == null) return null;
                string found = null;
                var other = new HashSet<string>(StringComparer.Ordinal);
                foreach (object item in entries)
                {
                    var entry = item as Dictionary<string, object>;
                    object command, key;
                    if (entry == null || !entry.TryGetValue("command", out command) ||
                        !(command is string) || !entry.TryGetValue("key", out key) ||
                        (key != null && !(key is string))) return null;
                    string normalized = Normalize(key as string);
                    if ((string)command == (dot ? "openOrbit" : dictation ? "composer.toggleDictation" : "realtimeVoice"))
                    {
                        if (found != null || normalized == null) return null;
                        found = normalized;
                    }
                    else if (normalized != null) other.Add(normalized);
                }
                return found != null && !other.Contains(found) ? found : null;
            }
            catch (ArgumentException) { return null; }
            catch (InvalidOperationException) { return null; }
            catch (FormatException) { return null; }
            catch (OverflowException) { return null; }
        }

        internal static string Binding(bool dictation = false, bool dot = false)
        {
            try
            {
                string home = Environment.GetEnvironmentVariable("CODEX_HOME");
                if (String.IsNullOrWhiteSpace(home))
                    home = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".codex");
                var file = new FileInfo(Path.Combine(home, "keybindings.json"));
                return file.Exists && file.Length <= MaxSize
                    ? ParseBinding(File.ReadAllText(file.FullName, new UTF8Encoding(false, true)), dictation, dot) : null;
            }
            catch (Exception) { return null; }
        }

        // The Win64 INPUT union starts at byte 8. Its largest member is MOUSEINPUT.
        // The executable targets x64. All fields other than the three below remain zero.
        [StructLayout(LayoutKind.Explicit, Size = 40)]
        internal struct Input
        {
            [FieldOffset(0)] public uint Type;
            [FieldOffset(8)] public ushort VirtualKey;
            [FieldOffset(12)] public uint Flags;
        }

        [DllImport("user32.dll")]
        static extern uint SendInput(uint count, [In] Input[] inputs, int size);
        [DllImport("user32.dll")]
        static extern short GetAsyncKeyState(int key);
        [DllImport("user32.dll")]
        static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")]
        static extern uint GetWindowThreadProcessId(IntPtr handle, out int pid);
        [DllImport("kernel32.dll")]
        static extern IntPtr OpenProcess(uint access, bool inherit, int pid);
        [DllImport("kernel32.dll")]
        static extern bool CloseHandle(IntPtr handle);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        static extern int GetPackageFamilyName(IntPtr process, ref uint length, StringBuilder name);
        [DllImport("user32.dll")]
        static extern IntPtr OpenInputDesktop(uint flags, bool inherit, uint access);
        [DllImport("user32.dll")]
        static extern bool CloseDesktop(IntPtr desktop);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        static extern bool GetUserObjectInformation(IntPtr handle, int index, StringBuilder value, int bytes, out int needed);

        static bool IsUnlocked()
        {
            IntPtr handle = OpenInputDesktop(0, false, 1); // DESKTOP_READOBJECTS
            if (handle == IntPtr.Zero) return false;
            try
            {
                int needed;
                var name = new StringBuilder(128);
                return GetUserObjectInformation(handle, 2, name, name.Capacity * 2, out needed) &&
                    name.ToString().Equals("Default", StringComparison.OrdinalIgnoreCase);
            }
            finally { CloseDesktop(handle); }
        }

        internal static bool IsRunning()
        {
            try { return HasPackageInSession(); }
            catch (Exception) { return false; }
        }

        internal static bool InFront()
        {
            try
            {
                int pid;
                return GetWindowThreadProcessId(GetForegroundWindow(), out pid) != 0 &&
                    pid > 0 && HasPackageInSession(pid);
            }
            catch { return false; }
        }

        static bool HasPackageInSession(int requiredPid = 0)
        {
            using (Process self = Process.GetCurrentProcess())
            {
                Process[] matches = Process.GetProcessesByName("ChatGPT");
                try
                {
                    foreach (Process app in matches)
                    {
                        IntPtr handle = IntPtr.Zero;
                        try
                        {
                            if (requiredPid != 0 && requiredPid != app.Id) continue;
                            if (app.SessionId != self.SessionId) continue;
                            handle = OpenProcess(0x1000, false, app.Id); // PROCESS_QUERY_LIMITED_INFORMATION
                            if (handle == IntPtr.Zero) continue;
                            var name = new StringBuilder(128);
                            uint length = (uint)name.Capacity;
                            if (GetPackageFamilyName(handle, ref length, name) == 0 &&
                                name.ToString() == "OpenAI.Codex_2p2nqsd0c76g0") return true;
                        }
                        catch (InvalidOperationException) { } // Process exited during enumeration.
                        finally { if (handle != IntPtr.Zero) CloseHandle(handle); }
                    }
                    return false;
                }
                finally { foreach (Process app in matches) app.Dispose(); }
            }
        }

        static Input Key(ushort vk, bool up)
        {
            bool extended = (vk >= 0x21 && vk <= 0x28) || vk == 0x2D || vk == 0x2E || vk == 0x6F;
            return new Input { Type = 1, VirtualKey = vk, Flags = (extended ? 1u : 0u) | (up ? 2u : 0u) };
        }

        // Success only means Windows accepted one chord. It does not prove the call connected.
        internal static string Trigger(bool appOnly, string keys)
        {
            try
            {
                if (IntPtr.Size != 8) return "请使用 64 位版本。";
                Input[] chord = Sequence(keys);
                if (chord == null) return "请设置有效的快捷键，例如 Ctrl + Shift + K。";
                if (!IsRunning()) return "请先打开 Windows 版 ChatGPT。";
                if (!IsUnlocked()) return "请先解锁 Windows 桌面。";
                int size = Marshal.SizeOf(typeof(Input));
                for (int i = 1; i < 255; i++)
                    if (GetAsyncKeyState(i) < 0) return "请松开键盘及鼠标按键后重试。";
                if (appOnly && !InFront()) return "请将 ChatGPT 切换到前台，再说一次唤醒词。";
                uint sent = SendInput((uint)chord.Length, chord, size);
                if (sent == chord.Length) return null;
                // Never repeat a partially sent chord. Only release the outstanding keys.
                Input[] releases = PendingReleases(chord, (int)sent);
                if (releases.Length > 0) SendInput((uint)releases.Length, releases, size);
                return "Windows 未完整接收快捷键，请检查应用权限后重试。";
            }
            catch (Exception) { return "无法确认 ChatGPT 状态或发送快捷键。"; }
        }

        internal static Input[] Sequence(string keys)
        {
            string normalized = Normalize(keys);
            if (normalized == null) return null;
            string[] parts = normalized.Split('+');
            var chord = new Input[parts.Length * 2];
            for (int i = 0; i < parts.Length; i++)
            {
                ushort code;
                switch (parts[i])
                {
                    case "Ctrl":  code = 0x11; break;
                    case "Alt":   code = 0x12; break;
                    case "Shift": code = 0x10; break;
                    default:      code = Buttons[parts[i]].Code; break;
                }
                chord[i] = Key(code, false);
                chord[chord.Length - i - 1] = Key(code, true);
            }
            return chord;
        }

        internal static Input[] PendingReleases(Input[] chord, int sent)
        {
            if (sent <= 0 || sent >= chord.Length) return new Input[0];
            int held = Math.Min(sent, chord.Length - sent);
            var releases = new Input[held];
            Array.Copy(chord, chord.Length - held, releases, 0, held);
            return releases;
        }
    }
}
