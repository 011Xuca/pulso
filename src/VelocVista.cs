// Ventana de la prueba de velocidad: velocimetro con aguja, ping / bajada / subida arriba y, abajo, desde donde sale tu internet.
// Siempre oscura (como un velocimetro). Corre la medicion de Veloc.cs en un hilo y se redibuja con un timer; el hilo solo toca
// campos, nunca controles.
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Threading;
using System.Windows.Forms;

namespace Xuca
{
    internal class VelocForm : Form
    {
        static readonly Color Fondo = Color.FromArgb(10, 11, 28), Pista = Color.FromArgb(26, 30, 62), Tenue = Color.FromArgb(112, 118, 148),
            Claro = Color.FromArgb(235, 238, 250), Cian = Color.FromArgb(70, 224, 255), Verde = Color.FromArgb(120, 255, 140), Rojo = Color.FromArgb(255, 110, 110);
        // La escala no es lineal (como en los velocimetros de internet): se ve bien tanto con 20 Mbps como con 500; si pasa de 480, se cambia a la de gigabit
        static readonly double[] EscalaA = { 0, 2, 5, 10, 20, 50, 150, 300, 500 };
        static readonly double[] EscalaB = { 0, 10, 50, 100, 250, 500, 750, 1000, 2000 };

        readonly bool en;
        readonly float k = 1;
        readonly object cv = new object();
        int fase;            // 0 ping y ubicacion, 1 bajada, 2 subida, 3 termino
        double vivo, aguja;  // velocidad del ultimo segundo / la que muestra la aguja (suavizada)
        volatile bool cancelar;
        ResVeloc r = new ResVeloc();
        double[] escala = EscalaA;
        readonly System.Windows.Forms.Timer t = new System.Windows.Forms.Timer();
        readonly Button bRepetir = new Button(), bCerrar = new Button();
        readonly Font fValor = new Font("Segoe UI Light", 24f), fGrande = new Font("Segoe UI Light", 36f), fEtiqueta = new Font("Segoe UI Semibold", 10.5f),
            fUnidad = new Font("Segoe UI", 10f), fFila = new Font("Segoe UI", 12f), fFila2 = new Font("Segoe UI", 9.5f), fAviso = new Font("Segoe UI Semibold", 12f);
        static readonly StringFormat Centro = new StringFormat { Alignment = StringAlignment.Center };

        // El resultado si la prueba llego al final (para dejarlo en la pestana Red); null si se cerro antes
        public ResVeloc Resultado { get { return r.Listo ? r : null; } }

        string T(string es, string ing) { return en ? ing : es; }

        public VelocForm(bool ingles)
        {
            en = ingles;
            try { k = DeviceDpi / 96f; } catch { }
            Text = T("Prueba de velocidad", "Speed test");
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false; MinimizeBox = false; ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            BackColor = Fondo;
            DoubleBuffered = true;
            ClientSize = new Size((int)(440 * k), (int)(660 * k));

            bRepetir.Text = T("Repetir", "Repeat"); bCerrar.Text = T("Cerrar", "Close");
            foreach (Button b in new Button[] { bRepetir, bCerrar })
            {
                b.FlatStyle = FlatStyle.Flat; b.BackColor = Pista; b.ForeColor = Claro; b.Cursor = Cursors.Hand;
                b.FlatAppearance.BorderColor = Color.FromArgb(70, 78, 120);
                b.Font = new Font("Segoe UI", 10f);
                b.Size = new Size((int)(120 * k), (int)(36 * k));
                b.Top = (int)(606 * k);
                Controls.Add(b);
            }
            bRepetir.Left = (int)(90 * k); bCerrar.Left = (int)(230 * k);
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
                foreach (Font f in new Font[] { fValor, fGrande, fEtiqueta, fUnidad, fFila, fFila2, fAviso }) f.Dispose();
            }
            base.Dispose(disposing);
        }

        void Empezar()
        {
            ResVeloc mio = new ResVeloc();
            r = mio;
            lock (cv) { fase = 0; vivo = 0; }
            aguja = 0; escala = EscalaA;
            cancelar = false;
            bRepetir.Visible = false;
            Thread th = new Thread(delegate ()
            {
                try { Veloc.Medir(mio, delegate (int f, double v) { lock (cv) { fase = f; vivo = v; } }, delegate { return cancelar; }); }
                catch { mio.Fallo = true; mio.Listo = true; }
                lock (cv) { if (r == mio && mio.Listo) fase = 3; }
            });
            th.IsBackground = true;
            th.Start();
        }

