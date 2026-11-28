// Ventana de la prueba de velocidad: un "pulso" en vivo. Arriba, ping / bajada / subida en tarjetas; en el medio, la curva de la
// velocidad segundo a segundo (bajada y despues subida, con el pico marcado); abajo, desde donde sale tu internet.
// Usa los colores y el tema (claro u oscuro) de Pulso. Corre la medicion de Veloc.cs en un hilo y se redibuja con un timer;
// el hilo solo toca campos, nunca controles.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Threading;
using System.Windows.Forms;

namespace Xuca
{
    internal class VelocForm : Form
    {
        struct Muestra { public int Fase; public double T, V; }   // T = segundos desde que empezo esa fase

        readonly bool en;
        readonly float k = 1;
        // Mismos colores que la ventana principal de Pulso
        readonly Color fondo, tarj, linea, texto, gris, acento, azul, alerta;

        readonly object cv = new object();
        int fase;                            // 0 ping y ubicacion, 1 bajada, 2 subida, 3 termino
        double vivo, mostrado, ymax = 50;    // velocidad del ultimo segundo / la que se muestra (suavizada) / tope del grafico (suavizado)
        readonly List<Muestra> muestras = new List<Muestra>();
        readonly double[] inicio = new double[3];
        Stopwatch reloj = Stopwatch.StartNew();
        volatile bool cancelar;
        ResVeloc r = new ResVeloc();
        readonly System.Windows.Forms.Timer t = new System.Windows.Forms.Timer();
        readonly Button bRepetir = new Button(), bCerrar = new Button();
        readonly Font fEtiqueta = new Font("Segoe UI Semibold", 8.5f), fValor = new Font("Segoe UI Light", 25f), fGrande = new Font("Segoe UI Light", 34f),
            fUnidad = new Font("Segoe UI", 9.5f), fPeq = new Font("Segoe UI", 8.5f), fFila = new Font("Segoe UI Semibold", 11f), fAviso = new Font("Segoe UI Semibold", 12f);
        static readonly StringFormat Der = new StringFormat { Alignment = StringAlignment.Far }, Cen = new StringFormat { Alignment = StringAlignment.Center };
        static readonly double[] Topes = { 10, 25, 50, 100, 250, 500, 1000, 2500, 5000, 10000 };

        // El resultado si la prueba llego al final (para dejarlo en la pestana Red); null si se cerro antes
        public ResVeloc Resultado { get { return r.Listo ? r : null; } }

        string T(string es, string ing) { return en ? ing : es; }

        public VelocForm(bool ingles, bool oscuro)
        {
            en = ingles;
            try { k = DeviceDpi / 96f; } catch { }
            fondo = oscuro ? Color.FromArgb(20, 22, 27) : Color.FromArgb(243, 244, 246);
            tarj = oscuro ? Color.FromArgb(28, 32, 39) : Color.White;
            linea = oscuro ? Color.FromArgb(46, 52, 64) : Color.FromArgb(209, 213, 219);
            texto = oscuro ? Color.White : Color.FromArgb(17, 24, 39);
            gris = oscuro ? Color.FromArgb(150, 160, 175) : Color.FromArgb(107, 114, 128);
            acento = oscuro ? Color.FromArgb(74, 222, 128) : Color.FromArgb(21, 128, 61);
            azul = oscuro ? Color.FromArgb(56, 189, 248) : Color.FromArgb(2, 132, 199);
            alerta = oscuro ? Color.FromArgb(248, 113, 113) : Color.FromArgb(185, 28, 28);

            Text = T("Prueba de velocidad", "Speed test");
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false; MinimizeBox = false; ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            BackColor = fondo;
            DoubleBuffered = true;
            ClientSize = new Size((int)(480 * k), (int)(626 * k));

            bRepetir.Text = T("Repetir", "Repeat"); bCerrar.Text = T("Cerrar", "Close");
            foreach (Button b in new Button[] { bRepetir, bCerrar })
            {
                b.FlatStyle = FlatStyle.Flat; b.Cursor = Cursors.Hand;
                b.Font = new Font("Segoe UI Semibold", 9.5f);
                b.Size = new Size((int)(112 * k), (int)(36 * k));
                b.Top = (int)(570 * k);
                Controls.Add(b);
            }
            bRepetir.BackColor = acento; bRepetir.ForeColor = oscuro ? Color.FromArgb(10, 30, 18) : Color.White;
            bRepetir.FlatAppearance.BorderSize = 0;
            bCerrar.BackColor = tarj; bCerrar.ForeColor = texto;
            bCerrar.FlatAppearance.BorderColor = linea;
            bCerrar.FlatAppearance.MouseOverBackColor = oscuro ? Color.FromArgb(32, 46, 40) : Color.FromArgb(236, 247, 240);
            bCerrar.Left = (int)((480 - 16 - 112) * k); bRepetir.Left = (int)((480 - 16 - 112 - 8 - 112) * k);
            bRepetir.Visible = false;
            bRepetir.Click += delegate { Empezar(); };
            bCerrar.Click += delegate { Close(); };
            CancelButton = bCerrar;

            t.Interval = 30;
            t.Tick += Tick;
            Shown += delegate { Empezar(); t.Start(); };
            FormClosing += delegate { cancelar = true; t.Stop(); };
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                t.Dispose();
                foreach (Font f in new Font[] { fEtiqueta, fValor, fGrande, fUnidad, fPeq, fFila, fAviso }) f.Dispose();
            }
            base.Dispose(disposing);
        }

