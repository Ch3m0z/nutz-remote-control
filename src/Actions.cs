// Nutz Remote Control - acciones del sistema (volumen, medios, brillo, energía, teclado, mouse)
// Compatible con C# 5 (csc de .NET Framework 4.x) y x86.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Management;
using System.Runtime.InteropServices;
using System.Threading;

namespace NutzRemote
{
    // ---------------- Core Audio (volumen exacto) ----------------
    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
    class MMDeviceEnumeratorCom { }

    [Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDeviceEnumerator
    {
        [PreserveSig] int EnumAudioEndpoints(int dataFlow, int stateMask, out IntPtr devices);
        [PreserveSig] int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice device);
    }

    [Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDevice
    {
        [PreserveSig] int Activate(ref Guid iid, int clsCtx, IntPtr activationParams, [MarshalAs(UnmanagedType.IUnknown)] out object iface);
    }

    [Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioEndpointVolume
    {
        [PreserveSig] int RegisterControlChangeNotify(IntPtr notify);
        [PreserveSig] int UnregisterControlChangeNotify(IntPtr notify);
        [PreserveSig] int GetChannelCount(out uint count);
        [PreserveSig] int SetMasterVolumeLevel(float levelDB, ref Guid ctx);
        [PreserveSig] int SetMasterVolumeLevelScalar(float level, ref Guid ctx);
        [PreserveSig] int GetMasterVolumeLevel(out float levelDB);
        [PreserveSig] int GetMasterVolumeLevelScalar(out float level);
        [PreserveSig] int SetChannelVolumeLevel(uint ch, float levelDB, ref Guid ctx);
        [PreserveSig] int SetChannelVolumeLevelScalar(uint ch, float level, ref Guid ctx);
        [PreserveSig] int GetChannelVolumeLevel(uint ch, out float levelDB);
        [PreserveSig] int GetChannelVolumeLevelScalar(uint ch, out float level);
        [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, ref Guid ctx);
        [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
    }

    static class Audio
    {
        static IAudioEndpointVolume Get()
        {
            var en = (IMMDeviceEnumerator)new MMDeviceEnumeratorCom();
            IMMDevice dev;
            Marshal.ThrowExceptionForHR(en.GetDefaultAudioEndpoint(0 /*eRender*/, 1 /*eMultimedia*/, out dev));
            Guid iid = typeof(IAudioEndpointVolume).GUID;
            object o;
            Marshal.ThrowExceptionForHR(dev.Activate(ref iid, 23 /*CLSCTX_ALL*/, IntPtr.Zero, out o));
            return (IAudioEndpointVolume)o;
        }

        public static int GetVolume()
        {
            try { float v; Get().GetMasterVolumeLevelScalar(out v); return (int)Math.Round(v * 100); }
            catch { return -1; }
        }

        public static void SetVolume(int percent)
        {
            percent = Math.Max(0, Math.Min(100, percent));
            Guid g = Guid.Empty;
            var ep = Get();
            ep.SetMasterVolumeLevelScalar(percent / 100f, ref g);
            if (percent > 0) ep.SetMute(false, ref g);
        }

        public static bool GetMute()
        {
            try { bool m; Get().GetMute(out m); return m; }
            catch { return false; }
        }
    }

    // ---------------- Brillo (WMI para laptops + DDC/CI para monitores externos) ----------------
    static class Brightness
    {
        public static int Get()
        {
            try
            {
                using (var s = new ManagementObjectSearcher("root\\WMI", "SELECT CurrentBrightness FROM WmiMonitorBrightness"))
                    foreach (ManagementObject o in s.Get())
                        return Convert.ToInt32(o["CurrentBrightness"]);
            }
            catch { }
            int v = -1;
            ForEachPhysicalMonitor(delegate(IntPtr h)
            {
                uint min, cur, max;
                if (v < 0 && Native.GetMonitorBrightness(h, out min, out cur, out max) && max > min)
                    v = (int)Math.Round((cur - min) * 100.0 / (max - min));
            });
            return v;
        }

        public static bool Set(int percent)
        {
            percent = Math.Max(0, Math.Min(100, percent));
            bool ok = false;
            try
            {
                using (var s = new ManagementObjectSearcher("root\\WMI", "SELECT * FROM WmiMonitorBrightnessMethods"))
                    foreach (ManagementObject o in s.Get())
                    {
                        o.InvokeMethod("WmiSetBrightness", new object[] { (uint)1, (byte)percent });
                        ok = true;
                    }
            }
            catch { }
            ForEachPhysicalMonitor(delegate(IntPtr h)
            {
                uint min, cur, max;
                if (Native.GetMonitorBrightness(h, out min, out cur, out max))
                    if (Native.SetMonitorBrightness(h, (uint)(min + (max - min) * percent / 100))) ok = true;
            });
            return ok;
        }

        public static void Step(int delta)
        {
            int cur = Get();
            if (cur < 0) cur = 50;
            Set(cur + delta);
        }

        delegate void MonitorAction(IntPtr hPhysical);

        static void ForEachPhysicalMonitor(MonitorAction action)
        {
            try
            {
                var handles = new List<IntPtr>();
                Native.MonitorEnumProc cb = delegate(IntPtr hMon, IntPtr hdc, IntPtr rect, IntPtr data) { handles.Add(hMon); return true; };
                Native.EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, cb, IntPtr.Zero);
                GC.KeepAlive(cb);
                foreach (var hMon in handles)
                {
                    uint n;
                    if (!Native.GetNumberOfPhysicalMonitorsFromHMONITOR(hMon, out n) || n == 0) continue;
                    var arr = new Native.PHYSICAL_MONITOR[n];
                    if (!Native.GetPhysicalMonitorsFromHMONITOR(hMon, n, arr)) continue;
                    try { foreach (var pm in arr) action(pm.hPhysicalMonitor); }
                    finally { Native.DestroyPhysicalMonitors(n, arr); }
                }
            }
            catch { }
        }
    }

    // ---------------- Entrada (teclado / mouse) ----------------
    static class Input
    {
        public const ushort VK_BACK = 0x08, VK_TAB = 0x09, VK_RETURN = 0x0D, VK_SHIFT = 0x10, VK_CONTROL = 0x11,
            VK_MENU = 0x12, VK_ESCAPE = 0x1B, VK_SPACE = 0x20, VK_PRIOR = 0x21, VK_NEXT = 0x22, VK_END = 0x23,
            VK_HOME = 0x24, VK_LEFT = 0x25, VK_UP = 0x26, VK_RIGHT = 0x27, VK_DOWN = 0x28, VK_DELETE = 0x2E,
            VK_LWIN = 0x5B, VK_F4 = 0x73, VK_F5 = 0x74, VK_F11 = 0x7A,
            VK_VOLUME_MUTE = 0xAD, VK_VOLUME_DOWN = 0xAE, VK_VOLUME_UP = 0xAF,
            VK_MEDIA_NEXT = 0xB0, VK_MEDIA_PREV = 0xB1, VK_MEDIA_STOP = 0xB2, VK_MEDIA_PLAY_PAUSE = 0xB3;

        static readonly HashSet<ushort> Extended = new HashSet<ushort> {
            VK_PRIOR, VK_NEXT, VK_END, VK_HOME, VK_LEFT, VK_UP, VK_RIGHT, VK_DOWN, VK_DELETE, VK_LWIN };

        static Native.INPUT Key(ushort vk, bool up)
        {
            var i = new Native.INPUT { type = 1 };
            i.U.ki.wVk = vk;
            i.U.ki.dwFlags = (up ? 2u : 0u) | (Extended.Contains(vk) ? 1u : 0u);
            return i;
        }

        static void Send(List<Native.INPUT> list)
        {
            if (list.Count == 0) return;
            Native.SendInput((uint)list.Count, list.ToArray(), Marshal.SizeOf(typeof(Native.INPUT)));
        }

        /// <summary>Presiona una combinación: modificadores primero, se sueltan en orden inverso.</summary>
        public static void Combo(params ushort[] keys)
        {
            var l = new List<Native.INPUT>();
            foreach (var k in keys) l.Add(Key(k, false));
            for (int i = keys.Length - 1; i >= 0; i--) l.Add(Key(keys[i], true));
            Send(l);
        }

        public static void TypeText(string text)
        {
            var l = new List<Native.INPUT>();
            foreach (char c in text)
            {
                if (c == '\n') { l.Add(Key(VK_RETURN, false)); l.Add(Key(VK_RETURN, true)); continue; }
                if (c == '\r') continue;
                for (int up = 0; up < 2; up++)
                {
                    var i = new Native.INPUT { type = 1 };
                    i.U.ki.wScan = c;
                    i.U.ki.dwFlags = 4u /*UNICODE*/ | (up == 1 ? 2u : 0u);
                    l.Add(i);
                }
            }
            Send(l);
        }

        static Native.INPUT Mouse(uint flags, int dx, int dy, int data)
        {
            var i = new Native.INPUT { type = 0 };
            i.U.mi.dx = dx; i.U.mi.dy = dy; i.U.mi.dwFlags = flags; i.U.mi.mouseData = (uint)data;
            return i;
        }

        public static void MouseMove(int dx, int dy)
        {
            Send(new List<Native.INPUT> { Mouse(0x0001, dx, dy, 0) });
        }

        public static void MouseClick(string button, bool dbl)
        {
            uint down = 0x0002, up = 0x0004;                     // izquierdo
            if (button == "right") { down = 0x0008; up = 0x0010; }
            else if (button == "middle") { down = 0x0020; up = 0x0040; }
            var l = new List<Native.INPUT>();
            for (int n = 0; n < (dbl ? 2 : 1); n++) { l.Add(Mouse(down, 0, 0, 0)); l.Add(Mouse(up, 0, 0, 0)); }
            Send(l);
        }

        public static void MouseButton(bool press)
        {
            Send(new List<Native.INPUT> { Mouse(press ? 0x0002u : 0x0004u, 0, 0, 0) });
        }

        public static void Scroll(int amount, bool horizontal)
        {
            Send(new List<Native.INPUT> { Mouse(horizontal ? 0x01000u : 0x0800u, 0, 0, amount) });
        }
    }

    // ---------------- Energía / pantalla ----------------
    static class Power
    {
        static void Later(int ms, ThreadStart a)
        {
            // Retraso para que la respuesta HTTP llegue al celular antes de ejecutar la acción
            var t = new Thread(delegate() { Thread.Sleep(ms); try { a(); } catch { } });
            t.IsBackground = true;
            t.Start();
        }

        static void Shutdown(string args)
        {
            var psi = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "shutdown.exe"), args);
            psi.CreateNoWindow = true;
            psi.UseShellExecute = false;
            Process.Start(psi);
        }

        public static void ScreenOff()
        {
            Later(400, delegate() { Native.PostMessage((IntPtr)0xFFFF, 0x0112, (IntPtr)0xF170, (IntPtr)2); });
        }

        public static void ScreenOn()
        {
            Native.SetThreadExecutionState(0x00000002 /*ES_DISPLAY_REQUIRED*/);
            Native.PostMessage((IntPtr)0xFFFF, 0x0112, (IntPtr)0xF170, (IntPtr)(-1));
            Input.MouseMove(1, 0);
            Input.MouseMove(-1, 0);
        }

        public static void Lock() { Native.LockWorkStation(); }
        public static void Sleep() { Later(800, delegate() { Native.SetSuspendState(false, false, false); }); }
        public static void Hibernate() { Later(800, delegate() { Native.SetSuspendState(true, false, false); }); }
        public static void Restart() { Later(500, delegate() { Shutdown("/r /t 0"); }); }
        public static void PowerOff() { Later(500, delegate() { Shutdown("/s /t 0"); }); }
        public static void LogOff() { Later(500, delegate() { Shutdown("/l"); }); }

        public static void ScheduleShutdown(int minutes)
        {
            minutes = Math.Max(1, Math.Min(24 * 60, minutes));
            try { Shutdown("/a"); } catch { }
            Thread.Sleep(200);
            Shutdown("/s /t " + (minutes * 60));
        }

        public static void CancelShutdown() { Shutdown("/a"); }

        static IntPtr wakeTimer = IntPtr.Zero;

        /// <summary>Suspende y programa un temporizador de reactivación (Windows despierta solo).</summary>
        public static void SleepWithWake(int minutes)
        {
            minutes = Math.Max(1, Math.Min(24 * 60, minutes));
            if (wakeTimer == IntPtr.Zero) wakeTimer = Native.CreateWaitableTimer(IntPtr.Zero, true, "NutzRemoteWakeTimer");
            long due = -(long)minutes * 60L * 10000000L; // relativo, unidades de 100 ns
            Native.SetWaitableTimer(wakeTimer, ref due, 0, IntPtr.Zero, IntPtr.Zero, true);
            Later(800, delegate() { Native.SetSuspendState(false, false, false); });
        }
    }