        void Tick(object s, EventArgs e)
        {
            int f; double v;
            lock (cv) { f = fase; v = vivo; }
            double objetivo = (f == 1 || f == 2) ? v : 0;
            if (objetivo > 480) escala = EscalaB;
            aguja += (objetivo - aguja) * 0.15;
            if (Math.Abs(objetivo - aguja) < 0.05) aguja = objetivo;
            bRepetir.Visible = f == 3;
            Invalidate();
        }

        // 0..1 sobre el arco: entre cada par de numeros de la escala, lineal
        double Fraccion(double v)
        {
            double[] e = escala;
            if (v <= 0) return 0;
            if (v >= e[e.Length - 1]) return 1;
            for (int i = 1; i < e.Length; i++)
                if (v <= e[i]) return (i - 1 + (v - e[i - 1]) / (e[i] - e[i - 1])) / (e.Length - 1);
            return 1;
        }

        static string Num(double v) { return v.ToString(v >= 100 ? "0" : "0.0"); }

        void Columna(Graphics g, float x, string etiqueta, string unidad, string valor, bool activa)
        {
            using (Brush b = new SolidBrush(activa ? Cian : Tenue)) g.DrawString(etiqueta, fEtiqueta, b, x, 26, Centro);
            using (Brush b = new SolidBrush(valor != null ? Claro : Tenue)) g.DrawString(valor ?? "···", fValor, b, x, 50, Centro);
            using (Brush b = new SolidBrush(Tenue)) g.DrawString(unidad, fUnidad, b, x, 94, Centro);
        }

        // Icono de la fila de abajo: un circulo con un globo (servidor) o con tres puntos (proveedor)
        static void Icono(Graphics g, float x, float y, bool globo)
        {
            using (Pen p = new Pen(Tenue, 1.6f))
            {
                g.DrawEllipse(p, x, y, 34, 34);
                if (globo)
                {
                    g.DrawEllipse(p, x + 11, y, 12, 34);
                    g.DrawLine(p, x, y + 17, x + 34, y + 17);
                }
                else
                {
                    using (Brush b = new SolidBrush(Tenue))
                        for (int i = 0; i < 3; i++) g.FillEllipse(b, x + 8 + i * 8, y + 15, 4, 4);
                }
            }
        }