        void Empezar()
        {
            ResVeloc mio = new ResVeloc();
            r = mio;
            lock (cv) { fase = 0; vivo = 0; muestras.Clear(); reloj = Stopwatch.StartNew(); }
            mostrado = 0; ymax = 50;
            cancelar = false;
            bRepetir.Visible = false;
            Thread th = new Thread(delegate ()
            {
                int ultima = 0;
                try
                {
                    Veloc.Medir(mio, delegate (int f, double v)
                    {
                        lock (cv)
                        {
                            double ahora = reloj.Elapsed.TotalSeconds;
                            if (f != ultima) { ultima = f; inicio[f] = ahora; }
                            fase = f; vivo = v;
                            if (f > 0) { Muestra m; m.Fase = f; m.T = ahora - inicio[f]; m.V = v; muestras.Add(m); }
                        }
                    }, delegate { return cancelar; });
                }
                catch { mio.Fallo = true; mio.Listo = true; }
                lock (cv) { if (r == mio && mio.Listo) fase = 3; }
            });
            th.IsBackground = true;
            th.Start();
        }

        void Tick(object s, EventArgs e)
        {
            int f; double v, tope = 0;
            lock (cv) { f = fase; v = vivo; foreach (Muestra m in muestras) if (m.V > tope) tope = m.V; }
            mostrado += ((f == 1 || f == 2 ? v : 0) - mostrado) * 0.2;
            double objetivo = Topes[Topes.Length - 1];
            foreach (double c in Topes) if (c >= tope * 1.15) { objetivo = c; break; }
            ymax += (objetivo - ymax) * 0.12;
            bRepetir.Visible = f == 3;
            Invalidate();
        }

        static string Num(double v) { return v.ToString(v >= 100 ? "0" : "0.0"); }

