using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace DotWake
{
    // Read only. This opens the session manager, never an audio stream.
    // Poll from a worker thread. null means neither source was usable.
    internal static class ChatMic
    {
        private const string ConsentPath =
            @"Software\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\microphone\OpenAI.Codex_2p2nqsd0c76g0";
        private static readonly object Sync = new object();
        private static readonly int Self = CurrentPid();

        private static int CurrentPid()
        {
            using (var process = Process.GetCurrentProcess()) return process.Id;
        }

        internal static bool? IsActive()
        {
            // Keep any overlapping polling and pre-shortcut checks from sharing RCWs.
            lock (Sync)
            {
                bool? sessions = CaptureSessions();
                if (sessions == true) return true;
                bool? consent = ConsentActivity();
                if (consent == true) return true;
                return sessions ?? consent;
            }
        }

        internal static bool? UsageTimes(object start, object stop)
        {
            if (!(start is long) || !(stop is long)) return null;
            long begin = (long)start, end = (long)stop;
            if (begin <= 0 || end < 0) return null;
            return end < begin;
        }

        private static bool? ConsentActivity()
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(ConsentPath, false))
                {
                    if (key == null) return null;
                    object start = key.GetValue("LastUsedTimeStart");
                    bool? usage = UsageTimes(start, key.GetValue("LastUsedTimeStop"));
                    if (usage != true) return usage;
                    // A crash may leave an old "in use" marker. Only an app
                    // instance that predates that marker could still own it.
                    var clients = Process.GetProcessesByName("ChatGPT");
                    try
                    {
                        foreach (Process client in clients)
                            if (client.StartTime.ToFileTimeUtc() <= (long)start) return true;
                        return false;
                    }
                    catch (Exception) { return true; }
                    finally { foreach (Process client in clients) client.Dispose(); }
                }
            }
            catch (Exception) { return null; }
        }

        private static bool? CaptureSessions()
        {
            IMMDeviceEnumerator enumerator = null;
            IMMDeviceCollection devices = null;
            try
            {
                enumerator = (IMMDeviceEnumerator)new MMDeviceEnumerator();
                enumerator.EnumAudioEndpoints(1, 1, out devices); // eCapture, DEVICE_STATE_ACTIVE
                uint count;
                devices.GetCount(out count);
                bool complete = true;
                for (uint i = 0; i < count; i++)
                {
                    IMMDevice device = null;
                    try
                    {
                        devices.Item(i, out device);
                        if (OnDevice(device, ref complete)) return true;
                    }
                    // A USB endpoint might be disconnected during enumeration.
                    catch (Exception) { complete = false; }
                    finally { Release(device); }
                }
                return complete ? (bool?)false : null;
            }
            catch (Exception) { return null; }
            finally { Release(devices); Release(enumerator); }
        }

        private static bool OnDevice(IMMDevice device, ref bool complete)
        {
            Guid id = typeof(IAudioSessionManager2).GUID;
            IAudioSessionManager2 manager = null;
            IAudioSessionEnumerator sessions = null;
            try
            {
                device.Activate(ref id, 23, IntPtr.Zero, out manager); // CLSCTX_ALL
                manager.GetSessionEnumerator(out sessions);
                int count;
                sessions.GetCount(out count);
                for (int i = 0; i < count; i++)
                {
                    IAudioSessionControl session = null;
                    try
                    {
                        sessions.GetSession(i, out session);
                        int state;
                        session.GetState(out state);
                        if (state != 1) continue; // AudioSessionStateActive
                        uint pid;
                        ((IAudioSessionControl2)session).GetProcessId(out pid);
                        if (pid == 0 || pid == Self || pid > int.MaxValue) continue;
                        using (Process process = Process.GetProcessById((int)pid))
                        {
                            if (String.Equals(process.ProcessName, "ChatGPT", StringComparison.OrdinalIgnoreCase))
                                return true;
                        }
                    }
                    catch (ArgumentException) { } // Process has already exited.
                    catch (Exception) { complete = false; }
                    finally { Release(session); }
                }
                return false;
            }
            finally { Release(sessions); Release(manager); }
        }

        private static void Release(object instance)
        {
            if (instance != null) Marshal.ReleaseComObject(instance);
        }

        // Vtable order from the Windows SDK mmdeviceapi.h and audiopolicy.h.
        // Only the slots through the last method used here are needed.
        [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
        private class MMDeviceEnumerator { }

        [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMDeviceEnumerator
        {
            void EnumAudioEndpoints(int flow, uint mask, out IMMDeviceCollection devices);
        }

        [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMDeviceCollection
        {
            void GetCount(out uint count);
            void Item(uint index, out IMMDevice device);
        }

        [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMDevice
        {
            void Activate(ref Guid iid, uint context, IntPtr parameters, out IAudioSessionManager2 manager);
        }

        [ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IAudioSessionManager2
        {
            void GetAudioSessionControl(IntPtr id, uint flags, out IntPtr control);
            void GetSimpleAudioVolume(IntPtr id, uint flags, out IntPtr volume);
            void GetSessionEnumerator(out IAudioSessionEnumerator sessions);
        }

        [ComImport, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IAudioSessionEnumerator
        {
            void GetCount(out int count);
            void GetSession(int index, out IAudioSessionControl session);
        }

        [ComImport, Guid("F4B1A599-7266-4319-A8CA-E70ACB11E8CD"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IAudioSessionControl
        {
            void GetState(out int state);
        }

        [ComImport, Guid("BFB7FF88-7239-4FC9-8FA2-07C950BE9C6D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IAudioSessionControl2
        {
            void GetState(out int state);
            void GetDisplayName(out IntPtr name);
            void SetDisplayName(IntPtr name, IntPtr context);
            void GetIconPath(out IntPtr path);
            void SetIconPath(IntPtr path, IntPtr context);
            void GetGroupingParam(out Guid id);
            void SetGroupingParam(ref Guid id, IntPtr context);
            void RegisterAudioSessionNotification(IntPtr callback);
            void UnregisterAudioSessionNotification(IntPtr callback);
            void GetSessionIdentifier(out IntPtr value);
            void GetSessionInstanceIdentifier(out IntPtr value);
            void GetProcessId(out uint id);
        }
    }
}