        protected override void OnPaint(PaintEventArgs pe)
        {
            base.OnPaint(pe);
            Graphics g = pe.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            g.ScaleTransform(k, k);
            int f; lock (cv) { f = fase; }
            ResVeloc x = r;

            Columna(g, 80, "PING", "ms", x.Ping >= 0 ? x.Ping.ToString() : null, f == 0);
            Columna(g, 220, T("BAJADA", "DOWNLOAD"), "Mbps", x.BajaPico > 0 ? Num(x.BajaPico) : null, f == 1);
            Columna(g, 360, T("SUBIDA", "UPLOAD"), "Mbps", x.SubePico > 0 ? Num(x.SubePico) : null, f == 2);

            // Velocimetro: arco de 270 grados con el hueco abajo; lo recorrido se pinta de celeste a verde
            const float cx = 220, cy = 290, rad = 130, grosor = 24;
            RectangleF rc = new RectangleF(cx - rad, cy - rad, 2 * rad, 2 * rad);
            using (Pen pista = new Pen(Pista, grosor))
            {
                pista.StartCap = LineCap.Round; pista.EndCap = LineCap.Round;
                g.DrawArc(pista, rc, 135, 270);
            }
            double fr = Fraccion(aguja);
            if (fr > 0.004)
            {
                using (LinearGradientBrush lg = new LinearGradientBrush(new PointF(cx - rad, cy), new PointF(cx + rad, cy), Cian, Verde))
                using (Pen p = new Pen(lg, grosor))
                {
                    p.StartCap = LineCap.Round; p.EndCap = LineCap.Round;
                    g.DrawArc(p, rc, 135, (float)(270 * fr));
                }
            }
            using (Brush bt = new SolidBrush(Tenue))
                for (int i = 0; i < escala.Length; i++)
                {
                    double ang = (135 + 270.0 * i / (escala.Length - 1)) * Math.PI / 180;
                    string s = ((int)escala[i]).ToString();
                    SizeF sz = g.MeasureString(s, fUnidad);
                    g.DrawString(s, fUnidad, bt, cx + (float)Math.Cos(ang) * (rad - 40) - sz.Width / 2, cy + (float)Math.Sin(ang) * (rad - 40) - sz.Height / 2);
                }
            // Aguja: una cuña que se desvanece hacia el centro
            double a = (135 + 270 * fr) * Math.PI / 180;
            float ux = (float)Math.Cos(a), uy = (float)Math.Sin(a);
            PointF punta = new PointF(cx + ux * 84, cy + uy * 84), baseC = new PointF(cx + ux * 22, cy + uy * 22);
            PointF[] cuna = { punta, new PointF(baseC.X - uy * 7, baseC.Y + ux * 7), new PointF(baseC.X + uy * 7, baseC.Y - ux * 7) };
            using (LinearGradientBrush ag = new LinearGradientBrush(baseC, punta, Color.FromArgb(0, 255, 255, 255), Color.White))
                g.FillPolygon(ag, cuna);

            // Numero grande (mientras mide) o resumen (al terminar)
            if (f == 1 || f == 2)
            {
                using (Brush b = new SolidBrush(Claro)) g.DrawString(aguja.ToString("0.00"), fGrande, b, cx, 395, Centro);
                using (Brush b = new SolidBrush(Cian)) g.DrawString((f == 1 ? "↓ " : "↑ ") + "Mbps", fUnidad, b, cx, 452, Centro);
            }
            else if (f == 3 && !x.Fallo)
            {
                using (Brush b = new SolidBrush(Claro)) g.DrawString(T("Listo", "Done"), fGrande, b, cx, 395, Centro);
                using (Brush b = new SolidBrush(Tenue))
                    g.DrawString(T("promedio ↓ ", "average ↓ ") + Num(x.BajaProm) + "  ↑ " + Num(x.SubeProm) + " Mbps   ·   " + T("gastó ", "used ") + Bytes(x.Bytes), fUnidad, b, cx, 452, Centro);
            }
            else if (f == 3)
            {
                using (Brush b = new SolidBrush(Rojo)) g.DrawString(T("No se pudo hacer la prueba", "The test could not run"), fAviso, b, cx, 400, Centro);
                using (Brush b = new SolidBrush(Tenue)) g.DrawString(T("Revisá la conexión, el firewall, la VPN o el proxy.", "Check your connection, firewall, VPN or proxy."), fUnidad, b, cx, 430, Centro);
            }
            else
            {
                using (Brush b = new SolidBrush(Tenue)) g.DrawString(T("Preparando...", "Getting ready..."), fAviso, b, cx, 410, Centro);
            }

            // Desde donde sale tu internet (solo se ve aca)
            string lugar = Junta(x.Ciudad, x.Region, x.Pais);
            Icono(g, 40, 505, true);
            using (Brush b = new SolidBrush(Claro)) g.DrawString("Cloudflare", fFila, b, 90, 502);
            using (Brush b = new SolidBrush(Tenue)) g.DrawString(lugar != "" ? lugar : (f >= 1 ? T("ubicación desconocida", "unknown location") : "..."), fFila2, b, 90, 526);
            Icono(g, 40, 560, false);
            using (Brush b = new SolidBrush(Claro)) g.DrawString(!string.IsNullOrEmpty(x.Proveedor) ? x.Proveedor : (f >= 1 ? T("proveedor desconocido", "unknown provider") : "..."), fFila, b, 90, 557);
            using (Brush b = new SolidBrush(Tenue)) g.DrawString(!string.IsNullOrEmpty(x.Ip) ? "IP " + x.Ip : "", fFila2, b, 90, 581);
        }

        static string Junta(params string[] partes)
        {
            System.Collections.Generic.List<string> l = new System.Collections.Generic.List<string>();
            foreach (string s in partes) if (!string.IsNullOrEmpty(s) && !l.Contains(s)) l.Add(s);
            return string.Join(", ", l.ToArray());
        }

        static string Bytes(long b)
        {
            if (b >= 1073741824L) return (b / 1073741824.0).ToString("0.0") + " GB";
            return (b / 1048576.0).ToString("0") + " MB";
        }
    }
}