    // ---------------- P/Invoke ----------------
    static class Native
    {
        [StructLayout(LayoutKind.Sequential)]
        public struct MOUSEINPUT { public int dx, dy; public uint mouseData, dwFlags, time; public IntPtr dwExtraInfo; }
        [StructLayout(LayoutKind.Sequential)]
        public struct KEYBDINPUT { public ushort wVk, wScan; public uint dwFlags, time; public IntPtr dwExtraInfo; }
        [StructLayout(LayoutKind.Explicit)]
        public struct InputUnion { [FieldOffset(0)] public MOUSEINPUT mi; [FieldOffset(0)] public KEYBDINPUT ki; }
        [StructLayout(LayoutKind.Sequential)]
        public struct INPUT { public uint type; public InputUnion U; }

        [DllImport("user32.dll", SetLastError = true)]
        public static extern uint SendInput(uint n, INPUT[] inputs, int size);
        [DllImport("user32.dll")]
        public static extern bool PostMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);
        [DllImport("user32.dll")]
        public static extern bool LockWorkStation();
        [DllImport("kernel32.dll")]
        public static extern uint SetThreadExecutionState(uint flags);
        [DllImport("powrprof.dll", SetLastError = true)]
        public static extern bool SetSuspendState(bool hibernate, bool forceCritical, bool disableWakeEvent);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern IntPtr CreateWaitableTimer(IntPtr attr, bool manualReset, string name);
        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool SetWaitableTimer(IntPtr timer, ref long dueTime, int period, IntPtr completion, IntPtr arg, bool resume);

        public delegate bool MonitorEnumProc(IntPtr hMonitor, IntPtr hdc, IntPtr rect, IntPtr data);
        [DllImport("user32.dll")]
        public static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr clip, MonitorEnumProc proc, IntPtr data);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        public struct PHYSICAL_MONITOR
        {
            public IntPtr hPhysicalMonitor;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string description;
        }
        [DllImport("dxva2.dll", SetLastError = true)]
        public static extern bool GetNumberOfPhysicalMonitorsFromHMONITOR(IntPtr hMonitor, out uint count);
        [DllImport("dxva2.dll", SetLastError = true)]
        public static extern bool GetPhysicalMonitorsFromHMONITOR(IntPtr hMonitor, uint count, [Out] PHYSICAL_MONITOR[] arr);
        [DllImport("dxva2.dll", SetLastError = true)]
        public static extern bool DestroyPhysicalMonitors(uint count, PHYSICAL_MONITOR[] arr);
        [DllImport("dxva2.dll", SetLastError = true)]
        public static extern bool GetMonitorBrightness(IntPtr h, out uint min, out uint cur, out uint max);
        [DllImport("dxva2.dll", SetLastError = true)]
        public static extern bool SetMonitorBrightness(IntPtr h, uint value);
    }
}
