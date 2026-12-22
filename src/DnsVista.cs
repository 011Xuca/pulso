// Ventana de DNS: arriba el que estas usando; abajo, cada DNS con lo que tarda en contestar (el mas rapido arriba) y un boton
// para usarlo. Si hay uno claramente mejor, pregunta si queres cambiar. Nunca cambia nada sin ese "Si".
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Threading;
using System.Windows.Forms;

namespace Xuca
{
    internal class DnsForm : Form
    {
        const int MejoraMs = 5;                  // con menos diferencia que esto no vale la pena preguntar
        const int FilaY = 112, FilaAlto = 54;

        readonly Pulso app;
        readonly bool en;
        readonly float k = 1;
        readonly Color fondo, tarj, linea, texto, gris, acento, alerta;
        readonly Font fTitulo = new Font("Segoe UI Semibold", 12f), fFila = new Font("Segoe UI Semibold", 10.5f), fPeq = new Font("Segoe UI", 8.5f), fMs = new Font("Segoe UI Light", 17f);
        static readonly StringFormat Der = new StringFormat { Alignment = StringAlignment.Far };

        DnsCfg cfg;
        List<DnsOpcion> ops = new List<DnsOpcion>();
        readonly List<Button> usar = new List<Button>();
        readonly Button bVolver = new Button(), bMedir = new Button(), bCerrar = new Button();
        readonly System.Windows.Forms.Timer t = new System.Windows.Forms.Timer();
        bool midiendo, preguntar;

        string T(string es, string ing) { return en ? ing : es; }
        int Px(float v) { return (int)(v * k); }

        public DnsForm(Pulso pulso, bool ingles)
        {
            app = pulso; en = ingles;
            bool oscuro = app.Oscuro;
            try { k = DeviceDpi / 96f; } catch { }
            fondo = oscuro ? Color.FromArgb(20, 22, 27) : Color.FromArgb(243, 244, 246);
            tarj = oscuro ? Color.FromArgb(28, 32, 39) : Color.White;
            linea = oscuro ? Color.FromArgb(46, 52, 64) : Color.FromArgb(209, 213, 219);
            texto = oscuro ? Color.White : Color.FromArgb(17, 24, 39);
            gris = oscuro ? Color.FromArgb(150, 160, 175) : Color.FromArgb(107, 114, 128);
            acento = oscuro ? Color.FromArgb(74, 222, 128) : Color.FromArgb(21, 128, 61);
            alerta = oscuro ? Color.FromArgb(248, 113, 113) : Color.FromArgb(185, 28, 28);

            Text = "DNS";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false; MinimizeBox = false; ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            BackColor = fondo;
            DoubleBuffered = true;

            Estilo(bVolver, T("Volver a como estaba", "Restore previous"), 160);
            Estilo(bMedir, T("Medir de nuevo", "Measure again"), 130);
            Estilo(bCerrar, T("Cerrar", "Close"), 100);
            bVolver.Click += delegate { Volver(); };
            bMedir.Click += delegate { Empezar(); };
            bCerrar.Click += delegate { Close(); };
            CancelButton = bCerrar;

            t.Interval = 200;
            t.Tick += Tick;
            Shown += delegate { Empezar(); t.Start(); };
            FormClosing += delegate { t.Stop(); };
        }

        void Estilo(Button b, string s, int ancho)
        {
            b.Text = s; b.FlatStyle = FlatStyle.Flat; b.Cursor = Cursors.Hand;
            b.Font = new Font("Segoe UI Semibold", 9f);
            b.Size = new Size(Px(ancho), Px(32));
            b.BackColor = tarj; b.ForeColor = texto;
            b.FlatAppearance.BorderColor = linea;
            Controls.Add(b);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) { t.Dispose(); foreach (Font f in new Font[] { fTitulo, fFila, fPeq, fMs }) f.Dispose(); }
            base.Dispose(disposing);
        }

