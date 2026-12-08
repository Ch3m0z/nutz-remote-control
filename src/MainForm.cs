// Nutz Remote Control - ventana principal con QR + icono en la bandeja
using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Net.NetworkInformation;
using System.Windows.Forms;
using Microsoft.Win32;

namespace NutzRemote
{
    sealed class MainForm : Form
    {
        static readonly Color Bg = Color.FromArgb(15, 17, 21), Card = Color.FromArgb(26, 29, 36),
            Fg = Color.FromArgb(235, 237, 242), Muted = Color.FromArgb(150, 156, 170), Accent = Color.FromArgb(255, 140, 50);

        readonly NotifyIcon tray;
        readonly PictureBox qrBox;
        readonly ComboBox ipCombo;
        readonly LinkLabel urlLabel;
        readonly Label statusLabel, macLabel;
        readonly CheckBox startupCheck;
        readonly ToolStripMenuItem startupMenu;
        readonly Icon appIcon;
        bool showOnStart, exiting;
        string currentUrl = "";

        public MainForm(bool showOnStart)
        {
            this.showOnStart = showOnStart;
            Text = Program.AppName;
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Bg;
            ForeColor = Fg;
            Font = new Font("Segoe UI", 9.5f);
            AutoScaleMode = AutoScaleMode.Dpi;
            ClientSize = new Size(420, 640);

            using (var logo = Program.CreateLogo(64))
            {
                IntPtr h = logo.GetHicon();
                appIcon = (Icon)Icon.FromHandle(h).Clone();
                NativeUi.DestroyIcon(h);
            }
            Icon = appIcon;

            var title = new Label { Text = "Nutz Remote Control", Font = new Font("Segoe UI Semibold", 16f), AutoSize = true, Location = new Point(20, 16) };
            var sub = new Label { Text = "Escanea el código con la cámara de tu celular\n(conectado a la misma red Wi‑Fi)", ForeColor = Muted, AutoSize = true, Location = new Point(22, 50) };

            qrBox = new PictureBox { Location = new Point(70, 92), Size = new Size(280, 280), SizeMode = PictureBoxSizeMode.Zoom, BackColor = Color.White };

            urlLabel = new LinkLabel { Location = new Point(20, 380), Size = new Size(380, 22), TextAlign = ContentAlignment.MiddleCenter, LinkColor = Accent, ActiveLinkColor = Fg };
            urlLabel.LinkClicked += delegate { try { Process.Start(currentUrl); } catch { } };

            var ipLbl = new Label { Text = "Red:", ForeColor = Muted, AutoSize = true, Location = new Point(20, 414) };
            ipCombo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Location = new Point(60, 410), Width = 340, FlatStyle = FlatStyle.Flat, BackColor = Card, ForeColor = Fg };
            ipCombo.SelectedIndexChanged += delegate
            {
                var a = ipCombo.SelectedItem as Program.LocalAddress;
                if (a == null) return;
                Program.Config.PreferredIp = a.Ip;
                Program.Config.Save();
                UpdateQr(a.Ip);
            };

            startupCheck = new CheckBox { Text = "Iniciar con Windows", AutoSize = true, Location = new Point(20, 448), Checked = Program.IsStartupEnabled() };
            startupCheck.CheckedChanged += delegate { SetStartup(startupCheck.Checked); };

            macLabel = new Label { ForeColor = Muted, AutoSize = true, Location = new Point(20, 476) };
            statusLabel = new Label { ForeColor = Muted, Location = new Point(20, 500), Size = new Size(380, 40) };

