using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace Xuca
{
    // Clic derecho en el icono de la bandeja: un panel chico al lado del reloj con la bateria de los perifericos,
    // la RAM usada y libre y el trafico de red en vivo. Abajo, Abrir Pulso / Actualizar / Salir (lo que tenia el menu).
    public partial class Pulso
    {
        PanelRapido panel;
        DateTime panelCerrado;

        void MostrarPanel()
        {
            if (salir) return;
            if (panel != null) { panel.Close(); return; }
            // Clic derecho con el panel abierto: el clic ya lo cerro al sacarle el foco; no se vuelve a abrir
            if ((DateTime.Now - panelCerrado).TotalMilliseconds < 350) return;
            Point cursor = Cursor.Position;
            panel = new PanelRapido(Oscuro,
                delegate { MostrarVentana(); },
                nuevaVer != null ? (MethodInvoker)delegate { Actualizar(); } : null,
                nuevaVer != null ? T("Actualizar", "Update") : null,
                delegate { Salir(); });
            panel.FormClosed += delegate { panel = null; panelCerrado = DateTime.Now; };
            panel.Mostrar(cursor);
        }
    }

    class PanelRapido : Form
    {
        readonly bool osc;
        readonly float k;
        readonly Color fondo, tarj, linea, texto, gris, acento, subida, encima;
        readonly Font fTitulo, fSeccion, fNombre, fChico, fGrande, fIcono;
        readonly MethodInvoker abrir, actualizar, salir;
        readonly string textoAct;
        readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer();
        readonly bool win11 = Pulso.WinVer.Build >= 22000;
        Point ancla;

        List<Baterias.Disp> bats;          // null = todavia buscando
        bool buscando;
        int tick;
        double ramUsada, ramTotal; int ramPct;
        long rx0 = -1, tx0, ts0;
        double baja = -1, sube;
        readonly List<double> histB = new List<double>(), histS = new List<double>();
        const int Hist = 60;
        MonitorRed.Enlace enlace; MonitorRed.Wifi wifi;

        // Botones de abajo (dibujados)
        readonly List<KeyValuePair<Rectangle, MethodInvoker>> botones = new List<KeyValuePair<Rectangle, MethodInvoker>>();
        readonly List<string> textosBot = new List<string>();
        int sobre = -1;

        static string T(string es, string en) { return Modulo.T(es, en); }

        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int a, ref int v, int s);
        [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
        [StructLayout(LayoutKind.Sequential)]
        struct MEMSTAT { public int dwLength; public int dwMemoryLoad; public ulong total, avail, totPage, availPage, totVirt, availVirt, availExt; }
        [DllImport("kernel32.dll")] static extern bool GlobalMemoryStatusEx(ref MEMSTAT m);

        public PanelRapido(bool oscuro, MethodInvoker abrir, MethodInvoker actualizar, string textoAct, MethodInvoker salir)
        {
            osc = oscuro; this.abrir = abrir; this.actualizar = actualizar; this.textoAct = textoAct; this.salir = salir;
            fondo = osc ? Color.FromArgb(20, 22, 27) : Color.FromArgb(243, 244, 246);
            tarj = osc ? Color.FromArgb(28, 32, 39) : Color.White;
            linea = osc ? Color.FromArgb(46, 52, 64) : Color.FromArgb(209, 213, 219);
            texto = osc ? Color.White : Color.FromArgb(17, 24, 39);
            gris = osc ? Color.FromArgb(150, 160, 175) : Color.FromArgb(107, 114, 128);
            acento = osc ? Color.FromArgb(74, 222, 128) : Color.FromArgb(21, 128, 61);
            subida = osc ? Color.FromArgb(96, 165, 250) : Color.FromArgb(37, 99, 235);
            encima = osc ? Color.FromArgb(32, 46, 40) : Color.FromArgb(236, 247, 240);

            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = true;
            StartPosition = FormStartPosition.Manual;
            BackColor = fondo;
            DoubleBuffered = true;
            KeyPreview = true;
            Text = "Pulso";
            AccessibleName = T("Pulso: batería, memoria y red", "Pulso: battery, memory and network");
            using (Graphics g = CreateGraphics()) k = g.DpiX / 96f;

            fTitulo = new Font("Segoe UI Semibold", 11f);
            fSeccion = new Font("Segoe UI Semibold", 7.5f);
            fNombre = new Font("Segoe UI", 9.5f);
            fChico = new Font("Segoe UI", 8f);
            fGrande = new Font("Segoe UI Semibold", 14f);
            string fi = "Segoe Fluent Icons";
            using (Font prueba = new Font(fi, 12f)) if (prueba.Name != fi) fi = "Segoe MDL2 Assets";
            fIcono = new Font(fi, 12f);

            textosBot.Add(T("Abrir Pulso", "Open Pulso"));
            if (actualizar != null) textosBot.Add(textoAct);
            textosBot.Add(T("Salir", "Exit"));

            timer.Interval = 1000;
            timer.Tick += delegate { Leer(); };
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ClassStyle |= 0x20000;    // CS_DROPSHADOW
                cp.ExStyle |= 0x80;          // WS_EX_TOOLWINDOW: no sale en Alt+Tab
                return cp;
            }
        }

        public void Mostrar(Point cursor)
        {
            ancla = cursor;
            Leer();
            Acomodar();
            Show();
            int v = 2; DwmSetWindowAttribute(Handle, 33, ref v, 4);   // esquinas redondeadas (Windows 11)
            v = osc ? 1 : 0; DwmSetWindowAttribute(Handle, 20, ref v, 4);
            v = ColorTranslator.ToWin32(linea); DwmSetWindowAttribute(Handle, 34, ref v, 4);
            Activate();
            SetForegroundWindow(Handle);
            timer.Start();
        }

        protected override void OnDeactivate(EventArgs e) { base.OnDeactivate(e); Close(); }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Escape) Close();
            else if (e.KeyCode == Keys.Enter) { Close(); abrir(); }
            base.OnKeyDown(e);
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            timer.Stop(); timer.Dispose();
            foreach (Font f in new Font[] { fTitulo, fSeccion, fNombre, fChico, fGrande, fIcono }) f.Dispose();
            base.OnFormClosed(e);
        }

        // ---------- Datos ----------
        void Leer()
        {
            if (IsDisposed) return;
            // RAM
            MEMSTAT ms = new MEMSTAT(); ms.dwLength = Marshal.SizeOf(typeof(MEMSTAT));
            if (GlobalMemoryStatusEx(ref ms))
            {
                ramPct = ms.dwMemoryLoad;
                ramTotal = ms.total / 1073741824.0;
                ramUsada = (ms.total - ms.avail) / 1073741824.0;
            }

            // Red: lo mismo que la pestaña Red (placas fisicas, sin VPN ni virtuales)
            if (tick % 3 == 0)
            {
                enlace = MonitorRed.LeerEnlace();
                wifi = enlace != null && enlace.Tipo == "WiFi" ? MonitorRed.LeerWifi() : null;
            }
            long rx, tx; MonitorRed.Trafico(out rx, out tx);
            long ts = System.Diagnostics.Stopwatch.GetTimestamp();
            if (rx0 >= 0 && ts > ts0)
            {
                double s = (double)(ts - ts0) / System.Diagnostics.Stopwatch.Frequency;
                baja = Math.Max(0, (rx - rx0) * 8.0 / s / 1000000);
                sube = Math.Max(0, (tx - tx0) * 8.0 / s / 1000000);
                histB.Add(baja); histS.Add(sube);
                if (histB.Count > Hist) { histB.RemoveAt(0); histS.RemoveAt(0); }
            }
            rx0 = rx; tx0 = tx; ts0 = ts;

            // Baterias: cada 15 s, aparte (SetupAPI y HID pueden tardar)
            if (tick % 15 == 0 && !buscando)
            {
                buscando = true;
                ThreadPool.QueueUserWorkItem(delegate
                {
                    List<Baterias.Disp> r;
                    try { r = Baterias.Leer(); } catch { r = new List<Baterias.Disp>(); }
                    try
                    {
                        BeginInvoke((MethodInvoker)delegate
                        {
                            if (IsDisposed) return;   // se cerro el panel mientras se buscaban las baterias
                            buscando = false;
                            int antes = bats == null ? -1 : bats.Count;
                            bats = r;
                            if (antes != r.Count) Acomodar();
                            Invalidate();
                        });
                    }
                    catch { }
                });
            }
            tick++;
            Invalidate();
        }

        // ---------- Medidas ----------
        int S(float v) { return (int)Math.Round(v * k); }
        const int Ancho = 340, Pad = 14, Fila = 46, Sep = 6;

        string MsgSinBat()
        {
            return bats == null ? T("Buscando dispositivos…", "Looking for devices…")
                : T("Ningún dispositivo informa su batería. Pulso lee la de Bluetooth, mandos Xbox y notebooks; los receptores USB con protocolo propio (Logitech, Razer…) no se la pasan a Windows.",
                    "No device reports its battery. Pulso reads Bluetooth, Xbox controllers and laptops; USB receivers with their own protocol (Logitech, Razer…) don't share it with Windows.");
        }

        int AltoSinBat()
        {
            Size t = TextRenderer.MeasureText(MsgSinBat(), fChico, new Size(S(Ancho - 2 * Pad - 24), 1000), TextFormatFlags.WordBreak);
            return t.Height + S(20);
        }

        int AltoTotal()
        {
            int h = S(Pad) + S(30);                                     // titulo
            h += S(20);                                                 // "DISPOSITIVOS"
            if (bats != null && bats.Count > 0) h += bats.Count * (S(Fila) + S(Sep));
            else h += AltoSinBat() + S(Sep);
            h += S(8) + S(20) + S(62) + S(Sep);                         // memoria
            h += S(8) + S(20) + S(118) + S(Sep);                        // red
            h += S(8) + S(36) + S(Pad);                                 // botones
            return h;
        }

        void Acomodar()
        {
            Size tam = new Size(S(Ancho), AltoTotal());
            Rectangle wa = Screen.FromPoint(ancla).WorkingArea;
            int m = S(12);
            int x = Math.Max(wa.Left + m, Math.Min(ancla.X - tam.Width / 2, wa.Right - tam.Width - m));
            int y;
            if (ancla.Y >= wa.Bottom) y = wa.Bottom - tam.Height - m;           // barra abajo
            else if (ancla.Y <= wa.Top) y = wa.Top + m;                         // barra arriba
            else y = ancla.Y - tam.Height - m;                                  // barra al costado, o el icono en el menu "^"
            y = Math.Max(wa.Top + m, Math.Min(y, wa.Bottom - tam.Height - m));
            if (ancla.X >= wa.Right) x = wa.Right - tam.Width - m;
            else if (ancla.X <= wa.Left) x = wa.Left + m;
            Bounds = new Rectangle(new Point(x, y), tam);
        }

        // ---------- Dibujo ----------
        static GraphicsPath Redondo(Rectangle r, int d)
        {
            GraphicsPath gp = new GraphicsPath();
            gp.AddArc(r.X, r.Y, d, d, 180, 90); gp.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            gp.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90); gp.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            gp.CloseFigure();
            return gp;
        }

        void Tarjeta(Graphics g, Rectangle r, Color c)
        {
            using (GraphicsPath gp = Redondo(r, S(12)))
            {
                using (SolidBrush b = new SolidBrush(c)) g.FillPath(b, gp);
                using (Pen p = new Pen(linea)) g.DrawPath(p, gp);
            }
        }

        void Txt(Graphics g, string s, Font f, Color c, int x, int y, int w, TextFormatFlags extra)
        {
            TextRenderer.DrawText(g, s, f, new Rectangle(x, y, w, f.Height + S(4)), c, TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine | extra);
        }

        void Seccion(Graphics g, string s, ref int y)
        {
            y += S(8);
            Txt(g, s.ToUpper(CultureInfo.CurrentCulture), fSeccion, gris, S(Pad + 2), y, S(Ancho - 2 * Pad), TextFormatFlags.Left);
            y += S(20);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(fondo);
            if (!win11) using (Pen p = new Pen(linea)) g.DrawRectangle(p, 0, 0, Width - 1, Height - 1);
            int x = S(Pad), w = S(Ancho - 2 * Pad), y = S(Pad);

            // Titulo
            Txt(g, "Pulso", fTitulo, texto, x + S(2), y, w, TextFormatFlags.Left);
            Txt(g, DateTime.Now.ToString("t", CultureInfo.CurrentCulture), fChico, gris, x, y + S(5), w - S(2), TextFormatFlags.Right);
            y += S(30);

            // Baterias
            y -= S(8); Seccion(g, T("Dispositivos", "Devices"), ref y);
            if (bats == null || bats.Count == 0)
            {
                int h = AltoSinBat();
                Rectangle r = new Rectangle(x, y, w, h);
                Tarjeta(g, r, tarj);
                TextRenderer.DrawText(g, MsgSinBat(), fChico, new Rectangle(x + S(12), y + S(10), w - S(24), h - S(14)), gris, TextFormatFlags.WordBreak | TextFormatFlags.NoPadding);
                y += h + S(Sep);
            }
            else foreach (Baterias.Disp d in bats)
            {
                Rectangle r = new Rectangle(x, y, w, S(Fila));
                Tarjeta(g, r, tarj);
                Txt(g, Icono(d.Clase), fIcono, gris, x + S(12), y + (S(Fila) - fIcono.Height) / 2 + S(1), S(24), TextFormatFlags.Left);
                int tx0 = x + S(44), anchoTxt = w - S(44) - (d.Pct < 0 ? S(52) : S(96));
                Txt(g, d.Nombre, fNombre, texto, tx0, y + S(6), anchoTxt, TextFormatFlags.Left);
                string sub = d.Pct < 0 && d.Pista != null ? d.Pista : d.Via + (d.Cargando ? " · " + T("cargando", "charging") : "");
                Txt(g, sub, fChico, gris, tx0, y + S(25), anchoTxt, TextFormatFlags.Left);
                Color c = Semaforo.Color(d.Pct > 50 ? Nivel.Verde : d.Pct >= 20 ? Nivel.Amarillo : Nivel.Rojo, osc);
                string pct = d.Aprox ? (d.Pct >= 100 ? T("Llena", "Full") : d.Pct >= 60 ? T("Media", "Medium") : d.Pct >= 25 ? T("Baja", "Low") : T("Vacía", "Empty")) : d.Pct + " %";
                if (d.Pct < 0) { c = gris; pct = "—"; }
                Txt(g, pct, fNombre, c, x + w - S(52), y + (S(Fila) - fNombre.Height) / 2, S(42), TextFormatFlags.Right);
                Pila(g, x + w - S(88), y + S(Fila) / 2 - S(6), Math.Max(0, d.Pct), c);
                y += S(Fila) + S(Sep);
            }

            // Memoria
            Seccion(g, T("Memoria", "Memory"), ref y);
            {
                Rectangle r = new Rectangle(x, y, w, S(62));
                Tarjeta(g, r, tarj);
                Nivel n = ramPct >= 90 ? Nivel.Rojo : ramPct >= 75 ? Nivel.Amarillo : Nivel.Verde;
                Color c = Semaforo.Color(n, osc);
                Txt(g, Gb(ramUsada) + " " + T("usada", "used"), fNombre, texto, x + S(12), y + S(8), w - S(80), TextFormatFlags.Left);
                Txt(g, ramPct + " %", fNombre, c, x + w - S(72), y + S(8), S(60), TextFormatFlags.Right);
                Barra(g, new Rectangle(x + S(12), y + S(32), w - S(24), S(6)), ramPct / 100.0, c);
                Txt(g, Gb(Math.Max(0, ramTotal - ramUsada)) + " " + T("libre de", "free of") + " " + Gb(ramTotal), fChico, gris, x + S(12), y + S(42), w - S(24), TextFormatFlags.Left);
                y += r.Height + S(Sep);
            }

            // Red
            string conex = enlace == null ? T("sin conexión", "offline") : enlace.Tipo == "WiFi" ? "Wi-Fi" : T("cable", "wired");
            Seccion(g, T("Red", "Network") + " · " + conex, ref y);
            {
                Rectangle r = new Rectangle(x, y, w, S(118));
                Tarjeta(g, r, tarj);
                int mitad = (w - S(24)) / 2;
                Txt(g, "↓ " + T("Bajada", "Download"), fChico, gris, x + S(12), y + S(8), mitad, TextFormatFlags.Left);
                Txt(g, "↑ " + T("Subida", "Upload"), fChico, gris, x + S(12) + mitad, y + S(8), mitad, TextFormatFlags.Left);
                Txt(g, baja < 0 ? "…" : Vel(baja), fGrande, acento, x + S(10), y + S(22), mitad, TextFormatFlags.Left);
                Txt(g, baja < 0 ? "…" : Vel(sube), fGrande, subida, x + S(10) + mitad, y + S(22), mitad, TextFormatFlags.Left);
                Grafico(g, new Rectangle(x + S(12), y + S(56), w - S(24), S(34)));
                string det;
                if (enlace == null) det = T("Ninguna placa de red conectada", "No network adapter connected");
                else if (wifi != null)
                {
                    det = MonitorRed.PhyTexto(wifi.Phy);
                    det += (det != "" ? " · " : "") + T("señal ", "signal ") + wifi.Senal + " %";
                    if (wifi.RxKbps > 0) det += " · " + T("enlace ", "link ") + (wifi.RxKbps / 1000) + " Mbps";
                }
                else det = enlace.Desc + (enlace.Vel > 0 ? " · " + (enlace.Vel / 1000000) + " Mbps" : "");
                Txt(g, det, fChico, gris, x + S(12), y + S(96), w - S(24), TextFormatFlags.Left);
                y += r.Height + S(Sep);
            }

            // Botones
            y += S(8);
            botones.Clear();
            int n2 = textosBot.Count, gap = S(6), bw = (w - gap * (n2 - 1)) / n2;
            MethodInvoker[] acc = actualizar != null ? new MethodInvoker[] { abrir, actualizar, salir } : new MethodInvoker[] { abrir, salir };
            for (int i = 0; i < n2; i++)
            {
                Rectangle r = new Rectangle(x + i * (bw + gap), y, bw, S(36));
                botones.Add(new KeyValuePair<Rectangle, MethodInvoker>(r, acc[i]));
                bool prim = i == 0;
                Color bg = sobre == i ? encima : tarj;
                using (GraphicsPath gp = Redondo(r, S(10)))
                {
                    using (SolidBrush b = new SolidBrush(bg)) g.FillPath(b, gp);
                    using (Pen p = new Pen(prim ? acento : linea)) g.DrawPath(p, gp);
                }
                TextRenderer.DrawText(g, textosBot[i], fNombre, r, prim ? acento : texto, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine);
            }
        }

        static string Icono(Baterias.Tipo t)
        {
            switch (t)
            {
                case Baterias.Tipo.Mouse: return "";
                case Baterias.Tipo.Teclado: return "";
                case Baterias.Tipo.Auriculares: return "";
                case Baterias.Tipo.Mando: return "";
                case Baterias.Tipo.Pc: return "";
            }
            return "";   // Bluetooth
        }

        // Pila chica: cuerpo con borde, relleno segun el porcentaje y el borne a la derecha
        void Pila(Graphics g, int x, int y, int pct, Color c)
        {
            Rectangle cuerpo = new Rectangle(x, y, S(24), S(12));
            using (GraphicsPath gp = Redondo(cuerpo, S(4)))
            using (Pen p = new Pen(gris, Math.Max(1f, k)))
                g.DrawPath(p, gp);
            using (SolidBrush b = new SolidBrush(gris)) g.FillRectangle(b, cuerpo.Right + S(1), y + S(4), S(2), S(4));
            int ancho = (int)Math.Round((cuerpo.Width - S(4)) * Math.Max(0, Math.Min(100, pct)) / 100.0);
            if (ancho > 0) using (SolidBrush b = new SolidBrush(c)) g.FillRectangle(b, x + S(2), y + S(2), ancho, cuerpo.Height - S(4) + 1);
        }

        void Barra(Graphics g, Rectangle r, double f, Color c)
        {
            using (GraphicsPath gp = Redondo(r, r.Height))
            using (SolidBrush b = new SolidBrush(linea)) g.FillPath(b, gp);
            int ancho = (int)Math.Round(r.Width * Math.Max(0, Math.Min(1, f)));
            if (ancho >= r.Height)
                using (GraphicsPath gp = Redondo(new Rectangle(r.X, r.Y, ancho, r.Height), r.Height))
                using (SolidBrush b = new SolidBrush(c)) g.FillPath(b, gp);
        }

        // El ultimo minuto: bajada como area verde, subida como linea azul (misma escala)
        void Grafico(Graphics g, Rectangle r)
        {
            using (Pen p = new Pen(linea)) g.DrawLine(p, r.Left, r.Bottom, r.Right, r.Bottom);
            if (histB.Count < 2) return;
            double max = 1;
            foreach (double v in histB) max = Math.Max(max, v);
            foreach (double v in histS) max = Math.Max(max, v);
            float paso = r.Width / (float)(Hist - 1);
            int ini = Hist - histB.Count;
            PointF[] pb = new PointF[histB.Count], ps = new PointF[histS.Count];
            for (int i = 0; i < histB.Count; i++)
            {
                float px = r.Left + (ini + i) * paso;
                pb[i] = new PointF(px, (float)(r.Bottom - histB[i] / max * r.Height));
                ps[i] = new PointF(px, (float)(r.Bottom - histS[i] / max * r.Height));
            }
            using (GraphicsPath gp = new GraphicsPath())
            {
                gp.AddLine(pb[0].X, r.Bottom, pb[0].X, pb[0].Y);
                gp.AddLines(pb);
                gp.AddLine(pb[pb.Length - 1].X, pb[pb.Length - 1].Y, pb[pb.Length - 1].X, r.Bottom);
                gp.CloseFigure();
                using (SolidBrush b = new SolidBrush(Color.FromArgb(osc ? 60 : 45, acento))) g.FillPath(b, gp);
            }
            using (Pen p = new Pen(acento, 1.5f * k)) g.DrawLines(p, pb);
            using (Pen p = new Pen(subida, 1.5f * k)) g.DrawLines(p, ps);
        }

        static CultureInfo Cult { get { return Modulo.Idioma == "en" ? CultureInfo.InvariantCulture : CultureInfo.CurrentCulture; } }
        static string Gb(double v) { return v.ToString("0.0", Cult) + " GB"; }
        static string Vel(double mbps)
        {
            if (mbps < 1) return (mbps * 1000).ToString("0", Cult) + " kbps";
            if (mbps < 10) return mbps.ToString("0.0", Cult) + " Mbps";
            return mbps.ToString("0", Cult) + " Mbps";
        }

        // ---------- Mouse ----------
        int BotonEn(Point p) { for (int i = 0; i < botones.Count; i++) if (botones[i].Key.Contains(p)) return i; return -1; }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            int b = BotonEn(e.Location);
            if (b != sobre) { sobre = b; Cursor = b >= 0 ? Cursors.Hand : Cursors.Default; Invalidate(); }
            base.OnMouseMove(e);
        }

        protected override void OnMouseLeave(EventArgs e) { if (sobre >= 0) { sobre = -1; Invalidate(); } base.OnMouseLeave(e); }

        protected override void OnMouseClick(MouseEventArgs e)
        {
            base.OnMouseClick(e);
            if (e.Button != MouseButtons.Left) return;
            int b = BotonEn(e.Location);
            if (b < 0) return;
            MethodInvoker a = botones[b].Value;
            Close();
            a();
        }
    }
}