        // Lee lo que hay puesto y mide todos a la vez, cada uno en su hilo (los hilos solo tocan Ms y Listo)
        void Empezar()
        {
            cfg = DnsRed.Leer(null);
            ops = DnsRed.Publicos();
            // El automatico (el de tu router o proveedor): si ya lo usas, son los que tiene la placa; si no, los que le dio el router
            string[] aut = (cfg == null ? "" : cfg.Fijo4 == "" ? string.Join(",", cfg.V4.ToArray()) : cfg.Dhcp4).Split(new char[] { ',' }, StringSplitOptions.RemoveEmptyEntries);
            if (aut.Length > 0)
            {
                DnsOpcion r = new DnsOpcion();
                r.Nombre = T("El de tu router o proveedor", "Your router's or ISP's"); r.V4 = aut; r.Auto = true;
                ops.Insert(0, r);
            }
            if (cfg != null && cfg.V4.Count > 0 && Actual() == null)
            {
                DnsOpcion mio = new DnsOpcion();
                mio.Nombre = T("El que tenés (puesto a mano)", "Yours (set manually)"); mio.V4 = cfg.V4.ToArray(); mio.Propio = true;
                ops.Insert(0, mio);
            }
            foreach (DnsOpcion o in ops)
            {
                DnsOpcion x = o;
                Thread th = new Thread(delegate () { x.Ms = DnsRed.Medir(x.V4[0]); x.Listo = true; });
                th.IsBackground = true; th.Start();
            }
            midiendo = true; preguntar = true;
            ClientSize = new Size(Px(500), Px(FilaY + ops.Count * FilaAlto + 124));
            Botones();
            Invalidate();
        }

        DnsOpcion Actual()
        {
            if (cfg == null || cfg.V4.Count == 0) return null;
            foreach (DnsOpcion o in ops) if (o.Auto ? cfg.Fijo4 == "" : Array.IndexOf(o.V4, cfg.V4[0]) >= 0) return o;
            return null;
        }

        // El mas rapido de la lista que no es el que ya usas (el automatico no se recomienda: se elige a mano)
        DnsOpcion Mejor()
        {
            DnsOpcion a = Actual(), m = null;
            foreach (DnsOpcion o in ops) if (!o.Propio && !o.Auto && o != a && o.Ms >= 0 && (m == null || o.Ms < m.Ms)) m = o;
            if (m == null) return null;
            if (a != null && a.Ms >= 0 && a.Ms - m.Ms < MejoraMs) return null;
            return m;
        }

        void Botones()
        {
            foreach (Button b in usar) { Controls.Remove(b); b.Dispose(); }
            usar.Clear();
            DnsOpcion a = Actual();
            for (int i = 0; i < ops.Count; i++)
            {
                DnsOpcion o = ops[i];
                if (o == a || o.Propio || cfg == null || !cfg.Cambiable) continue;
                Button b = new Button();
                Estilo(b, T("Usar", "Use"), 64);
                b.Location = new Point(Px(404), Px(FilaY + i * FilaAlto + 8));
                b.Enabled = !midiendo;
                b.Click += delegate { Cambiar(o, ""); };
                usar.Add(b);
            }
            int y = ClientSize.Height - Px(44);
            bCerrar.Location = new Point(Px(500 - 16 - 100), y);
            bMedir.Location = new Point(Px(500 - 16 - 100 - 8 - 130), y);
            bVolver.Location = new Point(Px(16), y);
            bMedir.Enabled = !midiendo;
            bVolver.Visible = (app.Ajuste("dns_antes") ?? "") != "";
        }

        void Tick(object s, EventArgs e)
        {
            if (!midiendo) return;
            foreach (DnsOpcion o in ops) if (!o.Listo) { Invalidate(); return; }
            midiendo = false;
            // El mas rapido arriba; los que no contestan, al final
            ops.Sort(delegate (DnsOpcion a, DnsOpcion b) { return (a.Ms < 0 ? int.MaxValue : a.Ms).CompareTo(b.Ms < 0 ? int.MaxValue : b.Ms); });
            Botones();
            Invalidate();
            DnsOpcion m = Mejor();
            if (preguntar && m != null && cfg != null && cfg.Cambiable)
            {
                preguntar = false;
                DnsOpcion u = Actual();
                Cambiar(m, m.Nombre + T(" contestó en " + Texto(m.Ms), " answered in " + Texto(m.Ms)) + (u != null && u.Ms >= 0 ? T(" y el que usás en " + Texto(u.Ms) + ".", " and yours in " + Texto(u.Ms) + ".") : T(" y el que usás no contestó.", " and yours did not answer.")) + "\r\n\r\n");
            }
        }

