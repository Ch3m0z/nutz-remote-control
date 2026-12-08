// Nutz Remote Control - servidor HTTP mínimo (TcpListener: no requiere permisos de administrador)
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using System.Threading;

namespace NutzRemote
{
    sealed class WebServer
    {
        readonly int port;
        TcpListener listener;
        Thread thread;
        volatile bool running;
        byte[] html, iconPng;
        public string LastError;
        public event Action<string> ClientSeen;

        public WebServer(int port) { this.port = port; }

        public bool Start()
        {
            Stop();
            try
            {
                if (html == null)
                {
                    using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("index.html"))
                    using (var ms = new MemoryStream()) { s.CopyTo(ms); html = ms.ToArray(); }
                    using (var bmp = Program.CreateLogo(192))
                    using (var ms = new MemoryStream()) { bmp.Save(ms, ImageFormat.Png); iconPng = ms.ToArray(); }
                }
                listener = new TcpListener(IPAddress.Any, port);
                listener.Start();
                running = true;
                thread = new Thread(AcceptLoop) { IsBackground = true, Name = "http" };
                thread.Start();
                LastError = null;
                return true;
            }
            catch (Exception ex) { LastError = ex.Message; return false; }
        }

        public void Stop()
        {
            running = false;
            try { if (listener != null) listener.Stop(); } catch { }
            listener = null;
        }

        void AcceptLoop()
        {
            var l = listener;
            while (running)
            {
                try
                {
                    var c = l.AcceptTcpClient();
                    ThreadPool.QueueUserWorkItem(delegate { Handle(c); });
                }
                catch { if (!running) return; Thread.Sleep(200); }
            }
        }

        // ---------------- HTTP ----------------
        void Handle(TcpClient client)
        {
            using (client)
            {
                try
                {
                    client.ReceiveTimeout = 10000;
                    client.NoDelay = true;
                    var ns = client.GetStream();
                    string head = ReadHead(ns);
                    if (head == null) return;
                    var lines = head.Split(new[] { "\r\n" }, StringSplitOptions.None);
                    var first = lines[0].Split(' ');
                    if (first.Length < 2) return;
                    string method = first[0], target = first[1];
                    var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    for (int i = 1; i < lines.Length; i++)
                    {
                        int c = lines[i].IndexOf(':');
                        if (c > 0) headers[lines[i].Substring(0, c).Trim()] = lines[i].Substring(c + 1).Trim();
                    }
                    string body = "";
                    string cl;
                    if (headers.TryGetValue("Content-Length", out cl))
                    {
                        int len = Math.Min(int.Parse(cl), 64 * 1024);
                        var buf = new byte[len];
                        int read = 0;
                        while (read < len) { int n = ns.Read(buf, read, len - read); if (n <= 0) break; read += n; }
                        body = Encoding.UTF8.GetString(buf, 0, read);
                    }

                    string path = target, query = "";
                    int q = target.IndexOf('?');
                    if (q >= 0) { path = target.Substring(0, q); query = target.Substring(q + 1); }
                    var args = ParseQuery(query);
                    if (body.Length > 0 && headers.ContainsKey("Content-Type") &&
                        headers["Content-Type"].StartsWith("application/x-www-form-urlencoded"))
                        foreach (var kv in ParseQuery(body)) args[kv.Key] = kv.Value;

                    if (method == "OPTIONS") { Send(ns, 204, "text/plain", new byte[0]); return; }

                    if (path == "/" || path == "/index.html") { Send(ns, 200, "text/html; charset=utf-8", html); return; }
                    if (path == "/icon.png") { Send(ns, 200, "image/png", iconPng); return; }
                    if (path == "/manifest.json") { SendText(ns, 200, "application/manifest+json", Manifest()); return; }

                    if (path.StartsWith("/api/"))
                    {
                        string key;
                        if (!headers.TryGetValue("X-Key", out key)) args.TryGetValue("k", out key);
                        if (key != Program.Config.Key)
                        {
                            SendText(ns, 401, "application/json", "{\"ok\":false,\"error\":\"unauthorized\"}");
                            return;
                        }
                        var h = ClientSeen;
                        if (h != null) h(((IPEndPoint)client.Client.RemoteEndPoint).Address.ToString());

                        if (path == "/api/status") { SendText(ns, 200, "application/json", Status()); return; }
                        if (path == "/api/cmd")
                        {
                            string a, v;
                            args.TryGetValue("a", out a);
                            args.TryGetValue("v", out v);
                            if (a == "text" && string.IsNullOrEmpty(v)) v = body;
                            string err = Execute(a ?? "", v ?? "", args);
                            if (err == null) SendText(ns, 200, "application/json", "{\"ok\":true}");
                            else SendText(ns, 400, "application/json", "{\"ok\":false,\"error\":" + Json(err) + "}");
                            return;
                        }
                    }
                    SendText(ns, 404, "text/plain", "Not found");
                }
                catch (Exception ex)
                {
                    try { SendText(client.GetStream(), 500, "application/json", "{\"ok\":false,\"error\":" + Json(ex.Message) + "}"); }
                    catch { }
                }
            }
        }

