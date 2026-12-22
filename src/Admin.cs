using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Threading;
using System.Windows.Forms;

namespace Xuca
{
    // Pulso abre SIN administrador (asInvoker) y lo pide solo cuando hace falta: las pestañas que no pueden leer sus datos
    // sin permisos lo dicen arriba, con un boton "Reiniciar como administrador" (cartel normal de Windows, UAC).
    // Lo que necesita administrador: sensores de hardware (CPU, placa, RAM, SMART), los FPS (sesion ETW: overlay,
    // Rendimiento y Sesion) y cambiar el DNS. Red, USB, Errores y el panel de la bandeja andan igual sin el.
    // "Abrir siempre como administrador" (Ajustes) lo pide solo al abrir; viene prendido fuera de la Store (asi andaba hasta la 1.0.6).
    // La version de la Microsoft Store NUNCA se eleva (Microsoft nego la capacidad allowElevation): no ofrece reiniciar como
    // administrador, dice que funciones no trae y enlaza a la pagina de Pulso (ver SinElevar).
    public partial class Pulso
    {
        internal static readonly bool Admin = LeerAdmin();
        static bool LeerAdmin() { try { using (WindowsIdentity id = WindowsIdentity.GetCurrent()) return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator); } catch { return true; } }

        // Version de la Store sin permisos: no se puede elevar, asi que no hay FPS, temperatura real del procesador ni cambio de DNS
        internal static bool SinElevar { get { return Empaquetada && !Admin; } }
        internal const string WebInfo = "https://xuca.app/pulso";

        // La copia nueva (reiniciada como administrador) espera a que esta suelte el mutex
        internal static bool EsperarMutex;

        // El mutex y el evento con permiso para el usuario, sea cual sea la copia que los cree: si los crea la copia con
        // administrador, la copia sin administrador igual los puede abrir (con los permisos por defecto no podria y se caia).
        static Mutex CrearMutex(string nombre, out bool creado)
        {
            try
            {
                MutexSecurity s = new MutexSecurity();
                s.AddAccessRule(new MutexAccessRule(WindowsIdentity.GetCurrent().User, MutexRights.FullControl, AccessControlType.Allow));
                return new Mutex(true, nombre, out creado, s);
            }
            catch (UnauthorizedAccessException) { creado = false; return null; }   // la abrio una version vieja con administrador
        }

        static EventWaitHandle CrearEvento(string nombre)
        {
            try
            {
                EventWaitHandleSecurity s = new EventWaitHandleSecurity();
                s.AddAccessRule(new EventWaitHandleAccessRule(WindowsIdentity.GetCurrent().User, EventWaitHandleRights.FullControl, AccessControlType.Allow));
                bool c;
                return new EventWaitHandle(false, EventResetMode.AutoReset, nombre, out c, s);
            }
            catch (UnauthorizedAccessException) { return null; }
        }

        // Abre otra copia con administrador. true si arranco (esta se tiene que cerrar); false si el usuario dijo que no.
        bool LanzarComoAdmin(bool oculta)
        {
            if (Empaquetada) return false;
            try
            {
                ProcessStartInfo i = new ProcessStartInfo(Exe, "/admin" + (oculta ? " /inicio" : ""));
                i.UseShellExecute = true;
                i.Verb = "runas";
                Process.Start(i);
                return true;
            }
            catch (Win32Exception ex)
            {
                if (ex.NativeErrorCode != 1223) GuardarCrash(ex);   // 1223 = el usuario toco "No" en el cartel de Windows
                return false;
            }
            catch (Exception ex) { GuardarCrash(ex); return false; }
        }

        internal void ReiniciarComoAdmin()
        {
            if (Admin || Empaquetada || salir) return;
            GuardarAjuste("pagina", actual.Clave);   // vuelve a la misma pestaña
            if (LanzarComoAdmin(fv == null)) Salir();
        }

        // Para acciones sueltas (cambiar el DNS): explica y ofrece reiniciar. true = ya hay administrador, seguir.
        internal bool PedirAdmin(IWin32Window w, string para)
        {
            if (Admin) return true;
            if (Empaquetada) return false;   // en la Store quien llama ya ofrece otra cosa
            if (MessageBox.Show(w, para + "\r\n\r\n" + T("¿Reiniciar Pulso como administrador? Windows te va a pedir permiso. Después volvé a tocar el botón.",
                                                       "Restart Pulso as administrator? Windows will ask for permission. Then click the button again."),
                    Nombre, MessageBoxButtons.YesNo, MessageBoxIcon.Information) == DialogResult.Yes)
                ReiniciarComoAdmin();
            return false;
        }

