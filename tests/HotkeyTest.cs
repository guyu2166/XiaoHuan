// Offline tests only. None of these calls inspect windows or send input.
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace DotWake
{
    internal static class HotkeyTest
    {
        static int checks;

        static void Assert(bool ok, string label)
        {
            checks++;
            if (!ok) throw new Exception("Hotkey test #" + checks + " failed: " + label);
        }

        static void Check(string json, bool ok)
        {
            Assert(VoiceHotkey.ParseBinding(json) == (ok ? "Ctrl+Space" : null), "binding");
        }

        static void Verify(string input, string expected, params int[] codes)
        {
            Assert(VoiceHotkey.Normalize(input) == expected, input);
            Assert(VoiceHotkey.Normalize(expected) == expected, "canonical round-trip");
            var chord = VoiceHotkey.Sequence(input);
            Assert(chord != null && chord.Length == codes.Length * 2, "length");
            for (int i = 0; i < codes.Length; i++)
            {
                var down = chord[i];
                var up = chord[chord.Length - i - 1];
                Assert(down.Type == 1 && up.Type == 1 &&
                    down.VirtualKey == codes[i] && up.VirtualKey == codes[i], "key order");
                Assert((down.Flags & 2) == 0 && up.Flags == (down.Flags | 2), "key up");
            }
            // Simulate partial insertion at every offset. Recovery must never
            // repeat key-down events, and must leave no held modifiers behind.
            for (int n = 0; n <= chord.Length; ++n)
            {
                var held = new Stack<ushort>();
                for (int i = 0; i < n; i++)
                    if ((chord[i].Flags & 2) == 0) held.Push(chord[i].VirtualKey);
                    else Assert(held.Pop() == chord[i].VirtualKey, "release order");
                foreach (var item in VoiceHotkey.PendingReleases(chord, n))
                    Assert((item.Flags & 2) != 0 && held.Pop() == item.VirtualKey, "recovery");
                Assert(held.Count == 0, "no stuck keys");
            }
        }

        internal static void Main(string[] args)
        {
            const string selected = "{\"command\":\"realtimeVoice\",\"key\":\"Ctrl+Space\"}";
            const string disabled = "{\"command\":\"realtimeVoice\",\"key\":null}";
            const string other = "{\"command\":\"composer.toggleDictation\",\"key\":\"Alt+Z\"}";
            const string clash = "{\"command\":\"other\",\"key\":\"Control+space\"}";
            Check("[" + selected + "]", true);
            Check("[" + other + "," + selected + "]", true);
            foreach (string name in new[] { "CmdOrCtrl+Space", "Control+Space", " ctrl + SPACE ", "CommandOrControl+Space" })
                Check("[" + selected.Replace("Ctrl+Space", name) + "]", true);
            foreach (string name in new[] { "Ctrl", "Space", "Ctrl+Space+V", "Ctrl++Space", "Cmd+Space", "Space+Ctrl", "" })
                Check("[" + selected.Replace("Ctrl+Space", name) + "]", false);
            Check(null, false);
            Check("invalid JSON", false);
            Check("[" + selected, false);
            Check("[]", false);
            Check("[null]", false);
            Check("[" + disabled + "]", false);
            Check("[" + other + "]", false);
            Check("[" + disabled + "," + selected + "]", false);
            Check("[" + selected + "," + selected + "]", false);
            Check("[" + selected + "," + clash + "]", false);
            Check("[" + clash + "," + selected + "]", false);
            Check(selected, false);
            Check("[" + selected.Replace("\"Ctrl+Space\"", "false") + "]", false);
            string both = "[" + selected + "," + other + "]";
            Assert(VoiceHotkey.ParseBinding(both, true) == "Alt+Z", "dictation");
            string custom = both.Replace("Alt+Z", "ctrl+shift+m").Replace("Ctrl+Space", "shift+CmdOrCtrl+k");
            Assert(VoiceHotkey.ParseBinding(custom, true) == "Ctrl+Shift+M", "custom dictation");
            Assert(VoiceHotkey.ParseBinding(custom) == "Ctrl+Shift+K", "custom voice");
            string conflict = custom.Replace("ctrl+shift+m", "Ctrl+Shift+K");
            Assert(VoiceHotkey.ParseBinding(conflict) == null &&
                VoiceHotkey.ParseBinding(conflict, true) == null, "same chord in both settings");
            foreach (string bad in new[] { null, "", "Z", "1", "F1", "Ctrl", "Ctrl+Ctrl+D", "Ctrl+CmdOrCtrl+D",
                "Ctrl+K+B", "Alt+F4", "Ctrl+Shift+F4", "Alt+Tab", "Control+Esc", "SHIFT+del",
                "Alt+Control+Delete", "Ctrl+Alt+End", "Ctrl+F0", "Ctrl+F25", "Ctrl+0x44", "Ctrl+42",
                "Ctrl+ ", "+", "Alt+Shift+Control", "Win+Space", "Ctrl+Alt+Shift+Shift+A", "Ctrl+Z,Ctrl+V" })
            {
                Assert(VoiceHotkey.Normalize(bad) == null, "reject " + bad);
                Assert(VoiceHotkey.Sequence(bad) == null, "no chord for " + bad);
            }
            Assert(Marshal.SizeOf(typeof(VoiceHotkey.Input)) == 40, "64-bit INPUT size");
            Verify("Ctrl+Space", "Ctrl+Space", 0x11, 0x20);
            Verify("alt+z", "Alt+Z", 0x12, 0x5A);
            Verify(" shift + CMDorCTRL + k ", "Ctrl+Shift+K", 0x11, 0x10, 0x4B);
            Verify("Shift+Alt+Control+空格", "Ctrl+Alt+Shift+Space", 0x11, 0x12, 0x10, 0x20);
            Verify("Alt+D9", "Alt+9", 0x12, 0x39);
            Verify("Ctrl+NumPad6", "Ctrl+NumPad6", 0x11, 0x66);
            Verify("Shift+Return", "Shift+Enter", 0x10, 0x0D);
            Verify("Control+PgUp", "Ctrl+PageUp", 0x11, 0x21);
            Verify("Ctrl+OemPeriod", "Ctrl+.", 0x11, 0xBE);
            Verify("Alt+Shift+ArrowDown", "Alt+Shift+Down", 0x12, 0x10, 0x28);
            Assert(VoiceHotkey.Sequence("Ctrl+Down")[1].Flags == 1, "extended key");
            Assert(VoiceHotkey.Sequence("Alt+Z")[1].Flags == 0, "non-extended key");
            for (int i = 1; i <= 24; i++)
                Verify("Shift+f" + i, "Shift+F" + i, 0x10, 0x6F + i);
            Console.WriteLine("PASS: {0} hotkey checks", checks);
            if (Array.IndexOf(args, "--local") >= 0)
            {
                Console.WriteLine("Binding: {0}", VoiceHotkey.Binding() ?? "(not configured)");
                Console.WriteLine("Dictation: {0}", VoiceHotkey.Binding(true) ?? "(not configured)");
                Console.WriteLine("Current session ChatGPT package found: {0}", VoiceHotkey.IsRunning());
            }
        }
    }
}