        static string Texto(int ms) { return ms == 0 ? "<1 ms" : ms + " ms"; }

        void Cambiar(DnsOpcion o, string antes)
        {
            DnsCfg c = DnsRed.Leer(null);
            if (c == null || !c.Cambiable) return;
            if (Pulso.SinElevar) { AMano(antes, c.Placa, o.Auto ? "" : string.Join(", ", o.V4)); return; }
            if (!app.PedirAdmin(this, T("Para cambiar el DNS, Pulso tiene que estar abierto como administrador (medirlo no lo necesita).", "To change the DNS, Pulso has to be open as administrator (measuring doesn't need it)."))) return;
            string q = antes + (o.Auto
                ? T("¿Dejar el DNS de \"" + c.Placa + "\" en automático, el de tu router o proveedor (" + string.Join(", ", o.V4) + ")?", "Set the DNS of \"" + c.Placa + "\" to automatic, your router's or ISP's (" + string.Join(", ", o.V4) + ")?")
                : T("¿Cambiar el DNS de \"" + c.Placa + "\" a " + o.Nombre + " (" + string.Join(", ", o.V4) + ")?", "Change the DNS of \"" + c.Placa + "\" to " + o.Nombre + " (" + string.Join(", ", o.V4) + ")?"))
                + "\r\n\r\n" + T("Ahora: " + string.Join(", ", c.V4.ToArray()) + ". Podés volver atrás con \"Volver a como estaba\".", "Now: " + string.Join(", ", c.V4.ToArray()) + ". You can undo it with \"Restore previous\".")
                + "\r\n" + T("Si usás VPN, o el DNS de tu trabajo o de un control parental, dejalo como está.", "If you use a VPN, or a work or parental-control DNS, leave it as it is.");
            if (MessageBox.Show(this, q, "DNS", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;

            // Primero se anota lo que habia (solo la primera vez: "como estaba" es lo de antes de que Pulso tocara nada)
            bool v6 = c.V6.Count > 0 || c.Fijo6 != "";
            string[] g = (app.Ajuste("dns_antes") ?? "").Split('|');
            if (g.Length != 4 || g[0] != c.Id)
            {
                string nuevo = c.Id + "|" + c.Fijo4 + "|" + c.Fijo6 + "|" + (v6 ? "1" : "0");
                app.GuardarAjuste("dns_antes", nuevo);
                if (app.Ajuste("dns_antes") != nuevo) { Decir(T("No se pudo anotar el DNS de ahora (el archivo de ajustes está ocupado), así que no se cambió nada.", "The current DNS could not be saved (the settings file is busy), so nothing was changed."), MessageBoxIcon.Warning); return; }
            }
            Cursor = Cursors.WaitCursor;
            // Automatico = lista vacia: netsh lo deja en DHCP (IPv4 y, si la placa lo usa, IPv6)
            bool ok = DnsRed.Poner(c, o.Auto ? "" : string.Join(",", o.V4), v6 ? (o.Auto ? "" : string.Join(",", o.V6)) : null);
            Cursor = Cursors.Default;
            if (ok) Decir(o.Auto ? T("Listo: ahora usás el DNS de tu router o proveedor.", "Done: you are now using your router's or ISP's DNS.") : T("Listo: ahora usás " + o.Nombre + ".", "Done: you are now using " + o.Nombre + "."), MessageBoxIcon.Information);
            else Decir(T("Windows no dejó cambiar el DNS (o quedó a medias). Tocá \"Volver a como estaba\".", "Windows did not allow changing the DNS (or it was left halfway). Click \"Restore previous\"."), MessageBoxIcon.Warning);
            Releer();
        }

        // Version de la Store: no se eleva, asi que no cambia el DNS. Dice que poner y abre la Configuracion de Windows.
        void AMano(string antes, string placa, string dns)   // dns vacio = automatico
        {
            string q = antes + T("La versión de la Microsoft Store mide los DNS pero no los cambia. Lo podés hacer vos en Windows:", "The Microsoft Store version times DNS servers but doesn't change them. You can do it in Windows:")
                + "\r\n\r\n" + T("1. Configuración > Red e Internet > tu conexión", "1. Settings > Network & internet > your connection") + (placa != "" ? " (" + placa + ")" : "")
                + "\r\n" + T("2. Asignación de servidor DNS > Editar", "2. DNS server assignment > Edit")
                + "\r\n" + (dns == "" ? T("3. Elegí Automático (DHCP) y guardá.", "3. Choose Automatic (DHCP) and save.") : T("3. Elegí Manual, prendé IPv4, poné ", "3. Choose Manual, turn on IPv4, enter ") + dns + T(" y guardá.", " and save."))
                + "\r\n\r\n" + T("Si usás VPN, o el DNS de tu trabajo o de un control parental, dejalo como está.", "If you use a VPN, or a work or parental-control DNS, leave it as it is.")
                + "\r\n\r\n" + T("¿Abrir la Configuración de red?", "Open the network settings?");
            if (MessageBox.Show(this, q, "DNS", MessageBoxButtons.YesNo, MessageBoxIcon.Information) == DialogResult.Yes)
                try { System.Diagnostics.Process.Start("ms-settings:network-status"); } catch { }
        }

        void Volver()
        {
            string[] g = (app.Ajuste("dns_antes") ?? "").Split('|');
            if (g.Length != 4) return;
            if (Pulso.SinElevar) { DnsCfg p = DnsRed.Leer(g[0]); AMano("", p != null ? p.Placa : "", g[1].Replace(",", ", ")); return; }
            if (!app.PedirAdmin(this, T("Para volver el DNS a como estaba, Pulso tiene que estar abierto como administrador.", "To restore the DNS, Pulso has to be open as administrator."))) return;
            DnsCfg c = DnsRed.Leer(g[0]);
            if (c == null) { Decir(T("La placa donde se cambió el DNS no está conectada ahora.", "The adapter where the DNS was changed is not connected now."), MessageBoxIcon.Warning); return; }
            string como = g[1] != "" ? g[1].Replace(",", ", ") : T("automático (el de tu router o proveedor)", "automatic (your router or ISP)");
            if (MessageBox.Show(this, T("¿Dejar el DNS de \"" + c.Placa + "\" como estaba: " + como + "?", "Restore the DNS of \"" + c.Placa + "\": " + como + "?"), "DNS", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            Cursor = Cursors.WaitCursor;
            bool ok = DnsRed.Poner(c, g[1], g[3] == "1" ? g[2] : null);
            Cursor = Cursors.Default;
            if (ok) { app.GuardarAjuste("dns_antes", ""); Decir(T("Listo: quedó como estaba.", "Done: it is back as it was."), MessageBoxIcon.Information); }
            else Decir(T("No se pudo volver atrás. Probá en Configuración > Red e Internet > tu conexión > Asignación de servidor DNS.", "It could not be restored. Try Settings > Network & internet > your connection > DNS server assignment."), MessageBoxIcon.Warning);
            Releer();
        }

        void Decir(string s, MessageBoxIcon i) { MessageBox.Show(this, s, "DNS", MessageBoxButtons.OK, i); }

        void Releer() { Empezar(); preguntar = false; }

        protected override void OnPaint(PaintEventArgs pe)
        {
            base.OnPaint(pe);
            Graphics g = pe.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            g.ScaleTransform(k, k);
            DnsOpcion a = Actual();

            Caja(g, 16, 16, 468, 80, linea, 1f);
            using (Brush b = new SolidBrush(gris)) g.DrawString(T("DNS que estás usando", "DNS you are using") + (cfg != null ? "  ·  " + cfg.Placa : ""), fPeq, b, 30, 26);
            string nom = cfg == null ? T("sin conexión", "no connection") : a != null && !a.Propio ? a.Nombre : cfg.Fijo4 != "" ? T("Otro DNS", "Another DNS") : T("El de tu router o proveedor", "Your router's or ISP's");
            using (Brush b = new SolidBrush(texto)) g.DrawString(nom, fTitulo, b, 29, 42);
            if (cfg != null)
                using (Brush b = new SolidBrush(gris)) g.DrawString(string.Join(", ", cfg.V4.ToArray()) + "  ·  " + (cfg.Fijo4 != "" ? T("puesto a mano", "set manually") : T("automático", "automatic")), fPeq, b, 30, 68);

            DnsOpcion mejor = midiendo ? null : Mejor();
            for (int i = 0; i < ops.Count; i++)
            {
                DnsOpcion o = ops[i];
                float y = FilaY + i * FilaAlto;
                Caja(g, 16, y, 468, FilaAlto - 6, o == mejor ? acento : linea, o == mejor ? 2f : 1f);
                using (Brush b = new SolidBrush(texto)) g.DrawString(o.Nombre, fFila, b, 29, y + 6);
                using (Brush b = new SolidBrush(gris)) g.DrawString(o.Auto ? string.Join(", ", o.V4) : o.V4[0], fPeq, b, 30, y + 27);
                string ms = !o.Listo ? "···" : o.Ms < 0 ? T("no contesta", "no answer") : Texto(o.Ms);
                using (Brush b = new SolidBrush(!o.Listo ? gris : o.Ms < 0 ? alerta : o == mejor ? acento : texto)) g.DrawString(ms, o.Listo && o.Ms < 0 ? fPeq : fMs, b, 396, o.Listo && o.Ms < 0 ? y + 16 : y + 8, Der);
                if (o == a) using (Brush b = new SolidBrush(acento)) g.DrawString(T("en uso", "in use"), fPeq, b, 470, y + 16, Der);
            }

            string consejo;
            if (cfg == null) consejo = T("No hay conexión a internet.", "There is no internet connection.");
            else if (midiendo) consejo = T("Midiendo cuánto tarda en contestar cada uno...", "Measuring how long each one takes to answer...");
            else if (!cfg.Cambiable) consejo = T("Salís a internet por una VPN u otra conexión especial: Pulso no le cambia el DNS.", "You reach the internet through a VPN or another special connection: Pulso does not change its DNS.");
            else if (mejor != null) consejo = T("El recomendado es " + mejor.Nombre + " (marcado en verde).", "The recommended one is " + mejor.Nombre + " (marked in green).");
            else if (a != null && a.Ms >= 0) consejo = T("El que usás ya está entre los más rápidos: no hace falta cambiar.", "Yours is already among the fastest: no need to change.");
            else consejo = T("Ninguno contestó: algo bloquea las consultas DNS (firewall, VPN o router).", "None answered: something is blocking DNS queries (firewall, VPN or router).");
            float yc = FilaY + ops.Count * FilaAlto + 4;
            using (Brush b = new SolidBrush(texto)) g.DrawString(consejo, fPeq, b, new RectangleF(16, yc, 468, 32));
            using (Brush b = new SolidBrush(gris)) g.DrawString(T("El DNS solo cambia cuánto tarda en abrirse una página o en conectar: no baja el ping dentro de la partida ni sube la velocidad.", "DNS only changes how long it takes to open a page or to connect: it does not lower in-game ping or raise your speed."), fPeq, b, new RectangleF(16, yc + 34, 468, 34));
        }

        void Caja(Graphics g, float x, float y, float w, float h, Color borde, float grosor)
        {
            using (GraphicsPath p = new GraphicsPath())
            {
                const float d = 20;
                p.AddArc(x, y, d, d, 180, 90); p.AddArc(x + w - d, y, d, d, 270, 90);
                p.AddArc(x + w - d, y + h - d, d, d, 0, 90); p.AddArc(x, y + h - d, d, d, 90, 90);
                p.CloseFigure();
                using (Brush b = new SolidBrush(tarj)) g.FillPath(b, p);
                using (Pen pen = new Pen(borde, grosor)) g.DrawPath(pen, p);
            }
        }
    }
}
