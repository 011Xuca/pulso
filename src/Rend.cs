// Monitor de rendimiento: mientras jugas (juego en pantalla completa adelante), vigila procesador, RAM, disco y
// placa de video, y cuando algo se dispara te dice el culpable (programa de fondo, temperatura, RAM llena, disco al 100 %).
// No mide FPS (eso pide permisos de administrador): detecta lo que suele causar los bajones.
// Fuera de los juegos solo mira cada 2 s que ventana esta adelante, y no gasta casi nada.
// Tambien avisa cuando otro programa le saca el foco al juego sin que toques nada (Discord, Steam, un aviso de Windows...):
// Windows le avisa a la app cada vez que cambia la ventana de adelante (SetWinEventHook), asi que no hay que estar mirando.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace Xuca
{
    public class MonitorRend : Modulo
    {
        internal override string SinAdmin() { if (Pulso.SinElevar) return T("La versión de la Microsoft Store no mide los FPS. Igual te avisa qué programa o recurso frena la PC mientras jugás.", "The Microsoft Store version doesn't measure FPS. It still tells you which program or resource slows the PC down while you play."); return Pulso.Win10 ? T("Pulso está abierto sin permisos de administrador: Windows no le deja medir los FPS, así que el overlay de rendimiento, los bajones y las grabaciones de sesión no andan.", "Pulso is open without administrator rights: Windows doesn't let it measure FPS, so the performance overlay, drops and session recordings don't work.") : null; }

        public MonitorRend()
        {
            Clave = "rend"; PestEs = "Rendimiento"; PestEn = "Performance"; TipEs = "Rend"; TipEn = "Perf";
            NombreEs = "Monitor de rendimiento"; NombreEn = "Performance Monitor";
            RegistroArch = "registro_rendimiento.txt"; HistArch = "historial_rendimiento.txt";
            ContEs = "Bajones"; ContEn = "Drops";
            VacioEs = "Todavía no hubo bajones. Mientras jugás (en pantalla completa), si algo hace bajar los FPS, acá vas a ver el culpable.";
            VacioEn = "No drops yet. While you play (fullscreen), if something makes your FPS drop, you will see the culprit here.";
            ApagadoEs = "El monitor de rendimiento está apagado. Prendelo con la casilla \"Activado\" para saber qué hace bajar los FPS mientras jugás.";
            ApagadoEn = "The performance monitor is off. Turn it on with the \"Enabled\" box to find out what makes your FPS drop while you play.";
        }

        Thread hilo;
        volatile bool parar;
        readonly ManualResetEvent despertar = new ManualResetEvent(false);

        protected override void Empezar()
        {
            parar = false; despertar.Reset();
            hilo = new Thread(Vuelta);
            hilo.IsBackground = true;
            hilo.Priority = ThreadPriority.BelowNormal;
            hilo.Start();
            hiloFoco = new Thread(VueltaFoco);
            hiloFoco.IsBackground = true;
            hiloFoco.Start();
        }

        protected override void Terminar()
        {
            parar = true;
            despertar.Set();
            if (tidFoco != 0) PostThreadMessage(tidFoco, 0x12, IntPtr.Zero, IntPtr.Zero); // WM_QUIT
            if (hiloFoco != null) hiloFoco.Join(2000);
            if (hilo != null) hilo.Join(3000);
            JuegoAhora = "";
        }

        bool Dormir(int ms) { return despertar.WaitOne(ms) || parar; }

        // ---------- Que juego esta adelante ----------
        [StructLayout(LayoutKind.Sequential)] struct RECT { public int L, T, R, B; }
        [StructLayout(LayoutKind.Sequential)] struct MONITORINFO { public int cbSize; public RECT rcMonitor, rcWork; public int dwFlags; }
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RECT r);
        [DllImport("user32.dll")] static extern IntPtr MonitorFromWindow(IntPtr h, int f);
        [DllImport("user32.dll")] static extern bool GetMonitorInfo(IntPtr m, ref MONITORINFO i);
        [DllImport("user32.dll")] static extern int GetWindowThreadProcessId(IntPtr h, out int pid);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder s, int n);

        // Recortes de pantalla: tapan todo el monitor, pero los abris vos con un atajo (ni son juegos ni le roban el foco)
        const string Capturas = "snippingtool|screenclippinghost|screensketch|snagit32|snagiteditor|sharex|flameshot|lightshot|greenshot|picpick|gyazowin|snipaste";
        const string Navegadores = "^(chrome|msedge|firefox|opera|opera_gx|brave|vivaldi|thorium|librewolf|waterfox|zen)$";
        // Navegadores (con sus variantes) y programas hechos con Chromium o Firefox: se reconocen por la ventana, sin depender del nombre
        static readonly Regex ClaseNoJuego = new Regex("^(Progman|WorkerW|Shell_TrayWnd|Chrome_WidgetWin_\\d+|MozillaWindowClass)$");
        // Programas en pantalla completa que no son juegos
        static readonly Regex NoJuego = new Regex("^(explorer|chrome|msedge|firefox|opera|opera_gx|brave|vivaldi|vlc|mpc-hc64|mpc-hc|mpc-be64|potplayer|potplayermini64|wmplayer|applicationframehost|lockapp|searchhost|startmenuexperiencehost|shellexperiencehost|textinputhost|powerpnt|pulso|obs64|discord|spotify|steamwebhelper|dwm|csrss|logonui|consent|werfault|rustdesk|anydesk|teamviewer|mstsc|msrdc|vmware|virtualboxvm|" + Capturas + ")$", RegexOptions.IgnoreCase);

        static readonly int miPid = Process.GetCurrentProcess().Id;
        volatile int pidJuego;
        string nomJuego = "";
        IntPtr ventanaJuego;   // solo la toca la vuelta principal
        // El juego que se esta jugando ahora (lo usa el monitor de hardware para los maximos "jugando" y el contexto de los avisos)
        public static volatile string JuegoAhora = "";

        // Devuelve el pid del juego en pantalla completa que esta adelante (0 si no hay)
        int JuegoAdelante(out string nombre)
        {
            nombre = "";
            IntPtr h = GetForegroundWindow();
            if (h == IntPtr.Zero) return 0;
            StringBuilder cls = new StringBuilder(64);
            GetClassName(h, cls, 64);
            if (ClaseNoJuego.IsMatch(cls.ToString())) return 0;
            RECT r;
            if (!GetWindowRect(h, out r)) return 0;
            MONITORINFO mi = new MONITORINFO(); mi.cbSize = Marshal.SizeOf(typeof(MONITORINFO));
            if (!GetMonitorInfo(MonitorFromWindow(h, 2), ref mi)) return 0;
            if (r.L > mi.rcMonitor.L || r.T > mi.rcMonitor.T || r.R < mi.rcMonitor.R || r.B < mi.rcMonitor.B) return 0;
            int pid;
            GetWindowThreadProcessId(h, out pid);
            if (pid == 0 || pid == miPid) return 0;
            if (pid == pidJuego) { nombre = nomJuego; ventanaJuego = h; return pid; }
            try { using (Process p = Process.GetProcessById(pid)) nombre = p.ProcessName; } catch { return 0; }
            if (NoJuego.IsMatch(nombre)) return 0;
            ventanaJuego = h;
            return pid;
        }

        // ---------- Otro programa le saca el foco al juego ----------
        delegate void WinEventProc(IntPtr hook, uint ev, IntPtr hwnd, int obj, int child, uint hilo, uint ms);
        [DllImport("user32.dll")] static extern IntPtr SetWinEventHook(uint min, uint max, IntPtr mod, WinEventProc cb, uint pid, uint tid, uint flags);
        [DllImport("user32.dll")] static extern bool UnhookWinEvent(IntPtr h);
        [StructLayout(LayoutKind.Sequential)] struct MSG { public IntPtr h; public uint msg; public IntPtr w, l; public uint time; public int x, y; }
        [DllImport("user32.dll")] static extern int GetMessage(out MSG m, IntPtr h, uint min, uint max);
        [DllImport("user32.dll")] static extern bool PostThreadMessage(uint tid, uint msg, IntPtr w, IntPtr l);
        [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
        [DllImport("user32.dll")] static extern short GetAsyncKeyState(int vk);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr h, StringBuilder s, int n);

        Thread hiloFoco;
        volatile uint tidFoco;
        WinEventProc alCambiar; // guardado para que no lo borre el recolector
        readonly object cerrojoFoco = new object();
        int ultimoAdelante;
        class Robo
        {
            public DateTime Desde; public string Proc = "", Titulo = "";
            public IntPtr Ventana;
            public int AbiertoHace = -1;                                       // segundos desde que arranco ese programa (-1 = no se sabe)
            public double SinTocar;                                            // segundos sin teclado ni mouse justo antes del cambio
            public DateTime PrimerUso = DateTime.MinValue, UltimoUso;          // tu entrada (teclado o mouse) con esa ventana adelante
            public double UsoSeg { get { return PrimerUso == DateTime.MinValue ? 0 : (UltimoUso - PrimerUso).TotalSeconds; } }
        }

        // Robo de foco = otra ventana se pone adelante MIENTRAS JUGABAS y sin un gesto tuyo. En AlCambiar ni se anota si: el juego
        // no era la ventana de adelante; habia Alt, Windows o Ctrl apretadas o un boton del mouse (Alt+Tab, Win+D, Win+flechas, clic
        // en la barra o en otra ventana); en los ultimos GestoMs usaste la tecla Windows, Alt+Tab, Inicio, la busqueda o la barra
        // (el programa que abris asi tarda en aparecer, cuando ya soltaste la tecla); el juego se minimizo justo antes (boton
        // minimizar); o lo nuevo es del sistema que abris vos (Inicio, busqueda, escritorio, Alt+Tab). Despues, en NivelFoco: si usaste la ventana nueva (entrada repartida en
        // UsoMinSeg o mas con el juego atras) no se avisa; si no estabas tocando nada hacia JugandoSeg (o es joystick, que Windows
        // no cuenta) o el programa arranco hace RecienAbiertoSeg o menos, hay duda: informativo ○, sin contar. Si no: ▲.
        // shortcut: mover el mouse sin parar frente a un cartel que aparecio solo cuenta como "usarlo"; si hace falta, contar solo clics y teclas.
        const double UsoMinSeg = 3, JugandoSeg = 10;
        const int RecienAbiertoSeg = 30, GraciaMs = 500, MinimizoMs = 1000, GestoMs = 8000;
        DateTime gestoTuyo = DateTime.MinValue;   // la ultima vez que fuiste vos a Windows (solo lo toca el hilo del foco)
        readonly List<DateTime> gestos = new List<DateTime>();   // los de los ultimos GestosMin (para lo que abriste y tarda en aparecer)
        const int GestosMin = 3;
        void Gesto()
        {
            DateTime a = DateTime.Now;
            if (gestos.Count == 0 || (a - gestos[gestos.Count - 1]).TotalMilliseconds > 500) gestos.Add(a);
            gestos.RemoveAll(delegate (DateTime g) { return (a - g).TotalMinutes > GestosMin; });
            gestoTuyo = a;
        }
        // El programa arranco enseguida de un gesto tuyo (Inicio, un acceso directo...): lo abriste vos, por mas que tarde en mostrar la ventana
        internal static bool LoAbristeVos(List<DateTime> gestos, DateTime arranco)
        {
            foreach (DateTime g in gestos) { double d = (arranco - g).TotalMilliseconds; if (d > -1000 && d < GestoMs) return true; }
            return false;
        }
        [DllImport("user32.dll")] static extern IntPtr SetTimer(IntPtr h, IntPtr id, uint ms, IntPtr proc);
        [DllImport("user32.dll")] static extern bool KillTimer(IntPtr h, IntPtr id);
        static readonly Regex MenuDeVos = new Regex("^(startmenuexperiencehost|searchhost|searchapp|searchui)$", RegexOptions.IgnoreCase);
        // Un parpadeo: el juego volvio enseguida y la otra ventana sigue abierta (pasaste de una a otra, o se asomo y nada mas).
        // Si la ventana se cerro sola (la consola de una tarea programada) o el mismo programa insiste, si se avisa.
        const double BreveSeg = 1.5;
        const int BreveVeces = 3, BreveMin = 10;
        internal static bool Parpadeo(double atrasSeg, bool sigueAbierta, int veces) { return atrasSeg < BreveSeg && sigueAbierta && veces < BreveVeces; }
        readonly Dictionary<string, List<DateTime>> breves = new Dictionary<string, List<DateTime>>();
        [DllImport("user32.dll")] static extern bool IsWindow(IntPtr h);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
        internal static Nivel? NivelFoco(double usoSeg, int abiertoHaceSeg, double sinTocarSeg)
        {
            if (usoSeg >= UsoMinSeg) return null;
            if (sinTocarSeg > JugandoSeg) return Nivel.Gris;
            if (abiertoHaceSeg >= 0 && abiertoHaceSeg <= RecienAbiertoSeg) return Nivel.Gris;
            return Nivel.Amarillo;
        }
        DateTime juegoMinimizado = DateTime.MinValue;

        [StructLayout(LayoutKind.Sequential)] struct LASTINPUTINFO { public uint cbSize; public uint dwTime; }
        [DllImport("user32.dll")] static extern bool GetLastInputInfo(ref LASTINPUTINFO i);
        // Cuando fue la ultima vez que tocaste teclado o mouse (en cualquier ventana)
        static DateTime UltimaEntrada()
        {
            LASTINPUTINFO li = new LASTINPUTINFO(); li.cbSize = (uint)Marshal.SizeOf(typeof(LASTINPUTINFO));
            if (!GetLastInputInfo(ref li)) return DateTime.MinValue;
            return DateTime.Now.AddMilliseconds(-(double)unchecked((uint)Environment.TickCount - li.dwTime));
        }
        Robo robo;
        DateTime roboFin; string roboQuien = "";
        readonly Dictionary<string, DateTime> roboAvisado = new Dictionary<string, DateTime>();

        // Ventanas que abris vos: el Alt+Tab, el menu inicio, la busqueda, el administrador de tareas
        static readonly Regex DeVos = new Regex("^(startmenuexperiencehost|searchhost|searchapp|searchui|shellexperiencehost|taskmgr|pulso|" + Capturas + ")$", RegexOptions.IgnoreCase);
        static readonly Regex ClaseSwitch = new Regex("^(MultitaskingViewFrame|XamlExplorerHostIslandWindow|ForegroundStaging|TaskSwitcherWnd|Shell_TrayWnd|Shell_SecondaryTrayWnd|Progman|WorkerW|NotifyIconOverflowWindow|TopLevelWindowForOverflowXamlIsland)$");

        void VueltaFoco()
        {
            tidFoco = GetCurrentThreadId();
            alCambiar = AlCambiar;
            IntPtr hook = SetWinEventHook(3, 3, IntPtr.Zero, alCambiar, 0, 0, 0); // EVENT_SYSTEM_FOREGROUND, fuera de proceso
            if (hook == IntPtr.Zero) return;
            // EVENT_SYSTEM_MINIMIZESTART: minimizar el juego a mano llega ANTES del cambio de foco (un robo lo minimiza despues)
            IntPtr hookMin = SetWinEventHook(0x16, 0x16, IntPtr.Zero, alCambiar, 0, 0, 0);
            // Cada 50 ms (WM_TIMER en este mismo hilo) se mira la tecla Windows y el Alt+Tab: al cambiar la ventana ya pueden estar sueltas
            IntPtr reloj = SetTimer(IntPtr.Zero, IntPtr.Zero, 50, IntPtr.Zero);
            try { MSG m; while (!parar && GetMessage(out m, IntPtr.Zero, 0, 0) > 0) { if (m.msg == 0x113) MirarReloj(); } }
            finally { if (reloj != IntPtr.Zero) KillTimer(IntPtr.Zero, reloj); UnhookWinEvent(hook); if (hookMin != IntPtr.Zero) UnhookWinEvent(hookMin); tidFoco = 0; }
        }

        // Con un juego abierto, lo que cambie enseguida lo hiciste vos si apretaste la tecla Windows (0x5B / 0x5C), Alt+Tab o
        // Impr Pant (0x2C), o si hiciste clic afuera del juego (en el otro monitor)
        void MirarTeclas()
        {
            // Sin cortar antes: cada consulta borra el "se apreto" de esa tecla, y uno viejo no tiene que contar despues
            bool win = Apreto(0x5B) | Apreto(0x5C), impr = Apreto(0x2C), alt = Apreto(0x12), tab = Apreto(0x09), esc = Apreto(0x1B), ctrl = Apretada(0x11);
            int juego = pidJuego;
            bool clic = ClicAfuera(juego);
            if (juego != 0 && (win || impr || (alt && (tab || esc)) || (ctrl && esc) || clic)) Gesto();
        }

        void MirarReloj()
        {
            MirarTeclas();
            // Saliste del juego por tu cuenta y seguis afuera: lo que se abra mientras tanto (o apenas volves) tambien es tuyo
            int juego = pidJuego;
            if (juego == 0 || ultimoAdelante == 0 || ultimoAdelante == juego) return;
            lock (cerrojoFoco) { if (robo != null) return; }
            Gesto();
        }

        [StructLayout(LayoutKind.Sequential)] struct PUNTO { public int X, Y; }
        [DllImport("user32.dll")] static extern bool GetCursorPos(out PUNTO p);
        [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(PUNTO p);
        static bool ClicAfuera(int juego)
        {
            bool izq = Apreto(0x01), der = Apreto(0x02);
            PUNTO p; int pid;
            if (!(izq || der) || !GetCursorPos(out p)) return false;
            GetWindowThreadProcessId(WindowFromPoint(p), out pid);
            return pid != 0 && pid != juego;
        }

        // Apretada ahora o desde la ultima consulta (bit bajo): un toque corto puede empezar y terminar entre dos vueltas del reloj
        static bool Apreto(int vk) { return (GetAsyncKeyState(vk) & 0x8001) != 0; }
        static bool Apretada(int vk) { return (GetAsyncKeyState(vk) & 0x8000) != 0; }

        void AlCambiar(IntPtr hook, uint ev, IntPtr hwnd, int obj, int child, uint hiloV, uint ms)
        {
            try
            {
                int juego = pidJuego;
                int pid = 0;
                if (hwnd != IntPtr.Zero) GetWindowThreadProcessId(hwnd, out pid);
                if (ev == 0x16) { if (pid != 0 && pid == juego) juegoMinimizado = DateTime.Now; return; }
                int antes = ultimoAdelante;
                ultimoAdelante = pid;
                if (juego == 0 || pid == 0) return;
                // Inicio, busqueda, barra de tareas o Alt+Tab adelante: lo que se abra enseguida lo abriste vos, aunque en el medio vuelva el juego
                StringBuilder cls = new StringBuilder(64);
                GetClassName(hwnd, cls, 64);
                bool deWindows = ClaseSwitch.IsMatch(cls.ToString());
                if (!deWindows && pid != juego) { try { using (Process p = Process.GetProcessById(pid)) deWindows = MenuDeVos.IsMatch(p.ProcessName); } catch { } }
                if (deWindows) Gesto();
                if (pid == juego)
                {
                    // Volvio el juego: si se lo habian sacado, se avisa con cuanto duro
                    Robo r;
                    lock (cerrojoFoco) { r = robo; robo = null; }
                    if (r != null) AvisoFoco(r, DateTime.Now - r.Desde, false);
                    return;
                }
                if (antes != juego) return;
                if (cls.ToString() == "Ghost") return;   // "(No responde)": Windows tapa el juego colgado con una ventana de dwm; nadie le saco el foco
                MirarTeclas();   // el clic que lo cambio puede ser posterior a la ultima vuelta del reloj
                lock (cerrojoFoco) { if (robo != null) return; }
                // Lo hiciste vos: Alt, Windows, Ctrl o un clic en el momento del cambio, o una ventana del sistema que abris vos
                if (Apretada(0x12) || Apretada(0x5B) || Apretada(0x5C) || Apretada(0x11) || Apretada(0x01) || Apretada(0x02)) return;
                if ((DateTime.Now - juegoMinimizado).TotalMilliseconds < MinimizoMs) return;   // lo minimizaste vos (boton o atajo)
                if (deWindows || (DateTime.Now - gestoTuyo).TotalMilliseconds < GestoMs) return;   // fuiste vos con la tecla Windows, Alt+Tab o la barra
                double sinTocar = (DateTime.Now - UltimaEntrada()).TotalSeconds;
                string nom = ""; int hace = -1; bool tuyo = false;
                try { using (Process p = Process.GetProcessById(pid)) { nom = p.ProcessName; hace = (int)(DateTime.Now - p.StartTime).TotalSeconds; tuyo = LoAbristeVos(gestos, p.StartTime); } } catch { }
                if (nom == "" || tuyo || DeVos.IsMatch(nom)) return;
                StringBuilder tit = new StringBuilder(120);
                GetWindowText(hwnd, tit, 120);
                // El cartel de error del propio juego: fallo el juego (eso va en la pestaña Errores), nadie le saco el foco
                if (Regex.IsMatch(nom, "^(csrss|werfault)$", RegexOptions.IgnoreCase) && nomJuego != "" && tit.ToString().IndexOf(nomJuego, StringComparison.OrdinalIgnoreCase) >= 0) return;
                Robo n = new Robo(); n.Desde = DateTime.Now; n.Ventana = hwnd; n.Proc = nom; n.Titulo = tit.ToString().Trim(); n.AbiertoHace = hace; n.SinTocar = sinTocar;
                lock (cerrojoFoco) { robo = n; }
            }
            catch { }
        }

        // Lo llama la vuelta principal: si el juego sigue atras despues de 20 s, se avisa igual
        void RevisarFoco()
        {
            Robo r = null;
            DateTime u = UltimaEntrada();
            lock (cerrojoFoco)
            {
                // Mientras el juego esta atras: si tocaste teclado o mouse, se anota (es lo que dice si usabas esa ventana)
                if (robo != null && u > robo.Desde.AddMilliseconds(GraciaMs)) { if (robo.PrimerUso == DateTime.MinValue) robo.PrimerUso = u; robo.UltimoUso = u; }
                if (robo != null && (DateTime.Now - robo.Desde).TotalSeconds > 20) { r = robo; robo = null; }
            }
            if (r != null) AvisoFoco(r, DateTime.Now - r.Desde, true);
        }

        static string PistaFoco(string n)
        {
            string x = n.ToLowerInvariant();
            if (x == "discord" || x == "update") return T("Discord se puso adelante (suele pasar cuando se actualiza o con una llamada). Abrilo y dejalo actualizar antes de jugar.", "Discord came to the front (it usually happens when it updates or on a call). Open it and let it update before you play.");
            if (Regex.IsMatch(x, "^(steam|steamwebhelper)$")) return T("Steam abrió una ventana (amigos, una oferta o una actualización). En Steam > Configuración > Interfaz apagá que se abra al iniciar y las ofertas.", "Steam opened a window (friends, a sale or an update). In Steam > Settings > Interface, turn off opening at startup and sale popups.");
            if (Regex.IsMatch(x, "^(musnotification|musnotifyicon|mousocoreworker|wuauclt|usoclient)$")) return T("Windows Update te mostró un aviso de reinicio. Poné tus horas de juego en Configuración > Windows Update > Horas activas.", "Windows Update showed a restart notice. Set your gaming hours in Settings > Windows Update > Active hours.");
            if (x == "consent") return T("Un pedido de permiso de administrador (UAC): algún programa quiso instalarse o cambiar algo.", "An administrator permission prompt (UAC): some program wanted to install or change something.");
            if (x == "werfault" || x == "csrss") return T("Un aviso de error de Windows: algún programa se colgó o se cerró (mirá la pestaña Errores).", "A Windows error notice: some program hung or crashed (check the Errors tab).");
            if (Regex.IsMatch(x, "^(gamebar|gamebarftserver|xboxgamebarwidgets|gamebarpresencewriter)$")) return T("La Xbox Game Bar se abrió (Win+G o un widget). Si no la usás, apagala en Configuración > Juegos.", "The Xbox Game Bar opened (Win+G or a widget). If you do not use it, turn it off in Settings > Gaming.");
            if (Regex.IsMatch(x, "^(riotclientux|riotclientservices|epicgameslauncher|battle\\.net|eadesktop|upc|ubisoftconnect|galaxyclient)$")) return T("Un launcher de juegos abrió una ventana (un aviso o una actualización). Desactivá sus notificaciones o cerralo mientras jugás.", "A game launcher opened a window (a notice or an update). Turn off its notifications or close it while you play.");
            if (Regex.IsMatch(x, "^(nvidia overlay|nvidia app|nvcontainer|radeonsoftware|amdrsserv)$")) return T("El programa de la placa de video (overlay de NVIDIA o AMD) se puso adelante. Revisá sus avisos o apagá el overlay si no lo usás.", "The graphics card software (NVIDIA or AMD overlay) came to the front. Check its notices or turn off the overlay if you do not use it.");
            if (Regex.IsMatch(x, Navegadores)) return T("El navegador abrió una ventana o pestaña solo (una página o una notificación). Cerralo mientras jugás.", "The browser opened a window or tab by itself (a page or a notification). Close it while you play.");
            if (Regex.IsMatch(x, "^(powershell|pwsh|cmd|conhost|windowsterminal|openconsole)$")) return T("Una consola se puso adelante. Si abriste vos un script o Brío, es normal; si no, buscá qué tarea programada o programa la abre (Programador de tareas).", "A console came to the front. If you opened a script or Brío yourself, that is normal; if not, look for the scheduled task or program that opens it (Task Scheduler).");
            if (Regex.IsMatch(x, "^(widgets|widgetservice|widgetboard)$")) return T("El panel de Widgets se abrió (pasar el mouse por el clima de la barra o Win+W). Si no lo usás, se puede quitar.", "The Widgets panel opened (hovering the weather on the taskbar or Win+W). If you do not use it, it can be removed.");
            if (x == "explorer") return T("El Explorador de Windows abrió una ventana sola (por ejemplo al conectar un USB). Podés apagar la Reproducción automática en Configuración > Bluetooth y dispositivos.", "Windows Explorer opened a window by itself (for example when you plug in a USB). You can turn off AutoPlay in Settings > Bluetooth & devices.");
            return null;
        }

        // La opcion de Brío que resuelve ese culpable, con el nombre tal como se ve en Brío (lang\en-en\opciones.txt y el
        // Titulo-Corto de la pregunta de scripts\Gaming.ps1 / Debloat.ps1: Brío escribe sin tildes). null = Brío no tiene una.
        // "Desactivar las notificaciones de Windows" no va: apaga los avisos emergentes, que no le sacan el foco al juego.
        static string BrioFoco(string n)
        {
            string x = n.ToLowerInvariant();
            if (Regex.IsMatch(x, "^(gamebar|gamebarftserver|xboxgamebarwidgets|gamebarpresencewriter)$"))
                return T("\"Borrar la app Xbox Game Bar\" (pestaña Gaming, sección MODO JUEGO Y GAME BAR)", "\"Delete the Xbox Game Bar app\" (Gaming tab, GAME MODE AND GAME BAR section)");
            if (Regex.IsMatch(x, "^(widgets|widgetservice|widgetboard)$"))
                return T("\"Desactivar los Widgets\" (pestaña Debloat, sección INTERFAZ Y COMODIDAD)", "\"Disable Widgets\" (Debloat tab, INTERFACE AND COMFORT section)");
            return null;
        }

        void AvisoFoco(Robo r, TimeSpan dur, bool sigueAtras)
        {
            string clave = r.Proc.ToLowerInvariant();
            DateTime t;
            lock (cerrojoFoco)
            {
                roboFin = DateTime.Now; roboQuien = r.Proc;
                if (dur.TotalSeconds < BreveSeg && Parpadeo(dur.TotalSeconds, IsWindow(r.Ventana) && IsWindowVisible(r.Ventana), Recientes(breves, clave, DateTime.Now, BreveMin))) return;
                if (roboAvisado.TryGetValue(clave, out t) && (DateTime.Now - t).TotalMinutes < 2) return;
                roboAvisado[clave] = DateTime.Now;
            }
            Nivel? nv = NivelFoco(r.UsoSeg, r.AbiertoHace, r.SinTocar);
            if (nv == null || !Avisos.Activo("rend_foco", nv.Value)) return;   // la estabas usando, o apagado en Ajustes > Avisos (roboFin/roboQuien ya quedaron anotados)
            string cuanto = dur.TotalSeconds < 1 ? T("menos de 1 s", "less than 1 s") : ((int)Math.Round(dur.TotalSeconds)).ToString() + " s";
            string atras = sigueAtras ? T("más de " + cuanto + " (sigue atrás)", "for more than " + cuanto + " (still is)") : T(cuanto, "for " + cuanto);
            string quien = r.Proc + ".exe" + (r.Titulo != "" ? " (\"" + r.Titulo + "\")" : "");
            List<string> L = new List<string>();
            L.Add(Semaforo.Marca(nv.Value) + T("EL JUEGO PERDIÓ EL FOCO: ", "THE GAME LOST FOCUS: ") + Fecha(r.Desde) + "   (" + nomJuego + ")");
            L.Add("");
            L.Add(T("QUÉ PASÓ:", "WHAT HAPPENED:"));
            if (nv.Value == Nivel.Gris && r.SinTocar > JugandoSeg)
                L.Add(T("  " + quien + " se puso adelante cuando hacía " + (int)r.SinTocar + " s que no tocabas teclado ni mouse (en pausa, mirando o con joystick, que Windows no cuenta); el juego quedó atrás " + atras + ". Si lo abriste vos, es normal.",
                        "  " + quien + " came to the front when you had not touched keyboard or mouse for " + (int)r.SinTocar + " s (paused, watching or on a controller, which Windows does not count); the game stayed in the background " + atras + ". If you opened it yourself, that is normal."));
            else if (nv.Value == Nivel.Gris)
                L.Add(T("  " + quien + " se abrió hace " + r.AbiertoHace + " s y quedó adelante del juego " + atras + ". Si lo abriste vos (un acceso directo, un script, Brío), es normal; si no, algo lo abrió solo (una tarea programada, un instalador o un programa del inicio).",
                        "  " + quien + " started " + r.AbiertoHace + " s earlier and stayed in front of the game " + atras + ". If you opened it yourself (a shortcut, a script, Brío), that is normal; if not, something opened it by itself (a scheduled task, an installer or a startup program)."));
            else
                L.Add(T("  " + quien + " se puso adelante sin que usaras antes la tecla Windows, Alt+Tab o la barra de tareas ni hicieras clic en ese momento, y no lo usaste; el juego quedó atrás " + atras + ". Si lo abriste vos, es normal.",
                        "  " + quien + " came to the front without you using the Windows key, Alt+Tab or the taskbar before, or clicking at that moment, and you did not use it; the game stayed in the background " + atras + ". If you opened it yourself, that is normal."));
            L.Add(T("  Eso da un tirón o te saca del juego; en pantalla completa exclusiva, además lo minimiza.", "  That causes a stutter or takes you out of the game; in exclusive fullscreen it also minimizes it."));
            L.Add("");
            L.Add(T("QUÉ PROBAR:", "WHAT TO TRY:"));
            string pi = PistaFoco(r.Proc);
            L.Add("  - " + (pi ?? T("Si se repite, fijate si ese programa tiene avisos o ventanas que se abren solas y apagalos, o cerralo mientras jugás.", "If it happens again, check whether that program has popups or notices and turn them off, or close it while you play.")));
            string br = BrioFoco(r.Proc);
            if (br != null)   // el boton se llama igual que en la pestaña Sesión (MonitorSesion.BrioRuta: instalado o no)
                L.Add("  - " + T("En Brío podés probar: " + br + ". El botón \"" + (MonitorSesion.BrioRuta() != null ? "Abrir Brío" : "Descargar Brío") + "\" está en la pestaña Sesión.",
                                 "In Brío you can try: " + br + ". The \"" + (MonitorSesion.BrioRuta() != null ? "Open Brío" : "Get Brío") + "\" button is in the Session tab."));
            L.Add(T("  - Si jugás en pantalla completa exclusiva, pasá a \"Pantalla completa sin bordes\": así estos cambios no minimizan el juego.", "  - If you play in exclusive fullscreen, switch to \"Borderless fullscreen\": then these changes do not minimize the game."));
            foreach (string x in L) Log(x);
            Log("");
            Agregar(string.Join("\r\n", L.ToArray()).TrimEnd(), nv.Value == Nivel.Gris ? 0 : 1);   // informativo: no suma al contador
        }

        // ---------- Mediciones (sin WMI: contadores de Windows y llamadas directas) ----------
        [DllImport("kernel32.dll")] static extern bool GetSystemTimes(out long idle, out long kernel, out long user);
        [StructLayout(LayoutKind.Sequential)] struct MEMSTAT { public int dwLength; public int dwMemoryLoad; public ulong total, avail, totPage, availPage, totVirt, availVirt, availExt; }
        [DllImport("kernel32.dll")] static extern bool GlobalMemoryStatusEx(ref MEMSTAT m);

        [StructLayout(LayoutKind.Explicit)] struct PDH_VAL { [FieldOffset(0)] public int CStatus; [FieldOffset(8)] public double Valor; }
        [DllImport("pdh.dll", CharSet = CharSet.Unicode)] static extern int PdhOpenQuery(string src, IntPtr user, out IntPtr q);
        [DllImport("pdh.dll", CharSet = CharSet.Unicode)] static extern int PdhAddEnglishCounter(IntPtr q, string path, IntPtr user, out IntPtr c);
        [DllImport("pdh.dll")] static extern int PdhCollectQueryData(IntPtr q);
        [DllImport("pdh.dll")] static extern int PdhGetFormattedCounterValue(IntPtr c, int fmt, IntPtr tipo, out PDH_VAL v);
        [DllImport("pdh.dll", CharSet = CharSet.Unicode)] static extern int PdhGetFormattedCounterArray(IntPtr c, int fmt, ref int tam, out int cant, IntPtr buf);
        [DllImport("pdh.dll")] static extern int PdhCloseQuery(IntPtr q);
        const int PDH_DOUBLE = 0x200 | 0x8000; // double, sin limite de 100

        IntPtr q, cPerf, cDisco, cGpu;
        long idle0, ker0, usr0;

        void AbrirContadores()
        {
            if (PdhOpenQuery(null, IntPtr.Zero, out q) != 0) { q = IntPtr.Zero; return; }
            if (PdhAddEnglishCounter(q, "\\Processor Information(_Total)\\% Processor Performance", IntPtr.Zero, out cPerf) != 0) cPerf = IntPtr.Zero;
            if (PdhAddEnglishCounter(q, "\\PhysicalDisk(*)\\% Idle Time", IntPtr.Zero, out cDisco) != 0) cDisco = IntPtr.Zero;
            if (PdhAddEnglishCounter(q, "\\GPU Engine(*engtype_3D)\\Utilization Percentage", IntPtr.Zero, out cGpu) != 0) cGpu = IntPtr.Zero;
            PdhCollectQueryData(q);
            GetSystemTimes(out idle0, out ker0, out usr0);
        }

        void CerrarContadores()
        {
            if (q != IntPtr.Zero) PdhCloseQuery(q);
            q = cPerf = cDisco = cGpu = IntPtr.Zero;
        }

        // Lee todas las instancias de un contador (nombre, valor)
        static List<KeyValuePair<string, double>> Arreglo(IntPtr c)
        {
            List<KeyValuePair<string, double>> r = new List<KeyValuePair<string, double>>();
            if (c == IntPtr.Zero) return r;
            int tam = 0, cant;
            PdhGetFormattedCounterArray(c, PDH_DOUBLE, ref tam, out cant, IntPtr.Zero);
            if (tam <= 0) return r;
            IntPtr buf = Marshal.AllocHGlobal(tam);
            try
            {
                if (PdhGetFormattedCounterArray(c, PDH_DOUBLE, ref tam, out cant, buf) != 0) return r;
                // Cada item: puntero al nombre y el valor, alineado a 8 bytes (24 bytes en 32 y 64 bits)
                const int paso = 24;
                for (int i = 0; i < cant; i++)
                {
                    IntPtr item = new IntPtr(buf.ToInt64() + (long)i * paso);
                    string nom = Marshal.PtrToStringUni(Marshal.ReadIntPtr(item));
                    int st = Marshal.ReadInt32(item, 8);
                    double v = BitConverter.Int64BitsToDouble(Marshal.ReadInt64(item, 16));
                    if (st == 0 || st == 1) r.Add(new KeyValuePair<string, double>(nom ?? "", v));
                }
            }
            finally { Marshal.FreeHGlobal(buf); }
            return r;
        }

        class Muestra { public double Cpu = -1, Perf = -1, DiscoOcupado = -1, Gpu = -1; public int Ram = -1; }

        Muestra Medir()
        {
            Muestra m = new Muestra();
            long i1, k1, u1;
            if (GetSystemTimes(out i1, out k1, out u1))
            {
                long di = i1 - idle0, dt = (k1 - ker0) + (u1 - usr0);
                if (dt > 0) m.Cpu = Math.Max(0, Math.Min(100, 100.0 * (dt - di) / dt));
                idle0 = i1; ker0 = k1; usr0 = u1;
            }
            MEMSTAT ms = new MEMSTAT(); ms.dwLength = Marshal.SizeOf(typeof(MEMSTAT));
            if (GlobalMemoryStatusEx(ref ms)) m.Ram = ms.dwMemoryLoad;
            if (q != IntPtr.Zero && PdhCollectQueryData(q) == 0)
            {
                PDH_VAL v;
                if (cPerf != IntPtr.Zero && PdhGetFormattedCounterValue(cPerf, PDH_DOUBLE, IntPtr.Zero, out v) == 0 && (v.CStatus == 0 || v.CStatus == 1)) m.Perf = v.Valor;
                // Disco: el mas ocupado (100 - % inactivo), sin contar el total
                foreach (KeyValuePair<string, double> d in Arreglo(cDisco))
                    if (d.Key != "_Total") m.DiscoOcupado = Math.Max(m.DiscoOcupado, Math.Max(0, Math.Min(100, 100 - d.Value)));
                // Placa de video: lo que usa cada programa en 3D, se suma por programa y se toma el mayor
                Dictionary<string, double> porPid = new Dictionary<string, double>();
                foreach (KeyValuePair<string, double> g in Arreglo(cGpu))
                {
                    Match mt = Regex.Match(g.Key, "pid_(\\d+)_");
                    string k = mt.Success ? mt.Groups[1].Value : g.Key;
                    double s; porPid.TryGetValue(k, out s); porPid[k] = s + g.Value;
                }
                foreach (double s in porPid.Values) m.Gpu = Math.Max(m.Gpu, Math.Min(100, s));
            }
            return m;
        }

        // ---------- Quien esta usando la PC (solo cuando algo se dispara) ----------
        [DllImport("kernel32.dll")] static extern IntPtr OpenProcess(int acc, bool inh, int pid);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
        [DllImport("kernel32.dll")] static extern bool GetProcessTimes(IntPtr h, out long c, out long e, out long k, out long u);
        [StructLayout(LayoutKind.Sequential)] struct IO_COUNTERS { public ulong ReadOps, WriteOps, OtherOps, ReadBytes, WriteBytes, OtherBytes; }
        [DllImport("kernel32.dll")] static extern bool GetProcessIoCounters(IntPtr h, out IO_COUNTERS io);
        [DllImport("psapi.dll")] static extern bool GetProcessMemoryInfo(IntPtr h, out PMC pmc, int cb);
        [StructLayout(LayoutKind.Sequential)] struct PMC { public int cb, PageFaultCount; public IntPtr Peak, WorkingSet, QPeakPaged, QPaged, QPeakNonPaged, QNonPaged, Pagefile, PeakPagefile, Private; }

        class Proc { public int Pid; public string Nombre; public long Cpu; public ulong Io; public long Mem; }

        static Dictionary<int, Proc> Foto()
        {
            Dictionary<int, Proc> r = new Dictionary<int, Proc>();
            foreach (Process p in Process.GetProcesses())
            {
                try
                {
                    Proc x = new Proc(); x.Pid = p.Id; x.Nombre = p.ProcessName;
                    IntPtr h = OpenProcess(0x1000, false, p.Id); // solo consulta limitada
                    if (h != IntPtr.Zero)
                    {
                        long c, e, k, u;
                        if (GetProcessTimes(h, out c, out e, out k, out u)) x.Cpu = k + u;
                        IO_COUNTERS io;
                        if (GetProcessIoCounters(h, out io)) x.Io = io.ReadBytes + io.WriteBytes;
                        PMC pm; pm.cb = 0;
                        if (GetProcessMemoryInfo(h, out pm, Marshal.SizeOf(typeof(PMC)))) x.Mem = pm.Private.ToInt64();
                        CloseHandle(h);
                    }
                    r[x.Pid] = x;
                }
                catch { }
                finally { p.Dispose(); }
            }
            return r;
        }

        class Uso { public string Nombre; public double Valor; }

        // Los que mas usaron procesador y disco en ~1 s, y los que mas RAM ocupan (sin contar el juego)
        void Culpables(out List<Uso> cpu, out List<Uso> disco, out List<Uso> ram)
        {
            Dictionary<int, Proc> a = Foto();
            DateTime t0 = DateTime.UtcNow;
            Dormir(1000);
            Dictionary<int, Proc> b = Foto();
            double seg = Math.Max(0.2, (DateTime.UtcNow - t0).TotalSeconds);
            int nucleos = Environment.ProcessorCount;
            Dictionary<string, Uso> pc = new Dictionary<string, Uso>(), pd = new Dictionary<string, Uso>(), pr = new Dictionary<string, Uso>();
            foreach (Proc y in b.Values)
            {
                if (y.Pid == pidJuego || y.Pid == 0 || y.Nombre == "Idle") continue;
                Proc x;
                if (a.TryGetValue(y.Pid, out x))
                {
                    double c = (y.Cpu - x.Cpu) / 1e7 / seg / nucleos * 100;
                    double d = (double)(y.Io - x.Io) / seg / 1048576;
                    Sumar(pc, y.Nombre, c); Sumar(pd, y.Nombre, d);
                }
                Sumar(pr, y.Nombre, y.Mem / 1048576.0);
            }
            cpu = Top(pc, 1); disco = Top(pd, 1); ram = Top(pr, 300);
        }

        static void Sumar(Dictionary<string, Uso> d, string n, double v)
        {
            Uso u;
            if (!d.TryGetValue(n, out u)) { u = new Uso(); u.Nombre = n; d[n] = u; }
            u.Valor += Math.Max(0, v);
        }

        static List<Uso> Top(Dictionary<string, Uso> d, double minimo)
        {
            List<Uso> l = new List<Uso>(d.Values);
            l.Sort(delegate (Uso x, Uso y) { return y.Valor.CompareTo(x.Valor); });
            List<Uso> r = new List<Uso>();
            foreach (Uso u in l) { if (u.Valor < minimo || r.Count >= 4) break; r.Add(u); }
            return r;
        }

        // Que suele ser cada programa que aparece de culpable
        static string Pista(string n)
        {
            string x = n.ToLowerInvariant();
            if (x == "msmpeng" || x == "mpdefendercoreservice") return T("el antivirus de Windows está analizando. Agregá la carpeta de tus juegos a las exclusiones de Defender.", "Windows antivirus is scanning. Add your games folder to Defender exclusions.");
            if (Regex.IsMatch(x, "^(tiworker|trustedinstaller|mousocoreworker|wuauclt|usoclient|setuphost)$")) return T("Windows Update está instalando algo. Dejalo terminar o pausá las actualizaciones mientras jugás.", "Windows Update is installing something. Let it finish or pause updates while you play.");
            if (Regex.IsMatch(x, "^(searchindexer|searchprotocolhost|searchfilterhost)$")) return T("la búsqueda de Windows está indexando archivos.", "Windows search is indexing files.");
            if (x == "system") return T("son drivers (Windows los cuenta como System). Actualizá los drivers de la placa madre, red y video.", "these are drivers (Windows counts them as System). Update your motherboard, network and video drivers.");
            if (Regex.IsMatch(x, "^(steam|steamwebhelper|epicgameslauncher|epicwebhelper|battle\\.net|agent|eadesktop|riotclientservices|ubisoftconnect|upc|galaxyclient)$")) return T("un launcher de juegos está descargando o actualizando. Pausá las descargas mientras jugás.", "a game launcher is downloading or updating. Pause downloads while you play.");
            if (Regex.IsMatch(x, Navegadores)) return T("el navegador (pestañas o videos abiertos). Cerralo o pausá los videos.", "the browser (open tabs or videos). Close it or pause the videos.");
            if (x == "discord") return T("Discord (si estás transmitiendo o con muchas animaciones).", "Discord (if you are streaming or have lots of animations).");
            if (Regex.IsMatch(x, "^(obs64|obs32|streamlabs|nvcontainer|nvidia share|medal|outplayed)$")) return T("un programa de grabación o clips.", "a recording or clips program.");
            if (Regex.IsMatch(x, "^(onedrive|dropbox|googledrivefs)$")) return T("la nube está sincronizando archivos. Pausala mientras jugás.", "cloud storage is syncing files. Pause it while you play.");
            if (x == "dwm") return T("el escritorio de Windows (dwm). Suele subir con varios monitores, HDR o grabación.", "the Windows desktop (dwm). It usually goes up with several monitors, HDR or recording.");
            return null;
        }

        static string P(double v) { return ((int)Math.Round(v)).ToString() + " %"; }

        // ---------- Vuelta principal ----------
        void Vuelta()
        {
            while (!parar)
            {
                try { Paso(); }
                catch (Exception ex) { Log("Error: " + ex.Message); }
                if (Dormir(pidJuego != 0 ? 1000 : 2000)) break;
            }
            CerrarContadores();
        }

        DateTime fueraDesde;
        readonly Queue<Muestra> ultimas = new Queue<Muestra>();
        double perfMax;
        readonly Dictionary<string, DateTime> avisado = new Dictionary<string, DateTime>();

        void Paso()
        {
            string nom;
            int pid = JuegoAdelante(out nom);
            if (pid != 0 && pid != pidJuego)
            {
                // Empezo un juego (o se cambio de juego)
                CerrarContadores();
                lock (cerrojoFoco) robo = null;   // lo pendiente era del juego anterior
                pidJuego = pid; nomJuego = nom; JuegoAhora = nom;
                ultimas.Clear(); perfMax = 0; avisado.Clear();
                AbrirContadores();
                Log(T("Jugando: ", "Playing: ") + nom);
                return;
            }
            if (pidJuego == 0) return;
            if (pid == 0)
            {
                // Si el juego queda atras mas de 60 s (o se cerro), se deja de medir
                if (fueraDesde == DateTime.MinValue) fueraDesde = DateTime.Now;
                bool vivo = false;
                try { using (Process p = Process.GetProcessById(pidJuego)) vivo = !p.HasExited; } catch { }
                // Al cerrar el juego Windows pone adelante lo que haya atras: eso no es perder el foco
                if (!vivo || !IsWindow(ventanaJuego)) lock (cerrojoFoco) robo = null;
                RevisarFoco();
                if (!vivo || (DateTime.Now - fueraDesde).TotalSeconds > 60)
                {
                    Log(T("Dejó de jugar: ", "Stopped playing: ") + nomJuego);
                    pidJuego = 0; nomJuego = ""; JuegoAhora = ""; CerrarContadores(); ultimas.Clear();
                }
                return;
            }
            fueraDesde = DateTime.MinValue;
            RevisarFoco();

            Muestra m = Medir();
            ultimas.Enqueue(m);
            while (ultimas.Count > 6) ultimas.Dequeue();
            if (m.Perf > perfMax) perfMax = m.Perf;
            if (ultimas.Count < 4) return;

            // Algo tiene que pasar 3 segundos seguidos para contar (un pico suelto no baja los FPS)
            Muestra[] u = ultimas.ToArray();
            int n = u.Length;
            bool cpuAlta = true, ramLlena = true, discoLleno = true, lento = true;
            for (int i = n - 3; i < n; i++)
            {
                cpuAlta &= u[i].Cpu >= 95;
                ramLlena &= u[i].Ram >= 92;
                discoLleno &= u[i].DiscoOcupado >= 90;
                lento &= perfMax >= 80 && u[i].Perf >= 0 && u[i].Perf < perfMax * 0.65 && u[i].Cpu >= 30;
            }
            string tipo = cpuAlta ? "cpu" : ramLlena ? "ram" : discoLleno ? "disco" : lento ? "lento" : null;
            if (tipo == null) return;
            DateTime t;
            if (avisado.TryGetValue(tipo, out t) && (DateTime.Now - t).TotalMinutes < 3) return;
            avisado[tipo] = DateTime.Now;
            if (!Reporte(tipo, m)) avisado[tipo] = DateTime.Now.AddMinutes(-2);   // era el juego solo: se vuelve a mirar en 1 min
        }

        string causaLento = "";

        // El procesador al 100 % por el juego solo (cargando, compilando shaders o porque es el limite) es normal, igual que la
        // placa de video al 100 %: se avisa si los programas de fondo suman FondoMinCpu o mas.
        const double FondoMinCpu = 15;
        internal static bool HayFondo(IEnumerable<double> usos) { double s = 0; foreach (double u in usos) s += u; return s >= FondoMinCpu; }

        // false = no habia nada que avisar
        bool Reporte(string tipo, Muestra m)
        {
            if (!Avisos.Activo("rend_bajon", Nivel.Amarillo)) return true;   // Ajustes > Avisos
            List<Uso> cpu, disco, ram;
            Culpables(out cpu, out disco, out ram);
            if (tipo == "cpu" && !HayFondo(cpu.ConvertAll(delegate (Uso x) { return x.Valor; }))) return false;
            CultureInfo ci = CultureInfo.InvariantCulture;
            List<string> L = new List<string>();
            L.Add(Semaforo.Marca(Nivel.Amarillo) + T("BAJÓN EN ", "DROP IN ") + nomJuego + ": " + Fecha(DateTime.Now));
            L.Add("");
            L.Add(T("QUÉ PASÓ:", "WHAT HAPPENED:"));
            List<Uso> culp = null;
            string unidad = " %";
            if (tipo == "cpu")
            {
                L.Add(T("  El procesador estuvo al 100 % varios segundos: eso baja los FPS y da tirones.", "  The CPU was at 100 % for several seconds: that lowers FPS and causes stutters."));
                culp = cpu;
            }
            else if (tipo == "ram")
            {
                L.Add(T("  La memoria RAM está casi llena (" + P(m.Ram) + "): Windows empieza a usar el disco y el juego da tirones.", "  RAM is almost full (" + P(m.Ram) + "): Windows starts using the drive and the game stutters."));
                culp = ram; unidad = " MB";
            }
            else if (tipo == "disco")
            {
                L.Add(T("  Un disco estuvo al 100 % varios segundos: el juego espera para cargar cosas y da tirones.", "  A drive was at 100 % for several seconds: the game waits to load things and stutters."));
                culp = disco; unidad = " MB/s";
            }
            else
            {
                L.Add(T("  El procesador bajó mucho su velocidad (" + P(m.Perf) + " de su máximo de " + P(perfMax) + ") mientras jugabas.", "  The CPU lowered its speed a lot (" + P(m.Perf) + " of its " + P(perfMax) + " max) while you were playing."));
                // Con la pestaña CPU prendida se sabe si fue temperatura o energia (antes solo se podia adivinar)
                Xuca.Foto f = MonitorPC.PicoEntre(DateTime.Now.AddSeconds(-15), DateTime.Now.AddSeconds(1));
                int tj = MonitorPC.TjMax;
                if (f != null && Xuca.Foto.Hay(f.CpuT) && f.CpuT >= tj - 6)
                {
                    causaLento = "temp";
                    L.Add(T("  Es TEMPERATURA: el procesador está a " + (int)f.CpuT + " °C y su límite es " + tj + " °C, así que se frena solo para no dañarse.", "  It is TEMPERATURE: the CPU is at " + (int)f.CpuT + " °C and its limit is " + tj + " °C, so it throttles itself to avoid damage."));
                }
                else if (f != null && Xuca.Foto.Hay(f.CpuT))
                {
                    causaLento = "energia";
                    L.Add(T("  No es temperatura (el procesador está a " + (int)f.CpuT + " °C, lejos de su límite de " + tj + " °C): es ENERGÍA. Plan de energía en ahorro, notebook a batería o un límite de potencia de la placa madre.", "  It is not temperature (the CPU is at " + (int)f.CpuT + " °C, far from its " + tj + " °C limit): it is POWER. Power saver plan, laptop on battery or a motherboard power limit."));
                }
                else
                {
                    causaLento = "";
                    L.Add(T("  Casi siempre es temperatura (se calienta y se frena solo) o energía (notebook a batería, plan de ahorro). Con la pestaña CPU prendida (y PawnIO instalado) se sabe cuál de las dos.", "  It is almost always temperature (it heats up and slows itself) or power (laptop on battery, power saver plan). With the CPU tab on (and PawnIO installed) you can tell which."));
                }
            }
            // Si justo antes el juego quedo atras de otro programa (lo hayas abierto vos o no), seguro tuvo que ver
            string rq = ""; DateTime rf;
            lock (cerrojoFoco) { rq = roboQuien; rf = roboFin; }
            if (rq != "" && (DateTime.Now - rf).TotalSeconds < 15)
                L.Add(T("  Justo antes, el juego quedó atrás de " + rq + ".exe: volver al juego también da tirones.", "  Right before, the game was behind " + rq + ".exe: switching back to the game also causes stutters."));
            List<string> pistas = new List<string>();
            if (culp != null && culp.Count > 0)
            {
                StringBuilder sb = new StringBuilder();
                foreach (Uso x in culp)
                {
                    if (sb.Length > 0) sb.Append(", ");
                    sb.Append(x.Nombre + " (" + (unidad == " %" ? P(x.Valor) : ((int)Math.Round(x.Valor)).ToString() + unidad) + ")");
                    string pi = tipo != "ram" && x.Valor < 10 ? null : Pista(x.Nombre);   // con menos de 10 % (o 10 MB/s) no es el culpable
                    if (pi != null && pistas.Count < 3) pistas.Add(x.Nombre + ": " + pi);
                }
                L.Add(T("  Lo que más lo usó, sin contar el juego: ", "  What used it the most, not counting the game: ") + sb.ToString());
            }
            L.Add("");
            L.Add(T("QUÉ PROBAR:", "WHAT TO TRY:"));
            foreach (string pi in pistas) L.Add("  - " + pi);
            if (tipo == "cpu") L.Add(T("  - Cerrá esos programas (o lo que no uses) mientras jugás.", "  - Close those programs (or whatever you do not use) while gaming."));
            if (tipo == "ram") L.Add(T("  - Cerrá el navegador y programas pesados mientras jugás. Si pasa seguido, te conviene más RAM.", "  - Close the browser and heavy programs while gaming. If it happens often, more RAM would help."));
            if (tipo == "disco") L.Add(T("  - Si el juego está en un disco HDD, pasalo a un SSD. Revisá la salud del disco con CrystalDiskInfo.", "  - If the game is on an HDD, move it to an SSD. Check the drive health with CrystalDiskInfo."));
            if (tipo == "lento")
            {
                if (causaLento != "energia") L.Add(T("  - Limpiá el polvo del cooler y del gabinete, y revisá la pasta térmica (si tiene más de 3-4 años, cambiala). En la pestaña CPU ves la temperatura en vivo.", "  - Clean the dust from the cooler and case, and check the thermal paste (replace it if it is over 3-4 years old). The CPU tab shows the temperature live."));
                if (causaLento != "temp") L.Add(T("  - Poné el plan de energía en Equilibrado o Alto rendimiento. En notebook: jugá enchufada.", "  - Set the power plan to Balanced or High performance. On a laptop: play plugged in."));
            }
            L.Add("");
            L.Add(T("DATOS:", "DATA:"));
            L.Add(T("  Procesador: ", "  CPU: ") + P(m.Cpu) + (m.Perf >= 0 ? T("   ·   velocidad: ", "   ·   speed: ") + P(m.Perf) : "")
                + "   ·   RAM: " + P(m.Ram)
                + (m.DiscoOcupado >= 0 ? T("   ·   disco más ocupado: ", "   ·   busiest drive: ") + P(m.DiscoOcupado) : "")
                + (m.Gpu >= 0 ? T("   ·   placa de video: ", "   ·   graphics card: ") + P(m.Gpu) : ""));
            string pc = MonitorPC.ResumenAhora();
            if (pc != "") L.Add(T("  Sensores: ", "  Sensors: ") + pc);

            foreach (string x in L) Log(x);
            Log("");
            Agregar(string.Join("\r\n", L.ToArray()).TrimEnd(), 1);
            return true;
        }
    }
}