        // Si no hay ajuste viene prendido (como hasta la 1.0.6). En la Store no existe: nunca se eleva
        bool AdminSiempre(System.Collections.Generic.Dictionary<string, string> aj)
        {
            string v;
            if (Empaquetada) return false;
            return aj.TryGetValue("admin_siempre", out v) ? v == "1" : true;
        }

        // ---------- Cartel arriba de la pestaña ----------
        Panel cartelAdmin;
        Label cartelAdminTxt;
        Button cartelAdminBtn;

        void CrearCartelAdmin(float k)
        {
            cartelAdmin = new Panel();
            cartelAdmin.Dock = DockStyle.Top;
            cartelAdmin.Visible = false;
            cartelAdmin.Padding = new Padding((int)(12 * k), (int)(6 * k), (int)(12 * k), (int)(6 * k));
            cartelAdminBtn = new Button();
            cartelAdminBtn.FlatStyle = FlatStyle.Flat;
            cartelAdminBtn.UseVisualStyleBackColor = false;
            cartelAdminBtn.Font = new Font("Segoe UI Semibold", 9.5f);
            cartelAdminBtn.Cursor = Cursors.Hand;
            cartelAdminBtn.Click += delegate
            {
                if (SinElevar) { try { Process.Start(WebInfo); } catch { } }
                else ReiniciarComoAdmin();
            };
            cartelAdminTxt = new Label();
            cartelAdminTxt.Dock = DockStyle.Fill;
            cartelAdminTxt.TextAlign = ContentAlignment.MiddleLeft;
            cartelAdmin.Controls.Add(cartelAdminBtn);
            cartelAdmin.Controls.Add(cartelAdminTxt);
            // El boton va a la derecha y centrado en alto (con Dock ocuparia todo el alto del cartel)
            cartelAdmin.Layout += delegate
            {
                Rectangle r = cartelAdmin.DisplayRectangle;
                cartelAdminBtn.Location = new Point(r.Right - cartelAdminBtn.Width, r.Top + (r.Height - cartelAdminBtn.Height) / 2);
            };
        }

        void ActualizarCartelAdmin()
        {
            if (cartelAdmin == null) return;
            string s = Admin || actual == null || !actual.Activo ? null : actual.SinAdmin();
            if (s == null) { cartelAdmin.Visible = false; return; }
            cartelAdminTxt.Text = Semaforo.Marca(Nivel.Amarillo) + s;
            cartelAdminBtn.Text = SinElevar ? T("Más información", "Learn more") : T("Reiniciar como administrador", "Restart as administrator");
            using (Graphics g = cartelAdmin.CreateGraphics())
            {
                float k = g.DpiX / 96f;
                Size bt = TextRenderer.MeasureText(cartelAdminBtn.Text, cartelAdminBtn.Font);
                cartelAdminBtn.Size = new Size(bt.Width + (int)(28 * k), bt.Height + (int)(14 * k));
                int hueco = cartelAdminBtn.Width + (int)(14 * k);
                cartelAdminTxt.Padding = new Padding(0, 0, hueco, 0);
                // Ancho real de la ventana (el cartel todavia puede no tener el suyo si recien se crea)
                int total = fv != null ? fv.ClientSize.Width : cartelAdmin.ClientSize.Width;
                int ancho = Math.Max(150, total - cartelAdmin.Padding.Horizontal - hueco);
                Size t = TextRenderer.MeasureText(cartelAdminTxt.Text, cartelAdminTxt.Font, new Size(ancho, 1000), TextFormatFlags.WordBreak);
                cartelAdmin.Height = Math.Max(t.Height, cartelAdminBtn.Height) + cartelAdmin.Padding.Vertical;
            }
            cartelAdmin.PerformLayout();
            cartelAdmin.Visible = true;
        }

        void TemaCartelAdmin(bool osc, Color fondo, Color tarj, Color linea, Color texto, Color acento, Color encima)
        {
            if (cartelAdmin == null) return;
            cartelAdmin.BackColor = fondo;
            cartelAdminTxt.ForeColor = Semaforo.Color(Nivel.Amarillo, osc);
            cartelAdminBtn.BackColor = tarj;
            cartelAdminBtn.ForeColor = texto;
            cartelAdminBtn.FlatAppearance.BorderColor = acento;
            cartelAdminBtn.FlatAppearance.MouseOverBackColor = encima;
        }
    }
}