        static GraphicsPath Redondo(float x, float y, float w, float h, float rad)
        {
            GraphicsPath p = new GraphicsPath();
            float d = rad * 2;
            p.AddArc(x, y, d, d, 180, 90); p.AddArc(x + w - d, y, d, d, 270, 90);
            p.AddArc(x + w - d, y + h - d, d, d, 0, 90); p.AddArc(x, y + h - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        void Caja(Graphics g, float x, float y, float w, float h, Color borde, float grosor)
        {
            using (GraphicsPath p = Redondo(x, y, w, h, 10))
            {
                using (Brush b = new SolidBrush(tarj)) g.FillPath(b, p);
                using (Pen pen = new Pen(borde, grosor)) g.DrawPath(pen, p);
            }
        }

        void Tarjeta(Graphics g, float x, string etiqueta, string unidad, string valor, Color color, bool activa, bool pasada)
        {
            const float y = 16, w = 144, h = 88;
            int pulso = (int)(130 + 125 * Math.Sin(Environment.TickCount / 220.0));   // la tarjeta activa late
            Caja(g, x, y, w, h, activa ? Color.FromArgb(Math.Max(60, Math.Min(255, pulso)), color) : linea, activa ? 2f : 1f);
            using (Brush b = new SolidBrush(color)) g.FillEllipse(b, x + 14, y + 14, 7, 7);
            using (Brush b = new SolidBrush(activa ? color : gris)) g.DrawString(etiqueta, fEtiqueta, b, x + 27, y + 10);
            using (Brush b = new SolidBrush(valor != null ? texto : gris)) g.DrawString(valor ?? (pasada ? "—" : "···"), fValor, b, x + 11, y + 28);
            using (Brush b = new SolidBrush(gris)) g.DrawString(unidad, fUnidad, b, x + 14, y + 66);
        }

        // Pin (donde estas) o barras de señal (tu proveedor), con el color de acento
        void Icono(Graphics g, float x, float y, bool pin)
        {
            using (Pen p = new Pen(acento, 2f))
            using (Brush b = new SolidBrush(acento))
            {
                if (pin)
                {
                    g.DrawEllipse(p, x + 6, y + 2, 16, 16);
                    g.FillEllipse(b, x + 11, y + 7, 6, 6);
                    g.DrawLine(p, x + 14, y + 18, x + 14, y + 26);
                }
                else
                    for (int i = 0; i < 4; i++) g.FillRectangle(b, x + 3 + i * 6, y + 22 - (i + 1) * 5, 4, (i + 1) * 5);
            }
        }

        protected override void OnPaint(PaintEventArgs pe)
        {
            base.OnPaint(pe);
            Graphics g = pe.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            g.ScaleTransform(k, k);
            int f; List<Muestra> ms;
            lock (cv) { f = fase; ms = new List<Muestra>(muestras); }
            ResVeloc x = r;

            Tarjeta(g, 16, "PING", "ms", x.Ping >= 0 ? x.Ping.ToString() : null, texto, f == 0, f > 0);
            Tarjeta(g, 168, T("BAJADA", "DOWNLOAD"), "Mbps", x.BajaPico > 0 ? Num(x.BajaPico) : null, acento, f == 1, f > 1);
            Tarjeta(g, 320, T("SUBIDA", "UPLOAD"), "Mbps", x.SubePico > 0 ? Num(x.SubePico) : null, azul, f == 2, f > 2);

            // ---- Grafico en vivo ----
            Caja(g, 16, 120, 448, 300, linea, 1f);
            if (f == 1 || f == 2)
            {
                Color c = f == 1 ? acento : azul;
                using (Brush b = new SolidBrush(texto)) g.DrawString(mostrado.ToString("0.00"), fGrande, b, 28, 126);
                using (Brush b = new SolidBrush(c)) g.DrawString((f == 1 ? "↓ " : "↑ ") + "Mbps", fUnidad, b, 32, 176);
            }
            else if (f == 3 && !x.Fallo)
            {
                using (Brush b = new SolidBrush(acento)) g.DrawString(T("Listo", "Done"), fGrande, b, 28, 126);
                string prom = (x.BajaLimitada ? "" : "↓ " + Num(x.BajaProm) + "  ") + (x.SubeLimitada ? "" : "↑ " + Num(x.SubeProm) + "  ");
                using (Brush b = new SolidBrush(gris)) g.DrawString(T("promedio ", "average ") + prom + "Mbps", fUnidad, b, 32, 176);
                if (x.BajaLimitada || x.SubeLimitada)
                    using (Brush b = new SolidBrush(alerta))
                        g.DrawString((x.BajaLimitada ? T("Bajada", "Download") : T("Subida", "Upload")) + T(" sin medir: los servidores no respondieron o limitan pruebas seguidas. Esperá unos minutos.", " not measured: the servers did not answer or limit tests in a row. Wait a few minutes."), fPeq, b, 32, 194);
            }
            else if (f == 3)
            {
                bool lim = x.BajaLimitada || x.SubeLimitada;
                using (Brush b = new SolidBrush(alerta)) g.DrawString(lim ? T("Los servidores no dejaron medir", "The servers did not allow the test") : T("No se pudo hacer la prueba", "The test could not run"), fAviso, b, 28, 134);
                using (Brush b = new SolidBrush(gris)) g.DrawString(lim ? T("No respondieron o hubo muchas pruebas seguidas. Probá en unos minutos.", "They did not answer or there were too many tests in a row. Try in a few minutes.") : T("Revisá la conexión, el firewall, la VPN o el proxy.", "Check your connection, firewall, VPN or proxy."), fUnidad, b, 30, 160);
            }
            else
                using (Brush b = new SolidBrush(gris)) g.DrawString(T("Preparando...", "Getting ready..."), fAviso, b, 28, 138);
            using (Brush b = new SolidBrush(gris)) g.DrawString(f >= 1 ? x.Servidor : "speed.cloudflare.com", fPeq, b, 448, 134, Der);

            const float izq = 62, der = 448, arriba = 214, abajo = 386;
            float anchoBaja = (der - izq) * Veloc.SegBaja / (float)(Veloc.SegBaja + Veloc.SegSube), xDiv = izq + anchoBaja;
            using (Pen p = new Pen(linea, 1f) { DashStyle = DashStyle.Dot })
            using (Brush b = new SolidBrush(gris))
                for (int i = 0; i <= 2; i++)
                {
                    float gy = abajo - (abajo - arriba) * i / 2f;
                    using (Pen pl = new Pen(linea, 1f)) g.DrawLine(i == 0 ? pl : p, izq, gy, der, gy);
                    g.DrawString(Num(ymax * i / 2), fPeq, b, izq - 6, gy - 8, Der);
                }
            using (Pen p = new Pen(linea, 1f) { DashStyle = DashStyle.Dash }) g.DrawLine(p, xDiv, arriba, xDiv, abajo + 4);
            using (Brush b = new SolidBrush(f == 1 ? acento : gris)) g.DrawString(T("BAJADA", "DOWNLOAD"), fEtiqueta, b, izq + anchoBaja / 2, abajo + 8, Cen);
            using (Brush b = new SolidBrush(f == 2 ? azul : gris)) g.DrawString(T("SUBIDA", "UPLOAD"), fEtiqueta, b, xDiv + (der - xDiv) / 2, abajo + 8, Cen);

            g.SetClip(new RectangleF(izq - 2, arriba - 6, der - izq + 12, abajo - arriba + 12));
            for (int fs = 1; fs <= 2; fs++)
            {
                List<PointF> pts = new List<PointF>();
                float x0 = fs == 1 ? izq : xDiv, ancho = fs == 1 ? anchoBaja : der - xDiv;
                double seg = fs == 1 ? Veloc.SegBaja : Veloc.SegSube, pico = 0; PointF ppico = PointF.Empty;
                foreach (Muestra m in ms)
                {
                    if (m.Fase != fs) continue;
                    PointF pt = new PointF(x0 + ancho * (float)Math.Min(1, m.T / seg), abajo - (abajo - arriba) * (float)Math.Min(1, m.V / ymax));
                    if (pts.Count > 0 && pt.X <= pts[pts.Count - 1].X) continue;
                    pts.Add(pt);
                    if (m.V > pico) { pico = m.V; ppico = pt; }
                }
                if (pts.Count < 2) continue;
                Color c = fs == 1 ? acento : azul;
                using (GraphicsPath area = new GraphicsPath())
                {
                    area.AddCurve(pts.ToArray(), 0.35f);
                    area.AddLine(pts[pts.Count - 1].X, abajo, pts[0].X, abajo);
                    area.CloseFigure();
                    using (LinearGradientBrush lg = new LinearGradientBrush(new RectangleF(izq, arriba, der - izq, abajo - arriba + 1), Color.FromArgb(90, c), Color.FromArgb(0, c), 90f))
                        g.FillPath(lg, area);
                }
                using (Pen p = new Pen(c, 2.6f) { LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round })
                    g.DrawCurve(p, pts.ToArray(), 0.35f);
                if (f == fs)
                {
                    // El punto del final late: es lo que da la idea de "pulso"
                    PointF cabeza = pts[pts.Count - 1];
                    float rr = 5 + 4 * (float)(0.5 + 0.5 * Math.Sin(Environment.TickCount / 140.0));
                    using (Brush b = new SolidBrush(Color.FromArgb(70, c))) g.FillEllipse(b, cabeza.X - rr - 2, cabeza.Y - rr - 2, (rr + 2) * 2, (rr + 2) * 2);
                    using (Brush b = new SolidBrush(c)) g.FillEllipse(b, cabeza.X - 4, cabeza.Y - 4, 8, 8);
                }
                else if (f > fs && pico > 0)
                {
                    using (Brush b = new SolidBrush(tarj)) g.FillEllipse(b, ppico.X - 4, ppico.Y - 4, 8, 8);
                    using (Pen p = new Pen(c, 2f)) g.DrawEllipse(p, ppico.X - 4, ppico.Y - 4, 8, 8);
                    using (Brush b = new SolidBrush(c)) g.DrawString(T("pico ", "peak ") + Num(pico), fPeq, b, Math.Min(ppico.X, der - 40), Math.Max(arriba - 4, ppico.Y - 22), Cen);
                }
            }
            g.ResetClip();

            // ---- Desde donde sale tu internet (solo se ve aca) ----
            Caja(g, 16, 436, 448, 116, linea, 1f);
            string lugar = Junta(x.Ciudad, x.Region, x.Pais);
            Icono(g, 34, 452, true);
            using (Brush b = new SolidBrush(texto)) g.DrawString(lugar != "" ? lugar : (f >= 1 ? T("ubicación desconocida", "unknown location") : "..."), fFila, b, 76, 449);
            using (Brush b = new SolidBrush(gris)) g.DrawString(T("tu ubicación aproximada, por IP", "your approximate location, by IP"), fPeq, b, 76, 472);
            Icono(g, 34, 502, false);
            using (Brush b = new SolidBrush(texto)) g.DrawString(!string.IsNullOrEmpty(x.Proveedor) ? x.Proveedor : (f >= 1 ? T("proveedor desconocido", "unknown provider") : "..."), fFila, b, 76, 497);
            using (Brush b = new SolidBrush(gris)) g.DrawString(!string.IsNullOrEmpty(x.Ip) ? T("tu proveedor · IP ", "your provider · IP ") + x.Ip : T("tu proveedor de internet", "your internet provider"), fPeq, b, 76, 520);
        }

        static string Junta(params string[] partes)
        {
            List<string> l = new List<string>();
            foreach (string s in partes) if (!string.IsNullOrEmpty(s) && !l.Contains(s)) l.Add(s);
            return string.Join(", ", l.ToArray());
        }
    }
}