            var btnFirewall = MakeButton("Permitir en firewall", new Point(20, 548), 185);
            btnFirewall.Click += delegate { AddFirewallRule(); };
            var btnNewKey = MakeButton("Desvincular celulares", new Point(215, 548), 185);
            btnNewKey.Click += delegate
            {
                if (MessageBox.Show(this, "Se generará una nueva clave y los celulares enlazados deberán escanear el QR otra vez.\n\n¿Continuar?",
                    Program.AppName, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
                Program.Config.Key = Config.NewKey();
                Program.Config.Save();
                RefreshAddresses();
            };
            var btnHide = MakeButton("Ocultar en la bandeja", new Point(20, 590), 185);
            btnHide.Click += delegate { Hide(); };
            var btnExit = MakeButton("Salir", new Point(215, 590), 185);
            btnExit.Click += delegate { ExitApp(); };

            Controls.AddRange(new Control[] { title, sub, qrBox, urlLabel, ipLbl, ipCombo, startupCheck, macLabel, statusLabel, btnFirewall, btnNewKey, btnHide, btnExit });

            // Bandeja del sistema
            var menu = new ContextMenuStrip();
            menu.Items.Add("Mostrar código QR", null, delegate { ShowWindow(); });
            startupMenu = new ToolStripMenuItem("Iniciar con Windows", null, delegate { startupCheck.Checked = !startupCheck.Checked; });
            startupMenu.Checked = startupCheck.Checked;
            menu.Items.Add(startupMenu);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("Salir", null, delegate { ExitApp(); });
            tray = new NotifyIcon { Icon = appIcon, Text = Program.AppName, ContextMenuStrip = menu, Visible = true };
            tray.MouseClick += delegate(object s, MouseEventArgs e) { if (e.Button == MouseButtons.Left) ShowWindow(); };

            Program.Server.ClientSeen += delegate(string ip)
            {
                try { BeginInvoke((Action)delegate { statusLabel.Text = "Último celular conectado: " + ip + "  (" + DateTime.Now.ToString("HH:mm:ss") + ")"; }); }
                catch { }
            };

            NetworkChange.NetworkAddressChanged += delegate { try { BeginInvoke((Action)RefreshAddresses); } catch { } };
            SystemEvents.PowerModeChanged += OnPowerModeChanged;

            CreateHandle();
            RefreshAddresses();
        }

        Button MakeButton(string text, Point loc, int width)
        {
            var b = new Button { Text = text, Location = loc, Size = new Size(width, 34), FlatStyle = FlatStyle.Flat, BackColor = Card, ForeColor = Fg, Cursor = Cursors.Hand };
            b.FlatAppearance.BorderColor = Color.FromArgb(50, 55, 66);
            return b;
        }

        protected override void SetVisibleCore(bool value)
        {
            if (!showOnStart && !IsHandleCreated) { CreateHandle(); value = false; }
            if (!showOnStart) { showOnStart = true; value = false; }
            base.SetVisibleCore(value);
        }

        void ShowWindow()
        {
            RefreshAddresses();
            Show();
            WindowState = FormWindowState.Normal;
            Activate();
        }

        void SetStartup(bool on)
        {
            Program.SetStartup(on);
            startupMenu.Checked = on;
        }

        void RefreshAddresses()
        {
            var addrs = Program.GetLocalAddresses();
            ipCombo.BeginUpdate();
            ipCombo.Items.Clear();
            int sel = 0;
            for (int i = 0; i < addrs.Count; i++)
            {
                ipCombo.Items.Add(addrs[i]);
                if (addrs[i].Ip == Program.Config.PreferredIp) sel = i;
            }
            ipCombo.EndUpdate();
            if (addrs.Count > 0) ipCombo.SelectedIndex = sel; // dispara UpdateQr
            else UpdateQr("127.0.0.1");

            string mac = Program.GetMacAddress();
            macLabel.Text = mac.Length > 0 ? "MAC (para Wake‑on‑LAN): " + mac : "";
            if (Program.Server.LastError != null)
                statusLabel.Text = "⚠ No se pudo abrir el puerto " + Program.Config.Port + ": " + Program.Server.LastError;
            else if (addrs.Count == 0)
                statusLabel.Text = "⚠ No hay conexión de red local.";
            else if (statusLabel.Text.Length == 0 || statusLabel.Text.StartsWith("⚠"))
                statusLabel.Text = "Servidor activo en el puerto " + Program.Config.Port + ".";
        }

        void UpdateQr(string ip)
        {
            currentUrl = Program.BuildUrl(ip);
            urlLabel.Text = "http://" + ip + ":" + Program.Config.Port;
            var old = qrBox.Image;
            qrBox.Image = QrCode.Encode(currentUrl).ToBitmap(8, 3, Color.Black, Color.White);
            if (old != null) old.Dispose();
            tray.Text = Program.AppName + " - " + ip;
        }

        void AddFirewallRule()
        {
            string args = "advfirewall firewall delete rule name=\"Nutz Remote Control\" & " +
                          "netsh advfirewall firewall add rule name=\"Nutz Remote Control\" dir=in action=allow protocol=TCP localport=" +
                          Program.Config.Port + " profile=any";
            try
            {
                var psi = new ProcessStartInfo("cmd.exe", "/c netsh " + args) { Verb = "runas", UseShellExecute = true, WindowStyle = ProcessWindowStyle.Hidden };
                var p = Process.Start(psi);
                p.WaitForExit(15000);
                MessageBox.Show(this, p.ExitCode == 0 ? "Regla de firewall agregada para el puerto " + Program.Config.Port + "." : "No se pudo agregar la regla (código " + p.ExitCode + ").",
                    Program.AppName, MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch { /* el usuario canceló el UAC */ }
        }

        void OnPowerModeChanged(object s, PowerModeChangedEventArgs e)
        {
            // Al reactivar Windows, reiniciar el servidor por si la red cambió
            if (e.Mode == PowerModes.Resume)
                try { BeginInvoke((Action)delegate { Program.Server.Start(); RefreshAddresses(); }); } catch { }
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == (int)NativeUi.ShowMeMessage) { ShowWindow(); return; }
            base.WndProc(ref m);
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (!exiting && e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                Hide();
                tray.ShowBalloonTip(2500, Program.AppName, "Sigue funcionando en la bandeja del sistema.", ToolTipIcon.Info);
                return;
            }
            base.OnFormClosing(e);
        }

        void ExitApp()
        {
            exiting = true;
            tray.Visible = false;
            SystemEvents.PowerModeChanged -= OnPowerModeChanged;
            Application.Exit();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) { tray.Dispose(); }
            base.Dispose(disposing);
        }
    }
}