        static string ReadHead(NetworkStream ns)
        {
            var sb = new StringBuilder();
            int b, state = 0;
            while ((b = ns.ReadByte()) >= 0)
            {
                sb.Append((char)b);
                if (sb.Length > 16384) return null;
                if (b == '\r' && (state == 0 || state == 2)) state++;
                else if (b == '\n' && (state == 1 || state == 3)) { state++; if (state == 4) return sb.ToString(0, sb.Length - 4); }
                else state = 0;
            }
            return null;
        }

        static Dictionary<string, string> ParseQuery(string q)
        {
            var d = new Dictionary<string, string>();
            foreach (var part in q.Split('&'))
            {
                if (part.Length == 0) continue;
                int e = part.IndexOf('=');
                string k = e >= 0 ? part.Substring(0, e) : part, v = e >= 0 ? part.Substring(e + 1) : "";
                d[Uri.UnescapeDataString(k.Replace('+', ' '))] = Uri.UnescapeDataString(v.Replace('+', ' '));
            }
            return d;
        }

        static void SendText(Stream s, int code, string type, string text) { Send(s, code, type, Encoding.UTF8.GetBytes(text)); }

        static void Send(Stream s, int code, string type, byte[] body)
        {
            string status = code == 200 ? "OK" : code == 204 ? "No Content" : code == 401 ? "Unauthorized" :
                code == 404 ? "Not Found" : code == 400 ? "Bad Request" : "Error";
            string head = "HTTP/1.1 " + code + " " + status + "\r\n" +
                          "Content-Type: " + type + "\r\n" +
                          "Content-Length: " + body.Length + "\r\n" +
                          "Cache-Control: no-store\r\n" +
                          "Access-Control-Allow-Origin: *\r\n" +
                          "Access-Control-Allow-Headers: X-Key, Content-Type\r\n" +
                          "Connection: close\r\n\r\n";
            var hb = Encoding.ASCII.GetBytes(head);
            s.Write(hb, 0, hb.Length);
            s.Write(body, 0, body.Length);
            s.Flush();
        }

        static string Json(string s)
        {
            var sb = new StringBuilder("\"");
            foreach (char c in s ?? "")
            {
                if (c == '"' || c == '\\') sb.Append('\\').Append(c);
                else if (c < 0x20) sb.Append("\\u").Append(((int)c).ToString("x4"));
                else sb.Append(c);
            }
            return sb.Append('"').ToString();
        }

        static string Manifest()
        {
            return "{\"name\":\"Nutz Remote Control - " + Environment.MachineName + "\",\"short_name\":\"Nutz Remote\"," +
                   "\"start_url\":\"/\",\"display\":\"standalone\",\"background_color\":\"#0f1115\",\"theme_color\":\"#0f1115\"," +
                   "\"icons\":[{\"src\":\"/icon.png\",\"sizes\":\"192x192\",\"type\":\"image/png\"}]}";
        }

        static string Status()
        {
            return "{\"ok\":true,\"name\":" + Json(Environment.MachineName) +
                   ",\"volume\":" + Audio.GetVolume() +
                   ",\"muted\":" + (Audio.GetMute() ? "true" : "false") +
                   ",\"brightness\":" + Brightness.Get() +
                   ",\"mac\":" + Json(Program.GetMacAddress()) +
                   ",\"version\":" + Json(Program.Version) + "}";
        }

