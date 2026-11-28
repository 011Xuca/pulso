// Pulso: que avisar y que no (Ajustes > Avisos). Un solo lugar decide: cada modulo pregunta Avisos.Activo(clave, nivel)
// justo antes de registrar un aviso; si da false, no se muestra, no se anota en el registro ni suma al contador.
// Por defecto todo esta activo: un ajustes_monitores.txt sin estas claves (o con valores raros) se comporta igual que antes.
// Se guarda como aviso_<clave>=0|1 y aviso_nivel=todo|avisos|fallas.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Xuca
{
    internal static class Avisos
    {
        internal class Cat { public string Clave, Es, En; public Cat(string c, string es, string en) { Clave = c; Es = es; En = en; } }
        internal class Grupo { public string Es, En; public Cat[] Cats; public Grupo(string es, string en, params Cat[] c) { Es = es; En = en; Cats = c; } }

        // Las claves son las que usan los modulos: no cambiarlas (quedan guardadas en los ajustes del usuario)
        internal static readonly Grupo[] Grupos =
        {
            new Grupo("Red", "Network",
                new Cat("red_corte", "Cortes de internet", "Internet drops"),
                new Cat("red_lag", "Ping alto o lag", "High ping or lag"),
                new Cat("red_normal", "El ping volvió a la normalidad", "Ping back to normal"),
                new Cat("red_datos", "Límite de datos del mes (al 80 % y al 100 %)", "Monthly data limit (at 80 % and 100 %)")),
            new Grupo("USB", "USB",
                new Cat("usb_conecta", "Aparato conectado (informativo)", "Device connected (info)"),
                new Cat("usb_desconecta", "Aparato desconectado", "Device disconnected"),
                new Cat("usb_rebote", "Se desconectó y volvió solo", "Disconnected and came back by itself")),
            new Grupo("Rendimiento", "Performance",
                new Cat("rend_foco", "El juego perdió el foco", "The game lost focus"),
                new Cat("rend_bajon", "Bajones de FPS", "FPS drops")),
            new Grupo("Errores de Windows", "Windows errors",
                new Cat("err_pantallazo", "Pantallazo azul", "Blue screen"),
                new Cat("err_apagon", "Apagado o reinicio inesperado", "Unexpected shutdown or restart"),
                new Cat("err_video", "Driver de video", "Video driver"),
                new Cat("err_red", "Driver del adaptador de red (Wi-Fi o cable)", "Network adapter driver (Wi-Fi or cable)"),
                new Cat("err_disco", "Errores de disco o de archivos", "Drive or file system errors"),
                new Cat("err_hardware", "Errores de hardware (WHEA)", "Hardware errors (WHEA)"),
                new Cat("err_memoria", "Sin memoria", "Out of memory"),
                new Cat("err_cpu", "Procesador limitado por el firmware", "CPU limited by firmware"),
                new Cat("err_app", "Programas que se cierran o se cuelgan", "Programs that crash or hang")),
            new Grupo("Hardware (CPU, GPU, Memoria, Discos)", "Hardware (CPU, GPU, Memory, Drives)",
                new Cat("hw_temp", "Temperaturas altas (CPU, GPU, RAM, discos)", "High temperatures (CPU, GPU, RAM, drives)"),
                new Cat("hw_throttle", "Indicio de que el procesador se frena", "Hint that the CPU is throttling"),
                new Cat("hw_ventilador", "Ventiladores parados", "Stopped fans"),
                new Cat("hw_conector", "Conector de energía de la GPU sobrecargado", "GPU power connector overloaded"),
                new Cat("hw_memoria", "VRAM o RAM llena", "VRAM or RAM full"),
                new Cat("hw_ram_config", "RAM sin XMP/EXPO o en single channel", "RAM without XMP/EXPO or in single channel"),
                new Cat("hw_discos", "Salud SMART y vida útil de los discos", "Drive SMART health and remaining life"),
                new Cat("hw_energia", "Plan de energía, batería y cambios de energía", "Power plan, battery and power changes"),
                new Cat("hw_bios", "Intel 13.ª/14.ª gen con BIOS vieja", "13th/14th gen Intel with an old BIOS"))
        };

        // Lo que se lee desde cualquier hilo: se reemplaza entero (nunca se modifica), asi no hace falta cerrojo
        class Estado { public HashSet<string> Apagadas = new HashSet<string>(); public Nivel Minimo = Nivel.Gris; }
        static volatile Estado estado = new Estado();

        static readonly string[] NivelClaves = { "todo", "avisos", "fallas" };
        static readonly Nivel[] NivelValores = { Nivel.Gris, Nivel.Amarillo, Nivel.Rojo };

        // ¿Se avisa esto? clave = una de Grupos; nivel = el del aviso (con "Solo fallas" pasan solo los rojos)
        public static bool Activo(string clave, Nivel nivel)
        {
            Estado e = estado;
            return (int)nivel >= (int)e.Minimo && !e.Apagadas.Contains(clave);
        }

        public static void Cargar(Dictionary<string, string> aj)
        {
            Estado e = new Estado();
            string v;
            foreach (Grupo g in Grupos) foreach (Cat c in g.Cats) if (aj.TryGetValue("aviso_" + c.Clave, out v) && v == "0") e.Apagadas.Add(c.Clave);
            int i = aj.TryGetValue("aviso_nivel", out v) ? Array.IndexOf(NivelClaves, v) : -1;
            e.Minimo = i >= 0 ? NivelValores[i] : Nivel.Gris;
            estado = e;
        }

        static Dictionary<string, string> AAjustes(Estado e)
        {
            Dictionary<string, string> d = new Dictionary<string, string>();
            foreach (Grupo g in Grupos) foreach (Cat c in g.Cats) d["aviso_" + c.Clave] = e.Apagadas.Contains(c.Clave) ? "0" : "1";
            d["aviso_nivel"] = NivelClaves[Math.Max(0, Array.IndexOf(NivelValores, e.Minimo))];
            return d;
        }

        static string T(string es, string en) { return Modulo.T(es, en); }
        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int v, int size);

        // Dialogo modal: casillas por pestaña, el nivel minimo y Aceptar / Cancelar / Restablecer
        public static void Mostrar(Pulso app, IWin32Window duenio, bool oscuro, Icon icono)
        {
            Color fondo = oscuro ? Color.FromArgb(28, 32, 39) : Color.White;
            Color ventanaC = oscuro ? Color.FromArgb(20, 22, 27) : Color.FromArgb(243, 244, 246);
            Color texto = oscuro ? Color.White : Color.FromArgb(17, 24, 39);
            Color gris = Semaforo.Color(Nivel.Gris, oscuro);
            Color acento = oscuro ? Color.FromArgb(74, 222, 128) : Color.FromArgb(21, 128, 61);
            Color linea = oscuro ? Color.FromArgb(46, 52, 64) : Color.FromArgb(209, 213, 219);

            // Las letras se liberan al cerrar (un Form no libera las Font que se le asignan)
            Font fuente = new Font("Segoe UI", 9.5f), negrita = new Font("Segoe UI Semibold", 9.5f);
            try
            {
                using (Form f = new Form())
                {
                    f.Text = T("Avisos: qué te avisa Pulso", "Alerts: what Pulso tells you about");
                    f.StartPosition = FormStartPosition.CenterParent;
                    f.Font = fuente;
                    f.MinimizeBox = false; f.MaximizeBox = false; f.ShowInTaskbar = false;
                    f.BackColor = ventanaC; f.ForeColor = texto;
                    if (icono != null) f.Icon = icono;
                    // Mismo criterio que el resto de la app: medidas pensadas para 100 % y multiplicadas por la escala de Windows
                    float k = f.DeviceDpi / 96f;
                    Rectangle wa = Screen.FromPoint(Cursor.Position).WorkingArea;
                    f.ClientSize = new Size(Math.Min((int)(480 * k), wa.Width - 40), Math.Min((int)(640 * k), wa.Height - 60));
                    f.MinimumSize = new Size(Math.Min((int)(340 * k), wa.Width), Math.Min((int)(300 * k), wa.Height));

                    // Casillas (con scroll si no entran)
                    FlowLayoutPanel lista = new FlowLayoutPanel();
                    lista.Dock = DockStyle.Fill; lista.FlowDirection = FlowDirection.TopDown; lista.WrapContents = false; lista.AutoScroll = true;
                    lista.BackColor = fondo; lista.Padding = new Padding((int)(14 * k), (int)(10 * k), (int)(14 * k), (int)(10 * k));
                    Label intro = new Label(); intro.AutoSize = true; intro.ForeColor = gris;
                    intro.MaximumSize = new Size((int)(400 * k), 0);
                    intro.Text = T("Lo que destildes no se muestra, no se anota en el registro y no suma al contador de la pestaña.", "What you untick is not shown, not written to the log and does not add to the tab counter.");
                    lista.Controls.Add(intro);

                    Label lNivel = new Label(); lNivel.AutoSize = true; lNivel.Margin = new Padding(0, (int)(10 * k), 0, (int)(2 * k));
                    lNivel.Font = negrita; lNivel.Text = T("Avisar desde:", "Alert from:");
                    lista.Controls.Add(lNivel);
                    ComboBox nivel = new ComboBox(); nivel.DropDownStyle = ComboBoxStyle.DropDownList; nivel.FlatStyle = FlatStyle.Flat;
                    nivel.BackColor = fondo; nivel.ForeColor = texto; nivel.Width = (int)(320 * k);
                    nivel.Items.Add(T("Todo (también lo informativo)", "Everything (info too)"));
                    nivel.Items.Add(Semaforo.Marca(Nivel.Amarillo) + T("Solo avisos y fallas", "Only warnings and failures"));
                    nivel.Items.Add(Semaforo.Marca(Nivel.Rojo) + T("Solo fallas", "Only failures"));
                    lista.Controls.Add(nivel);

                    Dictionary<string, CheckBox> casillas = new Dictionary<string, CheckBox>();
                    foreach (Grupo g in Grupos)
                    {
                        Label t = new Label(); t.AutoSize = true; t.Font = lNivel.Font; t.Text = T(g.Es, g.En);
                        t.Margin = new Padding(0, (int)(12 * k), 0, (int)(2 * k));
                        lista.Controls.Add(t);
                        foreach (Cat c in g.Cats)
                        {
                            CheckBox cb = new CheckBox(); cb.AutoSize = true; cb.Text = T(c.Es, c.En); cb.ForeColor = texto;
                            cb.Margin = new Padding((int)(8 * k), (int)(1 * k), 0, (int)(1 * k));
                            lista.Controls.Add(cb); casillas[c.Clave] = cb;
                        }
                    }
                    Estado actualE = estado;
                    MethodInvoker poner = delegate
                    {
                        foreach (KeyValuePair<string, CheckBox> p in casillas) p.Value.Checked = !actualE.Apagadas.Contains(p.Key);
                        nivel.SelectedIndex = Math.Max(0, Array.IndexOf(NivelValores, actualE.Minimo));
                    };
                    poner();

                    // Botones: Restablecer a la izquierda; Aceptar y Cancelar a la derecha
                    Panel pie = new Panel(); pie.Dock = DockStyle.Bottom; pie.Height = (int)(52 * k); pie.BackColor = ventanaC;
                    FlowLayoutPanel der = new FlowLayoutPanel(); der.Dock = DockStyle.Right; der.AutoSize = true; der.FlowDirection = FlowDirection.RightToLeft; der.WrapContents = false;
                    der.Padding = new Padding(0, (int)(10 * k), (int)(10 * k), 0); der.BackColor = ventanaC;
                    Button ok = new Button(), cancelar = new Button(), reset = new Button();
                    foreach (Button b in new Button[] { ok, cancelar, reset })
                    {
                        b.FlatStyle = FlatStyle.Flat; b.AutoSize = true; b.MinimumSize = new Size(0, (int)(30 * k)); b.Cursor = Cursors.Hand;
                        b.BackColor = fondo; b.ForeColor = texto; b.UseVisualStyleBackColor = false; b.FlatAppearance.BorderColor = linea;
                        b.Padding = new Padding((int)(8 * k), 0, (int)(8 * k), 0); b.Margin = new Padding((int)(6 * k), 0, 0, 0);
                    }
                    ok.Text = T("Aceptar", "OK"); ok.FlatAppearance.BorderColor = acento; ok.DialogResult = DialogResult.OK;
                    cancelar.Text = T("Cancelar", "Cancel"); cancelar.DialogResult = DialogResult.Cancel;
                    reset.Text = T("Restablecer (avisar todo)", "Reset (alert everything)");
                    reset.Location = new Point((int)(12 * k), (int)(10 * k));
                    reset.Click += delegate { actualE = new Estado(); poner(); };   // solo marca todo: se guarda con Aceptar
                    der.Controls.Add(ok); der.Controls.Add(cancelar);
                    pie.Controls.Add(der); pie.Controls.Add(reset);
                    f.AcceptButton = ok; f.CancelButton = cancelar;

                    f.Controls.Add(lista); f.Controls.Add(pie);
                    f.HandleCreated += delegate { try { int v = oscuro ? 1 : 0; DwmSetWindowAttribute(f.Handle, 20, ref v, 4); DwmSetWindowAttribute(f.Handle, 19, ref v, 4); } catch { } };

                    if (f.ShowDialog(duenio) != DialogResult.OK) return;
                    Estado e = new Estado();
                    foreach (KeyValuePair<string, CheckBox> p in casillas) if (!p.Value.Checked) e.Apagadas.Add(p.Key);
                    e.Minimo = NivelValores[Math.Max(0, nivel.SelectedIndex)];
                    estado = e;
                    app.GuardarAjustes(AAjustes(e));
                }
            }
            finally { fuente.Dispose(); negrita.Dispose(); }
        }
    }
}
