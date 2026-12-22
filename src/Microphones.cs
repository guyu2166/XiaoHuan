using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;

namespace DotWake
{
    // Query device metadata only. Device numbers can change after a USB reconnect.
    internal sealed class Microphones
    {
        internal readonly string Name;
        internal readonly string Key;
        internal readonly uint Id;

        private Microphones(string name, string key, uint id)
        {
            Name = name;
            Key = key;
            Id = id;
        }

        public override string ToString() { return Name; }

        internal static List<Microphones> All()
        {
            var result = new List<Microphones> { new Microphones("跟随系统默认麦克风", "", uint.MaxValue) };
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { result[0].Name };
            var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            uint count = waveInGetNumDevs();
            uint size = (uint)Marshal.SizeOf(typeof(WaveInCaps));
            for (uint i = 0; i < count; ++i)
            {
                WaveInCaps caps;
                if (waveInGetDevCapsW((UIntPtr)i, out caps, size) != 0) continue;
                string name = (caps.ProductName ?? "").Trim();
                if (name.Length == 0) name = "麦克风";
                string label = name;
                for (int n = 2; !names.Add(label); ++n) label = name + "（" + n + "）";
                string endpoint = Endpoint(i);
                string key = endpoint == null ? "name:" + name : "endpoint:" + endpoint;
                string unique = key;
                for (int n = 2; !keys.Add(unique); ++n) unique = key + "#" + n;
                result.Add(new Microphones(label, unique, i));
            }
            uint preferred, flags;
            // DRVM_MAPPER_PREFERRED_GET only queries the current waveIn mapper.
            if (PreferredInput(new IntPtr(-1), 0x2015, out preferred, out flags) == 0)
            {
                var match = result.Find(m => m.Id == preferred && m.Id != uint.MaxValue);
                if (match != null) result[0] = new Microphones("系统默认 · " + match.Name, "", uint.MaxValue);
            }
            return result;
        }

        // Include waveIn indexes, labels, endpoint identity, and both general-purpose default
        // capture roles. Windows can switch the default without changing the available list.
        internal static string Fingerprint()
        {
            var state = new StringBuilder();
            foreach (var item in All())
                state.Append(item.Id).Append('\0').Append(item.Name).Append('\0').Append(item.Key).Append('\0');
            IMMDeviceEnumerator enumerator = null;
            try
            {
                enumerator = (IMMDeviceEnumerator)new MMDeviceEnumerator();
                state.Append(DefaultId(enumerator, 0)).Append('\0').Append(DefaultId(enumerator, 1));
            }
            catch (COMException) { } // Audio service may be restarting.
            finally { if (enumerator != null) Marshal.ReleaseComObject(enumerator); }
            return state.ToString();
        }

        static string DefaultId(IMMDeviceEnumerator enumerator, int role)
        {
            IMMDevice device = null;
            IntPtr value = IntPtr.Zero;
            try
            {
                if (enumerator.GetDefaultAudioEndpoint(1, role, out device) != 0 ||
                    device == null || device.GetId(out value) != 0) return "";
                return Marshal.PtrToStringUni(value) ?? "";
            }
            finally
            {
                if (value != IntPtr.Zero) Marshal.FreeCoTaskMem(value);
                if (device != null) Marshal.ReleaseComObject(device);
            }
        }

        static string Endpoint(uint id)
        {
            const uint queryId = 0x0800 + 17, querySize = 0x0800 + 18; // mmddk.h
            uint bytes;
            if (waveInMessageSize((UIntPtr)id, querySize, out bytes, UIntPtr.Zero) != 0 ||
                bytes < 4 || bytes > 65536 || (bytes & 1) != 0) return null;
            IntPtr data = Marshal.AllocHGlobal((int)bytes);
            try
            {
                if (waveInMessage((UIntPtr)id, queryId, data, (UIntPtr)bytes) != 0) return null;
                string value = Marshal.PtrToStringUni(data, (int)(bytes / 2));
                int end = value.IndexOf('\0');
                return end > 0 ? value.Substring(0, end) : null;
            }
            finally { Marshal.FreeHGlobal(data); }
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct WaveInCaps
        {
            public ushort Manufacturer, Product;
            public uint Version;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string ProductName;
            public uint Formats;
            public ushort Channels, Reserved;
        }

        [DllImport("winmm.dll")] static extern uint waveInGetNumDevs();
        [DllImport("winmm.dll", EntryPoint = "waveInMessage", ExactSpelling = true)]
        static extern uint PreferredInput(IntPtr id, uint message, out uint index, out uint flags);
        [DllImport("winmm.dll", ExactSpelling = true)]
        static extern uint waveInGetDevCapsW(UIntPtr id, out WaveInCaps caps, uint size);
        [DllImport("winmm.dll", EntryPoint = "waveInMessage", ExactSpelling = true)]
        static extern uint waveInMessageSize(UIntPtr id, uint message, out uint bytes, UIntPtr unused);
        [DllImport("winmm.dll")] static extern uint waveInMessage(UIntPtr id, uint message, IntPtr data, UIntPtr bytes);

        [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
        class MMDeviceEnumerator { }

        [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMMDeviceEnumerator
        {
            void EnumAudioEndpoints(int flow, uint mask, out IntPtr devices);
            [PreserveSig] int GetDefaultAudioEndpoint(int flow, int role, out IMMDevice device);
        }

        [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMMDevice
        {
            void Activate(ref Guid id, uint context, IntPtr parameters, out IntPtr result);
            void OpenPropertyStore(uint access, out IntPtr store);
            [PreserveSig] int GetId(out IntPtr id);
        }
    }
}