        static int Int(string v, int def)
        {
            int r;
            return int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out r) ? r : def;
        }

        static readonly Dictionary<string, ushort[]> Keys = new Dictionary<string, ushort[]>
        {
            { "up", new[] { Input.VK_UP } }, { "down", new[] { Input.VK_DOWN } },
            { "left", new[] { Input.VK_LEFT } }, { "right", new[] { Input.VK_RIGHT } },
            { "enter", new[] { Input.VK_RETURN } }, { "esc", new[] { Input.VK_ESCAPE } },
            { "space", new[] { Input.VK_SPACE } }, { "tab", new[] { Input.VK_TAB } },
            { "back", new[] { Input.VK_BACK } }, { "del", new[] { Input.VK_DELETE } },
            { "home", new[] { Input.VK_HOME } }, { "end", new[] { Input.VK_END } },
            { "pgup", new[] { Input.VK_PRIOR } }, { "pgdn", new[] { Input.VK_NEXT } },
            { "f5", new[] { Input.VK_F5 } }, { "f11", new[] { Input.VK_F11 } },
            { "win", new[] { Input.VK_LWIN } },
            { "alttab", new[] { Input.VK_MENU, Input.VK_TAB } },
            { "altf4", new[] { Input.VK_MENU, Input.VK_F4 } },
            { "desktop", new[] { Input.VK_LWIN, (ushort)'D' } },
            { "taskmgr", new[] { Input.VK_CONTROL, Input.VK_SHIFT, Input.VK_ESCAPE } },
            { "ctrlw", new[] { Input.VK_CONTROL, (ushort)'W' } },
            { "ctrlt", new[] { Input.VK_CONTROL, (ushort)'T' } },
            { "zoomin", new[] { Input.VK_CONTROL, (ushort)0xBB } },
            { "zoomout", new[] { Input.VK_CONTROL, (ushort)0xBD } },
            { "f", new[] { (ushort)'F' } },
        };

        /// <summary>Ejecuta una acción. Devuelve null si todo salió bien o un mensaje de error.</summary>
        static string Execute(string a, string v, Dictionary<string, string> args)
        {
            switch (a)
            {
                // Volumen
                case "vol_up": Input.Combo(Input.VK_VOLUME_UP); break;
                case "vol_down": Input.Combo(Input.VK_VOLUME_DOWN); break;
                case "vol_mute": Input.Combo(Input.VK_VOLUME_MUTE); break;
                case "vol_set": Audio.SetVolume(Int(v, 50)); break;
                // Multimedia
                case "media_prev": Input.Combo(Input.VK_MEDIA_PREV); break;
                case "media_play": Input.Combo(Input.VK_MEDIA_PLAY_PAUSE); break;
                case "media_next": Input.Combo(Input.VK_MEDIA_NEXT); break;
                case "media_stop": Input.Combo(Input.VK_MEDIA_STOP); break;
                // Brillo
                case "bright_up": Brightness.Step(10); break;
                case "bright_down": Brightness.Step(-10); break;
                case "bright_set": if (!Brightness.Set(Int(v, 50))) return "Esta pantalla no permite cambiar el brillo"; break;
                // Pantalla
                case "screen_off": Power.ScreenOff(); break;
                case "screen_on": Power.ScreenOn(); break;
                // Energía
                case "lock": Power.Lock(); break;
                case "sleep": Power.Sleep(); break;
                case "hibernate": Power.Hibernate(); break;
                case "restart": Power.Restart(); break;
                case "shutdown": Power.PowerOff(); break;
                case "logoff": Power.LogOff(); break;
                case "sleep_wake": Power.SleepWithWake(Int(v, 30)); break;
                case "shutdown_timer": Power.ScheduleShutdown(Int(v, 30)); break;
                case "shutdown_cancel": Power.CancelShutdown(); break;
                // Teclado / mouse
                case "key":
                    ushort[] keys;
                    if (!Keys.TryGetValue(v, out keys)) return "Tecla desconocida";
                    Input.Combo(keys);
                    break;
                case "text": Input.TypeText(v); break;
                case "move":
                    string y;
                    args.TryGetValue("y", out y);
                    Input.MouseMove(Int(v, 0), Int(y, 0));
                    break;
                case "click":
                    string d;
                    args.TryGetValue("d", out d);
                    Input.MouseClick(string.IsNullOrEmpty(v) ? "left" : v, d == "1");
                    break;
                case "mouse_down": Input.MouseButton(true); break;
                case "mouse_up": Input.MouseButton(false); break;
                case "scroll":
                    string hz;
                    args.TryGetValue("h", out hz);
                    Input.Scroll(Int(v, 0), hz == "1");
                    break;
                default: return "Acción desconocida: " + a;
            }
            return null;
        }
    }
}
