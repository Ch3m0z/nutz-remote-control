// Nutz Remote Control - punto de entrada, configuración, inicio con Windows, red
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace NutzRemote
{
    sealed class Config
    {
        public int Port = 8765;
        public string Key = "";
        public string PreferredIp = "";
        static string Dir { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "NutzRemoteControl"); } }
        static string FilePath { get { return Path.Combine(Dir, "config.ini"); } }
        public bool IsNew;

        public static Config Load()
        {
            var c = new Config();
            try
            {
                if (File.Exists(FilePath))
                {
                    foreach (var line in File.ReadAllLines(FilePath))
                    {
                        int e = line.IndexOf('=');
                        if (e < 0) continue;
                        string k = line.Substring(0, e).Trim(), v = line.Substring(e + 1).Trim();
                        if (k == "port") int.TryParse(v, out c.Port);
                        else if (k == "key") c.Key = v;
                        else if (k == "ip") c.PreferredIp = v;
                    }
                }
                else c.IsNew = true;
            }
            catch { }
            if (c.Port <= 0 || c.Port > 65535) c.Port = 8765;
            if (c.Key.Length < 8) { c.Key = NewKey(); c.Save(); }
            return c;
        }

        public void Save()
        {
            try
            {
                Directory.CreateDirectory(Dir);
                File.WriteAllLines(FilePath, new[] {
                    "; Nutz Remote Control",
                    "port=" + Port,
                    "key=" + Key,
                    "ip=" + PreferredIp });
            }
            catch { }
        }

        public static string NewKey()
        {
            const string chars = "abcdefghijkmnpqrstuvwxyz23456789";
            var bytes = new byte[16];
            using (var rng = new RNGCryptoServiceProvider()) rng.GetBytes(bytes);
            var sb = new System.Text.StringBuilder();
            foreach (var b in bytes) sb.Append(chars[b % chars.Length]);
            return sb.ToString();
        }
    }

    static class Program
    {
        public const string AppName = "Nutz Remote Control";
        public const string Version = "1.0.0";
        public static Config Config;
        public static WebServer Server;
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        const string RunValue = "NutzRemoteControl";

        [STAThread]
        static void Main(string[] args)
        {
            bool created;
            using (var mutex = new Mutex(true, "Global\\NutzRemoteControl_SingleInstance", out created))
            {
                if (!created)
                {
                    // Ya está abierto: pedir a la instancia existente que muestre su ventana
                    NativeUi.PostMessage((IntPtr)0xFFFF, NativeUi.ShowMeMessage, IntPtr.Zero, IntPtr.Zero);
                    return;
                }
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);

                Config = Load();
                bool silent = args.Any(a => a.Equals("--tray", StringComparison.OrdinalIgnoreCase));

                // Primera ejecución: activar inicio con Windows automáticamente
                if (Config.IsNew) SetStartup(true);
                else if (IsStartupEnabled()) SetStartup(true); // actualizar ruta si el exe se movió

                Server = new WebServer(Config.Port);
                Server.Start();

                Application.Run(new MainForm(!silent));
                Server.Stop();
            }
        }

        static Config Load() { return NutzRemote.Config.Load(); }

        // ---------------- Inicio con Windows ----------------
        public static bool IsStartupEnabled()
        {
            using (var k = Registry.CurrentUser.OpenSubKey(RunKey))
                return k != null && k.GetValue(RunValue) != null;
        }

        public static void SetStartup(bool enable)
        {
            try
            {
                using (var k = Registry.CurrentUser.CreateSubKey(RunKey))
                {
                    if (enable) k.SetValue(RunValue, "\"" + Application.ExecutablePath + "\" --tray");
                    else if (k.GetValue(RunValue) != null) k.DeleteValue(RunValue);
                }
            }
            catch { }
        }

        // ---------------- Red ----------------
        public sealed class LocalAddress
        {
            public string Ip, Name;
            public int Score;
            public override string ToString() { return Ip + "  (" + Name + ")"; }
        }

        public static List<LocalAddress> GetLocalAddresses()
        {
            var list = new List<LocalAddress>();
            try
            {
                foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.OperationalStatus != OperationalStatus.Up) continue;
                    if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback || ni.NetworkInterfaceType == NetworkInterfaceType.Tunnel) continue;
                    var props = ni.GetIPProperties();
                    bool hasGateway = props.GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork && !g.Address.Equals(IPAddress.Any));
                    string desc = (ni.Description + " " + ni.Name).ToLowerInvariant();
                    bool virt = desc.Contains("virtual") || desc.Contains("vmware") || desc.Contains("vbox") ||
                                desc.Contains("hyper-v") || desc.Contains("vethernet") || desc.Contains("wsl") ||
                                desc.Contains("tap-") || desc.Contains("vpn") || desc.Contains("bluetooth");
                    foreach (var ua in props.UnicastAddresses)
                    {
                        if (ua.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                        string ip = ua.Address.ToString();
                        if (ip.StartsWith("169.254.") || ip.StartsWith("127.")) continue;
                        int score = (hasGateway ? 100 : 0) + (virt ? -50 : 0) +
                                    (ni.NetworkInterfaceType == NetworkInterfaceType.Wireless80211 ? 10 : 0) +
                                    (ni.NetworkInterfaceType == NetworkInterfaceType.Ethernet ? 12 : 0) +
                                    (ip.StartsWith("192.168.") || ip.StartsWith("10.") ? 5 : 0);
                        list.Add(new LocalAddress { Ip = ip, Name = ni.Name, Score = score });
                    }
                }
            }
            catch { }
            return list.OrderByDescending(a => a.Score).ToList();
        }

        public static string GetMacAddress()
        {
            try
            {
                string best = null;
                int bestScore = int.MinValue;
                foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.OperationalStatus != OperationalStatus.Up || ni.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                    var props = ni.GetIPProperties();
                    if (!props.GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork)) continue;
                    var b = ni.GetPhysicalAddress().GetAddressBytes();
                    if (b.Length != 6) continue;
                    int score = ni.NetworkInterfaceType == NetworkInterfaceType.Ethernet ? 2 : 1;
                    if (score > bestScore) { bestScore = score; best = string.Join(":", b.Select(x => x.ToString("X2"))); }
                }
                return best ?? "";
            }
            catch { return ""; }
        }

        public static string BuildUrl(string ip)
        {
            return "http://" + ip + ":" + Config.Port + "/?k=" + Config.Key;
        }

        // ---------------- Logo (dibujado por código) ----------------
        public static Bitmap CreateLogo(int size)
        {
            var bmp = new Bitmap(size, size);
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(Color.Transparent);
                float r = size * 0.22f;
                using (var path = RoundRect(new RectangleF(0, 0, size - 1, size - 1), r))
                using (var bg = new LinearGradientBrush(new PointF(0, 0), new PointF(size, size), Color.FromArgb(255, 255, 153, 51), Color.FromArgb(255, 214, 72, 34)))
                    g.FillPath(bg, path);
                // Cuerpo del control remoto
                float w = size * 0.36f, h = size * 0.7f, x = (size - w) / 2, y = size * 0.15f;
                using (var p = RoundRect(new RectangleF(x, y, w, h), w * 0.3f))
                using (var b = new SolidBrush(Color.FromArgb(255, 30, 32, 38)))
                    g.FillPath(b, p);
                using (var b = new SolidBrush(Color.FromArgb(255, 255, 153, 51)))
                {
                    float d = w * 0.42f;
                    g.FillEllipse(b, x + (w - d) / 2, y + h * 0.12f, d, d);
                }
                using (var b = new SolidBrush(Color.FromArgb(230, 255, 255, 255)))
                {
                    float d = w * 0.16f;
                    for (int row = 0; row < 3; row++)
                        for (int col = 0; col < 2; col++)
                            g.FillEllipse(b, x + w * (0.27f + col * 0.3f) - d / 2, y + h * (0.5f + row * 0.13f), d, d);
                }
            }
            return bmp;
        }

        static GraphicsPath RoundRect(RectangleF r, float rad)
        {
            var p = new GraphicsPath();
            float d = rad * 2;
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }
    }

    static class NativeUi
    {
        public static readonly uint ShowMeMessage = RegisterWindowMessage("NutzRemoteControl_ShowMe");
        [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        static extern uint RegisterWindowMessage(string msg);
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        public static extern bool PostMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        public static extern bool DestroyIcon(IntPtr h);
    }
}
