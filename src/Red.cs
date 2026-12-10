// Monitor de red: latencia en vivo (ping, promedio, jitter, perdida), y avisa cuando se corta internet o sube el ping, y explica por que.
// Todo corre en un hilo aparte con prioridad baja; la ventana solo existe mientras esta abierta.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Diagnostics.Eventing.Reader;
using System.Globalization;
using System.IO;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Win32;

namespace Xuca
{
    public class MonitorRed : Modulo
    {
        public MonitorRed()
        {
            Clave = "red"; PestEs = "Red"; PestEn = "Network"; TipEs = "Red"; TipEn = "Net"; NombreEs = "Monitor de red"; NombreEn = "Network Monitor";
            RegistroArch = "registro_red.txt"; HistArch = "historial_red.txt";
            ContEs = "Cortes y lag"; ContEn = "Drops and lag";
            VacioEs = "Todo bien por ahora. Si se corta internet o sube el ping, acá vas a ver qué pasó.";
            VacioEn = "All good so far. If the internet drops or ping goes up, you will see here what happened.";
            ApagadoEs = "El monitor de red está apagado. Prendelo con la casilla \"Activado\" para saber por qué se corta internet o sube el ping.";
            ApagadoEn = "The network monitor is off. Turn it on with the \"Enabled\" box to find out why the internet drops or ping goes up.";
        }

        // Cada cuanto se mira (ms). 40 vueltas = 10 s para medir el lag.
        const int Espera = 250;

        class Placa { public string Id, Nombre, Desc, Tipo, Gw; public bool Arriba; public long Vel; }
        class Cambio { public DateTime T; public string Nombre, Tipo; public bool Arriba; public long Vel; }

        static readonly Regex Virtuales = new Regex("Virtual|VPN|Hyper-V|VMware|VirtualBox|TAP-|Loopback|Bluetooth|WAN Miniport|Npcap|ZeroTier|Tailscale|Radmin|Hamachi|WireGuard|Kernel Debug", RegexOptions.IgnoreCase);
        static readonly Regex Sospechosos = new Regex(@"^(steam|EpicGamesLauncher|Battle\.net|Agent|EADesktop|RiotClientServices|OneDrive|Dropbox|GoogleDriveFS|qbittorrent|uTorrent|BitTorrent|obs64|MoUsoCoreWorker|TiWorker|wuauclt)$", RegexOptions.IgnoreCase);

        Thread hilo;
        volatile bool parar;
        readonly ManualResetEvent despertar = new ManualResetEvent(false);
        volatile bool cambioRed = true;

        readonly Ping p1 = new Ping(), p2 = new Ping(), p3 = new Ping();
        int rtt = -1, rttR = -1;
        // Ping al router en vivo (cada ~1 s, sin frenar el resto): sirve para decir si el problema esta en tu red o fuera de tu casa
        readonly Ping p4 = new Ping();
        volatile int routerAhora = -1, routerProm = -1;
        volatile bool pingREnCurso;
        // Ultima prueba de velocidad (se hace en su propia ventana); solo queda en memoria, no se guarda
        volatile ResVeloc veloRes;
        // Consumo de datos: bytes por dia (medidos mientras Pulso esta abierto), en Documentos\Pulso\consumo_red.txt
        readonly Dictionary<string, long> usoDias = new Dictionary<string, long>();
        readonly Dictionary<string, long> usoPrev = new Dictionary<string, long>();
        readonly object cerrojoUso = new object();

        List<Placa> prev;
        readonly List<Cambio> hist = new List<Cambio>();
        string rIni;
        bool gwResponde, gwFallo, gwProbado, enCorte, enLag;
        int fallos, pasos, baseR;
        double baseP = 9999;
        long pool0;
        readonly Queue<int> mues = new Queue<int>();
        DateTime iniPosible, ini, fin, lagIni;

        protected override void Empezar()
        {
            // Todo de cero (por si se apago y se volvio a prender)
            parar = false; despertar.Reset(); cambioRed = true;
            hist.Clear(); mues.Clear();
            gwResponde = gwFallo = gwProbado = enCorte = enLag = false;
            fallos = 0; pasos = 0; baseP = 9999; routerAhora = -1; routerProm = -1;
            usoPrev.Clear(); CargarUso();
            // Windows avisa cuando cambia algo de la red: asi se relee la lista de placas solo cuando hace falta
            NetworkChange.NetworkAddressChanged += AlCambiar;
            NetworkChange.NetworkAvailabilityChanged += AlCambiarDisp;
            hilo = new Thread(Vuelta);
            hilo.IsBackground = true;
            hilo.Priority = ThreadPriority.BelowNormal;
            hilo.Start();
        }

        protected override void Terminar()
        {
            NetworkChange.NetworkAddressChanged -= AlCambiar;
            NetworkChange.NetworkAvailabilityChanged -= AlCambiarDisp;
            parar = true;
            despertar.Set();
            if (hilo != null) hilo.Join(3000);
            GuardarUso();
        }

        void AlCambiar(object s, EventArgs e) { cambioRed = true; }
        void AlCambiarDisp(object s, NetworkAvailabilityEventArgs e) { cambioRed = true; }

        // Duerme sin gastar nada; devuelve true si hay que cerrar
        bool Dormir(int ms) { return despertar.WaitOne(ms) || parar; }

        // ---------- Placas ----------
        static bool EsFisica(NetworkInterface n)
        {
            NetworkInterfaceType t = n.NetworkInterfaceType;
            bool tipoOk = t == NetworkInterfaceType.Ethernet || t == NetworkInterfaceType.Wireless80211 || t == NetworkInterfaceType.GigabitEthernet || t == NetworkInterfaceType.FastEthernetT || t == NetworkInterfaceType.FastEthernetFx || t == NetworkInterfaceType.Ethernet3Megabit;
            return tipoOk && !Virtuales.IsMatch(n.Description ?? "");
        }

        // Placas de red fisicas (cable y WiFi), sin las virtuales ni las VPN
        static List<Placa> Placas()
        {
            List<Placa> r = new List<Placa>();
            foreach (NetworkInterface n in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (!EsFisica(n)) continue;
                Placa p = new Placa();
                p.Id = n.Id; p.Nombre = n.Name; p.Desc = n.Description;
                p.Tipo = n.NetworkInterfaceType == NetworkInterfaceType.Wireless80211 ? "WiFi" : "Cable";
                p.Arriba = n.OperationalStatus == OperationalStatus.Up;
                try { p.Vel = n.Speed; } catch { }
                try
                {
                    foreach (GatewayIPAddressInformation g in n.GetIPProperties().GatewayAddresses)
                    {
                        if (g.Address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork && g.Address.ToString() != "0.0.0.0") { p.Gw = g.Address.ToString(); break; }
                    }
                }
                catch { }
                r.Add(p);
            }
            return r;
        }

        // "2.5 Gbps", "1 Gbps", "100 Mbps"
        static string VelTexto(long bps)
        {
            if (bps <= 0) return "";
            CultureInfo ci = CultureInfo.InvariantCulture;
            if (bps >= 1000000000) return ((double)bps / 1000000000).ToString("0.#", ci) + " Gbps";
            return ((double)bps / 1000000).ToString("0", ci) + " Mbps";
        }

        static string Router(List<Placa> l)
        {
            if (l == null) return null;
            foreach (Placa x in l) if (x.Arriba && x.Gw != null) return x.Gw;
            return null;
        }

        // ---------- Pings ----------
        // Internet anda si responde Cloudflare o Google (se preguntan los dos a la vez). Deja en rtt el mas bajo.
        bool HayInternet()
        {
            rtt = -1;
            Task<PingReply> a = null, b = null;
            try { a = p1.SendPingAsync("1.1.1.1", 800); } catch { }
            try { b = p2.SendPingAsync("8.8.8.8", 800); } catch { }
            foreach (Task<PingReply> x in new Task<PingReply>[] { a, b })
            {
                if (x == null) continue;
                try
                {
                    x.Wait();
                    if (x.Result.Status == IPStatus.Success)
                    {
                        int v = (int)x.Result.RoundtripTime;
                        if (rtt < 0 || v < rtt) rtt = v;
                    }
                }
                catch { }
            }
            return rtt >= 0;
        }

        bool PingRouter(string ip)
        {
            rttR = -1;
            if (ip == null) return false;
            try
            {
                PingReply rp = p3.Send(ip, 500);
                if (rp.Status == IPStatus.Success) { rttR = (int)rp.RoundtripTime; return true; }
            }
            catch { }
            return false;
        }

        // Ping promedio al router (5 intentos); -1 si no responde
        int PingRouterProm(string ip)
        {
            int suma = 0, n = 0;
            for (int i = 0; i < 5; i++) if (PingRouter(ip)) { suma += rttR; n++; }
            return n == 0 ? -1 : suma / n;
        }

        // Bytes que entraron y salieron por las placas fisicas
        internal static void Trafico(out long rx, out long tx)
        {
            rx = 0; tx = 0;
            foreach (NetworkInterface n in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (n.OperationalStatus != OperationalStatus.Up || !EsFisica(n)) continue;
                try { IPInterfaceStatistics st = n.GetIPStatistics(); rx += st.BytesReceived; tx += st.BytesSent; } catch { }
            }
        }

        void PingRouterVivo()
        {
            string ip = rIni;
            if (ip == null || pingREnCurso) return;
            pingREnCurso = true;
            try
            {
                p4.SendPingAsync(ip, 500).ContinueWith(delegate(Task<PingReply> t)
                {
                    int v = -1;
                    try { if (!t.IsFaulted && !t.IsCanceled && t.Result.Status == IPStatus.Success) v = (int)t.Result.RoundtripTime; } catch { }
                    routerAhora = v;
                    if (v >= 0) routerProm = routerProm < 0 ? v : (routerProm * 3 + v) / 4;   // promedio movil: un pico suelto no cambia el diagnostico
                    pingREnCurso = false;
                });
            }
            catch { pingREnCurso = false; }
        }

        // ---------- Consumo de datos y limite mensual ----------
        string ArchUso() { return Path.Combine(Path.GetDirectoryName(LogF), "consumo_red.txt"); }
        static string Hoy() { return DateTime.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture); }

        void CargarUso()
        {
            lock (cerrojoUso)
            {
                usoDias.Clear();
                try
                {
                    foreach (string l in File.ReadAllLines(ArchUso()))
                    {
                        string[] p = l.Split(';'); long v;
                        if (p.Length == 2 && p[0].Length == 10 && long.TryParse(p[1], out v)) usoDias[p[0]] = v;
                    }
                }
                catch { }
            }
        }

        void GuardarUso()
        {
            lock (cerrojoUso)
            {
                try
                {
                    List<string> claves = new List<string>(usoDias.Keys);
                    claves.Sort();
                    while (claves.Count > 62) { usoDias.Remove(claves[0]); claves.RemoveAt(0); }   // se guardan ~2 meses
                    List<string> ls = new List<string>();
                    foreach (string k in claves) ls.Add(k + ";" + usoDias[k]);
                    File.WriteAllLines(ArchUso(), ls.ToArray());
                }
                catch { }
            }
        }

        // Suma lo que se uso desde la ultima vez, placa por placa: si una placa se desconecta y vuelve, su contador no se cuenta de nuevo
        void SumarUso()
        {
            long nuevo = 0;
            foreach (NetworkInterface n in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (n.OperationalStatus != OperationalStatus.Up || !EsFisica(n)) continue;
                try
                {
                    IPInterfaceStatistics st = n.GetIPStatistics();
                    long cur = st.BytesReceived + st.BytesSent, ant;
                    if (usoPrev.TryGetValue(n.Id, out ant) && cur >= ant) nuevo += cur - ant;
                    usoPrev[n.Id] = cur;
                }
                catch { }
            }
            if (nuevo <= 0) return;
            lock (cerrojoUso)
            {
                string d = Hoy(); long a;
                usoDias.TryGetValue(d, out a);
                usoDias[d] = a + nuevo;
            }
        }

        long UsoHoy() { lock (cerrojoUso) { long a; usoDias.TryGetValue(Hoy(), out a); return a; } }

        long UsoMes()
        {
            string mes = Hoy().Substring(0, 7);
            long s = 0;
            lock (cerrojoUso) foreach (KeyValuePair<string, long> p in usoDias) if (p.Key.StartsWith(mes)) s += p.Value;
            return s;
        }

        // Limite mensual elegido en Ajustes, en GB (0 = sin limite)
        double LimiteGB()
        {
            double g;
            string v = App.Ajuste("datos_limite_gb");
            return v != null && double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out g) && g > 0 ? g : 0;
        }

        static string BytesTexto(long b)
        {
            if (b >= 1073741824L) return (b / 1073741824.0).ToString("0.0", CultureInfo.CurrentCulture) + " GB";
            return (b / 1048576.0).ToString("0", CultureInfo.CurrentCulture) + " MB";
        }

        // Avisa una vez al pasar el 80 % y otra al pasar el 100 % del limite del mes
        void RevisarLimite()
        {
            double lim = LimiteGB();
            if (lim <= 0) return;
            double pct = UsoMes() * 100.0 / (lim * 1073741824.0);
            int nivel = pct >= 100 ? 100 : pct >= 80 ? 80 : 0;
            if (nivel == 0) return;
            string mes = Hoy().Substring(0, 7), ya = App.Ajuste("datos_alerta") ?? "";
            if (ya == mes + ":" + nivel || ya == mes + ":100") return;
            App.GuardarAjuste("datos_alerta", mes + ":" + nivel);
            Nivel n = nivel == 100 ? Nivel.Rojo : Nivel.Amarillo;
            if (!Avisos.Activo("red_datos", n)) return;
            string t = Semaforo.Marca(n) + "DATOS: " + Fecha(DateTime.Now) + T("   llevás " + (int)pct + " % de tu límite del mes (" + BytesTexto(UsoMes()) + " de " + Math.Round(lim, 2) + " GB, medidos por Pulso)", "   you are at " + (int)pct + " % of your monthly limit (" + BytesTexto(UsoMes()) + " of " + Math.Round(lim, 2) + " GB, measured by Pulso)");
            Log(t);
            Agregar(t, 1);
        }

        // ---------- Prueba de velocidad (boton) ----------
        void AbrirVeloc(Control desde)
        {
            Form dueno = desde.FindForm();
            using (VelocForm f = new VelocForm(Idioma == "en", App.Oscuro))
            {
                if (dueno != null) f.Icon = dueno.Icon;
                f.ShowDialog(dueno);
                if (f.Resultado != null) veloRes = f.Resultado;
            }
        }

        void AbrirDns(Control desde)
        {
            Form dueno = desde.FindForm();
            using (DnsForm f = new DnsForm(App, Idioma == "en"))
            {
                if (dueno != null) f.Icon = dueno.Icon;
                f.ShowDialog(dueno);
            }
        }

        string TextoVeloc()
        {
            ResVeloc r = veloRes;
            if (r == null) return T("Mide la velocidad máxima de tu conexión y desde dónde sale (consume datos de tu internet: pueden ser cientos de MB; no usa tu RAM ni tu disco). Solo lo ves vos: el resultado no se guarda.",
                "Measures the top speed of your connection and where it comes from (it uses your internet data: it can be hundreds of MB; it does not use your RAM or disk). Only you see it: the result is not saved.");
            if (r.Fallo) return (r.BajaLimitada || r.SubeLimitada) ? T("Los servidores de prueba no dejaron medir (no respondieron o hubo muchas pruebas seguidas). Probá en unos minutos.", "The test servers did not allow the test (they did not answer or there were too many tests in a row). Try again in a few minutes.") : T("No se pudo hacer la prueba: no hay conexión o algo la bloquea (firewall, VPN o proxy).", "The test could not run: there is no connection or something is blocking it (firewall, VPN or proxy).");
            string a = T("Última prueba (", "Last test (") + r.Cuando.ToString("HH:mm") + "):   ↓ " + T("bajada: ", "download: ") + (r.BajaLimitada ? T("sin medir (los servidores no respondieron o limitan pruebas seguidas)", "not measured (the servers did not answer or limit tests in a row)") : T("pico ", "peak ") + Dec(r.BajaPico) + " Mbps (" + T("promedio ", "average ") + Dec(r.BajaProm) + ")")
                + "   ↑ " + T("subida: ", "upload: ") + (r.SubeLimitada ? T("sin medir (los servidores no respondieron o limitan pruebas seguidas)", "not measured (the servers did not answer or limit tests in a row)") : T("pico ", "peak ") + Dec(r.SubePico) + " Mbps (" + T("promedio ", "average ") + Dec(r.SubeProm) + ")");
            List<string> lugar = new List<string>();
            foreach (string s in new string[] { r.Ciudad, r.Region, r.Pais }) if (!string.IsNullOrEmpty(s) && !lugar.Contains(s)) lugar.Add(s);
            string b = lugar.Count > 0 ? string.Join(", ", lugar.ToArray()) : T("no se pudo saber", "could not be found");
            b = T("Tu internet sale desde (aprox., por IP): ", "Your internet comes from (approx., by IP): ") + b;
            if (!string.IsNullOrEmpty(r.Proveedor)) b += "   ·   " + r.Proveedor;
            if (!string.IsNullOrEmpty(r.Ip)) b += "   ·   " + T("IP pública ", "public IP ") + r.Ip;
            return a + "\r\n" + b;
        }

        string TextoDatos(double lim, out Nivel nivel)
        {
            nivel = Nivel.Gris;
            if (!Activo) return "";
            long mes = UsoMes();
            string r = T("Datos usados (los mide Pulso mientras está abierto): hoy ", "Data used (measured by Pulso while it is open): today ") + BytesTexto(UsoHoy()) + T("   ·   este mes ", "   ·   this month ") + BytesTexto(mes);
            if (lim > 0)
            {
                double pct = mes * 100.0 / (lim * 1073741824.0);
                r += T(" de ", " of ") + Math.Round(lim, 2) + " GB (" + (int)pct + " %)";
                nivel = pct >= 100 ? Nivel.Rojo : pct >= 80 ? Nivel.Amarillo : Nivel.Gris;
            }
            else r += T("   ·   sin límite (se elige en Ajustes → Límite de datos del mes)", "   ·   no limit (choose one in Settings → Monthly data limit)");
            return r;
        }

        // ---------- Datos de la conexion (placa, IP, DNS, WiFi) ----------
        internal class Enlace { public string Tipo, Desc, Ip, Gw, Dns; public long Vel, Malos, Total; }
        internal class Wifi { public int Senal, Canal, Phy; public long RxKbps; }

        // La placa fisica que esta usando la PC: la que esta conectada y tiene puerta de enlace
        internal static Enlace LeerEnlace()
        {
            Enlace e = null;
            foreach (NetworkInterface n in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (n.OperationalStatus != OperationalStatus.Up || !EsFisica(n)) continue;
                Enlace x = new Enlace();
                x.Tipo = n.NetworkInterfaceType == NetworkInterfaceType.Wireless80211 ? "WiFi" : "Cable";
                x.Desc = n.Description;
                try { x.Vel = n.Speed; } catch { }
                try
                {
                    IPInterfaceProperties ip = n.GetIPProperties();
                    foreach (UnicastIPAddressInformation u in ip.UnicastAddresses)
                        if (u.Address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork) { x.Ip = u.Address.ToString(); break; }
                    foreach (GatewayIPAddressInformation g in ip.GatewayAddresses)
                        if (g.Address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork && g.Address.ToString() != "0.0.0.0") { x.Gw = g.Address.ToString(); break; }
                    List<string> d = new List<string>();
                    foreach (System.Net.IPAddress a in ip.DnsAddresses)
                        if (a.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork && d.Count < 2) d.Add(a.ToString());
                    x.Dns = string.Join(", ", d.ToArray());
                }
                catch { }
                try
                {
                    IPInterfaceStatistics st = n.GetIPStatistics();
                    x.Malos = st.IncomingPacketsDiscarded + st.IncomingPacketsWithErrors + st.OutgoingPacketsDiscarded + st.OutgoingPacketsWithErrors;
                    x.Total = st.UnicastPacketsReceived + st.UnicastPacketsSent;
                }
                catch { }
                if (x.Gw != null) return x;
                if (e == null) e = x;
            }
            return e;
        }

        // WiFi sin depender del idioma de Windows (netsh cambia los nombres segun el idioma): wlanapi.dll
        [DllImport("wlanapi.dll")] static extern int WlanOpenHandle(uint version, IntPtr reservado, out uint negociada, out IntPtr cliente);
        [DllImport("wlanapi.dll")] static extern int WlanCloseHandle(IntPtr cliente, IntPtr reservado);
        [DllImport("wlanapi.dll")] static extern int WlanEnumInterfaces(IntPtr cliente, IntPtr reservado, out IntPtr lista);
        [DllImport("wlanapi.dll")] static extern int WlanQueryInterface(IntPtr cliente, ref Guid placa, int opcode, IntPtr reservado, out int tam, out IntPtr datos, IntPtr tipo);
        [DllImport("wlanapi.dll")] static extern void WlanFreeMemory(IntPtr p);

        // Lee la conexion WiFi actual: senal 0-100, velocidad de enlace, tipo (Wi-Fi 5/6...) y canal. null si no hay WiFi conectado.
        // Las posiciones son las de WLAN_CONNECTION_ATTRIBUTES (lista: 8 bytes de cabecera + 532 por placa).
        internal static Wifi LeerWifi()
        {
            IntPtr h = IntPtr.Zero, lista = IntPtr.Zero;
            try
            {
                uint neg;
                if (WlanOpenHandle(2, IntPtr.Zero, out neg, out h) != 0) return null;
                if (WlanEnumInterfaces(h, IntPtr.Zero, out lista) != 0) return null;
                int n = Marshal.ReadInt32(lista, 0);
                for (int i = 0; i < n; i++)
                {
                    int off = 8 + i * 532;
                    if (Marshal.ReadInt32(lista, off + 528) != 1) continue;   // 1 = conectada
                    byte[] gb = new byte[16];
                    Marshal.Copy(new IntPtr(lista.ToInt64() + off), gb, 0, 16);
                    Guid g = new Guid(gb);
                    int tam; IntPtr d;
                    if (WlanQueryInterface(h, ref g, 7, IntPtr.Zero, out tam, out d, IntPtr.Zero) != 0) continue;
                    Wifi w = new Wifi();
                    try
                    {
                        if (tam < 588) continue;
                        w.Phy = Marshal.ReadInt32(d, 568);
                        w.Senal = Marshal.ReadInt32(d, 576);
                        w.RxKbps = (uint)Marshal.ReadInt32(d, 580);
                    }
                    finally { WlanFreeMemory(d); }
                    IntPtr c;
                    if (WlanQueryInterface(h, ref g, 8, IntPtr.Zero, out tam, out c, IntPtr.Zero) == 0)
                    {
                        try { if (tam >= 4) w.Canal = Marshal.ReadInt32(c, 0); } finally { WlanFreeMemory(c); }
                    }
                    return w;
                }
            }
            catch { }
            finally
            {
                if (lista != IntPtr.Zero) WlanFreeMemory(lista);
                if (h != IntPtr.Zero) WlanCloseHandle(h, IntPtr.Zero);
            }
            return null;
        }

        internal static string PhyTexto(int p)
        {
            switch (p)
            {
                case 4: return "802.11a";
                case 5: return "802.11b";
                case 6: return "802.11g";
                case 7: return "Wi-Fi 4";
                case 8: return "Wi-Fi 5";
                case 10: return "Wi-Fi 6";
                case 11: return "Wi-Fi 7";
            }
            return "";
        }

        string Dec(double v) { return v.ToString("0.0", Idioma == "en" ? CultureInfo.InvariantCulture : CultureInfo.CurrentCulture); }

        string TextoConexion(Enlace e, Wifi w)
        {
            if (!Activo) return "";
            if (e == null) return T("Conexión: no hay ninguna placa de red conectada", "Connection: no network adapter is connected");
            string r = T("Conexión: ", "Connection: ") + (e.Tipo == "WiFi" ? "Wi-Fi" : T("cable", "wired")) + "   ·   " + e.Desc;
            long vel = w != null && w.RxKbps > 0 ? w.RxKbps * 1000 : e.Vel;
            if (vel > 0) r += "   ·   " + T("enlace ", "link ") + VelTexto(vel);
            if (w != null)
            {
                r += "   ·   " + T("señal ", "signal ") + w.Senal + " %";
                string phy = PhyTexto(w.Phy);
                if (phy != "") r += "   ·   " + phy;
                if (w.Canal > 0) r += "   ·   " + T("canal ", "channel ") + w.Canal + (w.Canal <= 14 ? " (2.4 GHz)" : " (5/6 GHz)");
            }
            return r;
        }

        string TextoAhora(double baja, double sube)
        {
            if (!Activo) return "";
            string r = T("Ahora: ", "Now: ");
            r += baja >= 0 ? "↓ " + T("bajada ", "down ") + Dec(baja) + " Mbps   ↑ " + T("subida ", "up ") + Dec(sube) + " Mbps" : T("midiendo el tráfico...", "measuring traffic...");
            return r;
        }

        // Dice donde esta el problema comparando el router (tu red) con internet (afuera de tu casa)
        string Diagnostico(Enlace e, Wifi w, out Nivel nivel)
        {
            nivel = Nivel.Gris;
            if (!Activo) return "";
            if (Veloc.Ocupando) return T("Diagnóstico: hay una prueba de velocidad (el ping sube porque llena tu conexión: no es una falla).", "Diagnosis: a speed test is running or just ran (ping goes up because it fills your connection: it is not a failure).");
            bool router = rIni != null && routerProm >= 0;
            if (pingProm < 0 && pingAhora < 0)
            {
                if (perdidos == 0) return T("Diagnóstico: midiendo...", "Diagnosis: measuring...");
                nivel = Nivel.Rojo;
                if (rIni == null) return T("Diagnóstico: no hay internet y no se pudo probar el router.", "Diagnosis: no internet and the router could not be tested.");
                if (routerAhora >= 0) return T("Diagnóstico: el router responde pero no hay internet: el problema está del módem hacia afuera (tu proveedor).", "Diagnosis: the router answers but there is no internet: the problem is from the modem outward (your ISP).");
                return T("Diagnóstico: no responde ni el router: revisá el cable o el Wi-Fi, o reiniciá el router.", "Diagnosis: not even the router answers: check the cable or Wi-Fi, or restart the router.");
            }
            if (router && routerProm >= 30)
            {
                nivel = Nivel.Amarillo;
                return T("Diagnóstico: tu router tarda " + routerProm + " ms en responder: el problema está en tu red local (Wi-Fi, cable o el router), no en internet.", "Diagnosis: your router takes " + routerProm + " ms to answer: the problem is in your local network (Wi-Fi, cable or the router), not the internet.");
            }
            if (w != null && w.Senal < 35)
            {
                nivel = Nivel.Amarillo;
                return T("Diagnóstico: señal Wi-Fi baja (" + w.Senal + " %): acercate al router o usá cable.", "Diagnosis: weak Wi-Fi signal (" + w.Senal + " %): move closer to the router or use a cable.");
            }
            // Un solo ping perdido en 10 s no alcanza para culpar a nadie (la linea de latencia igual lo muestra)
            if (pingProm >= PingAmarillo || jitter >= JitterAmarillo || perdidos >= PerdidaRojo)
            {
                nivel = Nivel.Amarillo;
                if (router) return T("Diagnóstico: tu router responde bien (" + routerProm + " ms); la demora está afuera de tu casa. Si dura unos segundos es normal; si se mantiene, es tu proveedor.", "Diagnosis: your router answers fine (" + routerProm + " ms); the delay is outside your home. A few seconds is normal; if it stays, it is your ISP.");
                return T("Diagnóstico: internet tarda y no se pudo medir el router para saber dónde está el problema.", "Diagnosis: the internet is slow and the router could not be measured to tell where the problem is.");
            }
            if (e != null && e.Total >= 1000 && e.Malos * 100 >= e.Total)
            {
                nivel = Nivel.Amarillo;
                return T("Diagnóstico: la placa de red descartó o tuvo error en el " + (e.Malos * 100 / e.Total) + " % de los paquetes: revisá el cable, el driver o las interferencias del Wi-Fi.", "Diagnosis: the network adapter dropped or had errors on " + (e.Malos * 100 / e.Total) + " % of the packets: check the cable, the driver or Wi-Fi interference.");
            }
            nivel = Nivel.Verde;
            return T("Diagnóstico: todo en orden", "Diagnosis: all good") + (router ? T(" (router " + routerProm + " ms, internet " + pingProm + " ms).", " (router " + routerProm + " ms, internet " + pingProm + " ms).") : ".");
        }

        // ---------- Memoria del kernel y tiempo encendida (sin WMI) ----------
        [StructLayout(LayoutKind.Sequential)]
        struct PERF_INFO
        {
            public int cb;
            public IntPtr CommitTotal, CommitLimit, CommitPeak, PhysicalTotal, PhysicalAvailable, SystemCache, KernelTotal, KernelPaged, KernelNonpaged, PageSize;
            public int HandleCount, ProcessCount, ThreadCount;
        }
        [DllImport("psapi.dll")] static extern bool GetPerformanceInfo(out PERF_INFO pi, int size);
        [DllImport("kernel32.dll")] static extern ulong GetTickCount64();

        // Memoria del kernel que no se puede paginar (MB): si crece sin parar, algun driver pierde memoria
        static long PoolMB()
        {
            try
            {
                PERF_INFO pi;
                if (!GetPerformanceInfo(out pi, Marshal.SizeOf(typeof(PERF_INFO)))) return -1;
                return (long)Math.Round((double)pi.KernelNonpaged.ToInt64() * pi.PageSize.ToInt64() / 1048576);
            }
            catch { return -1; }
        }

        // ---------- Vuelta principal ----------
        void Vuelta()
        {
            try { Preparar(); }
            catch (Exception ex) { Log("Error: " + ex.Message); }
            while (!parar)
            {
                try { Paso(); }
                catch (Exception ex) { Log("Error: " + ex.Message); }
                if (Dormir(Espera)) break;
            }
        }

        void Preparar()
        {
            prev = Placas();
            cambioRed = false;
            rIni = Router(prev);
            for (int i = 0; i < 3 && !gwResponde; i++) if (PingRouter(rIni)) gwResponde = true;
            foreach (Placa x in prev) if (x.Arriba) Log(T("Placa: ", "Card: ") + x.Tipo + " " + x.Nombre + " (" + x.Desc + ") " + VelTexto(x.Vel));
            if (rIni != null)
            {
                if (gwResponde) Log("Router: " + rIni + T(" (responde)", " (answers)"));
                else Log("Router: " + rIni + T(" (no responde a ping, no se va a poder saber si falla el router)", " (does not answer ping, router failures cannot be detected)"));
            }
            foreach (string o in OpcionesScript()) Log(o);
            Log("");
            baseR = PingRouterProm(rIni);
            pool0 = PoolMB();
        }

        void Paso()
        {
            bool ok = HayInternet();
            // La lista de placas se relee si Windows aviso un cambio, si fallo el ping o cada 1 s
            List<Placa> ahora = prev;
            if (cambioRed || !ok || pasos % 4 == 0)
            {
                cambioRed = false;
                ahora = Placas();
                foreach (Placa x in ahora)
                {
                    Placa antes = null;
                    foreach (Placa y in prev) if (y.Id == x.Id) { antes = y; break; }
                    if (antes != null && antes.Arriba != x.Arriba)
                    {
                        Cambio c = new Cambio(); c.T = DateTime.Now; c.Nombre = x.Nombre; c.Tipo = x.Tipo; c.Arriba = x.Arriba; c.Vel = x.Vel;
                        hist.Add(c);
                        string e = T("se conectó", "connected");
                        if (x.Vel > 0) e += T(" a ", " at ") + VelTexto(x.Vel);
                        if (!x.Arriba) e = T("se desconectó", "disconnected");
                        Log(x.Tipo + " " + x.Nombre + " " + e);
                    }
                }
                if (hist.Count > 50) hist.RemoveRange(0, hist.Count - 50);
            }

            Latencia(ok);
            if (!ok)
            {
                fallos++;
                if (fallos == 1) { iniPosible = DateTime.Now; gwFallo = false; gwProbado = false; }
                if (fallos >= 2 && !enCorte) { enCorte = true; ini = iniPosible; }
                string r = Router(ahora);
                if (r == null) r = Router(prev);
                if (r == null) r = rIni;
                if (gwResponde && r != null)
                {
                    gwProbado = true;
                    if (!PingRouter(r)) gwFallo = true;
                }
            }
            else
            {
                if (enCorte)
                {
                    fin = DateTime.Now;
                    enCorte = false;
                    Reporte();
                }
                fallos = 0;
                // Lag: promedio de los ultimos 10 s comparado con lo mas bajo que se vio
                if (Veloc.Ocupando) mues.Clear(); else mues.Enqueue(rtt);   // la prueba de velocidad sube el ping: no es lag
                while (mues.Count > 40) mues.Dequeue();
                if (mues.Count >= 40)
                {
                    long s = 0;
                    foreach (int v in mues) s += v;
                    int prom = (int)Math.Round((double)s / mues.Count);
                    if (prom < baseP) baseP = prom;
                    double lim = Math.Max(60, Math.Max(baseP + 40, baseP * 2.5));
                    if (!enLag && prom > lim)
                    {
                        enLag = true;
                        lagIni = DateTime.Now;
                        ReporteLag(prom);
                    }
                    else if (enLag && prom < baseP + 20)
                    {
                        enLag = false;
                        double min = Math.Round((DateTime.Now - lagIni).TotalMinutes, 1);
                        string t = Fecha(DateTime.Now) + "  " + Semaforo.Marca(Nivel.Verde) + T("El ping volvió a la normalidad (" + prom + " ms) después de " + min + " min de lag.", "Ping is back to normal (" + prom + " ms) after " + min.ToString(CultureInfo.InvariantCulture) + " min of lag.");
                        if (Avisos.Activo("red_normal", Nivel.Verde)) { Log(t); Agregar(t, 0); }
                    }
                }
                // Cada ~30 s, si no hay lag, se actualiza el ping normal al router
                if (!enLag && pasos % 120 == 0 && pasos > 0 && rIni != null)
                {
                    int v = PingRouterProm(rIni);
                    if (v >= 0 && (baseR < 0 || v < baseR)) baseR = v;
                }
                if (!gwResponde)
                {
                    string r = Router(ahora);
                    if (r != null && PingRouter(r)) { gwResponde = true; rIni = r; }
                }
            }
            if (pasos % 4 == 2) PingRouterVivo();
            if (pasos % 4 == 0) SumarUso();
            if (pasos % 240 == 120) { GuardarUso(); RevisarLimite(); }   // cada ~60 s
            pasos++;
            prev = ahora;
        }

        // ---------- Latencia en vivo (el panel de arriba de la pestaña) ----------
        // Ping a internet (el mejor entre 1.1.1.1 y 8.8.8.8, cada 250 ms), su promedio y su variacion (jitter) de los ultimos
        // 10 s, y el ultimo ping al router. -1 = sin respuesta.
        volatile int pingAhora = -1, pingProm = -1, jitter = -1, perdidos;
        readonly Queue<int> lat = new Queue<int>();

        void Latencia(bool ok)
        {
            pingAhora = ok ? rtt : -1;
            lat.Enqueue(ok ? rtt : -1);
            while (lat.Count > 40) lat.Dequeue();
            long s = 0; int n = 0, malos = 0, ant = -1; long dif = 0; int nd = 0;
            foreach (int v in lat)
            {
                if (v < 0) { malos++; ant = -1; continue; }
                s += v; n++;
                if (ant >= 0) { dif += Math.Abs(v - ant); nd++; }
                ant = v;
            }
            pingProm = n > 0 ? (int)(s / n) : -1;
            jitter = nd > 0 ? (int)Math.Round((double)dif / nd) : -1;
            perdidos = lat.Count > 0 ? malos * 100 / lat.Count : 0;
        }

        // Semaforo del panel de latencia (pensado para jugar online): manda el peor de los tres
        const int PingAmarillo = 100, PingRojo = 200;     // ms, promedio de 10 s: desde ~100 ms se siente en juegos rapidos; desde 200 ms, en casi todo
        const int JitterAmarillo = 15, JitterRojo = 40;   // ms de variacion entre pings seguidos: con mas de 15 ms los juegos ya muestran saltos
        const int PerdidaRojo = 5;                        // %: sobre 40 pings, 1 perdido (2 %) es aviso; 2 o mas (5 %) ya se nota (teletransportes, cortes de voz)

        Nivel NivelLatencia()
        {
            if (!Activo) return Nivel.Gris;
            if (pingProm < 0) return perdidos > 0 ? Nivel.Rojo : Nivel.Gris;   // todo perdido = sin internet; nada medido = gris
            if (pingProm >= PingRojo || jitter >= JitterRojo || perdidos >= PerdidaRojo) return Nivel.Rojo;
            if (pingProm >= PingAmarillo || jitter >= JitterAmarillo || perdidos > 0) return Nivel.Amarillo;
            return Nivel.Verde;
        }

        string TextoLatencia()
        {
            if (!Activo) return T(ApagadoEs, ApagadoEn);
            if (pingProm < 0 && pingAhora < 0 && perdidos == 0) return T("Midiendo la latencia...", "Measuring latency...");
            string r = Semaforo.Marca(NivelLatencia()) + T("Ping a internet: ", "Ping to the internet: ") + (pingAhora >= 0 ? pingAhora + " ms" : T("sin respuesta", "no answer"))
                + T("   ·   promedio (10 s): ", "   ·   average (10 s): ") + (pingProm >= 0 ? pingProm + " ms" : "—")
                + T("   ·   variación (jitter): ", "   ·   jitter: ") + (jitter >= 0 ? jitter + " ms" : "—")
                + (perdidos > 0 ? T("   ·   paquetes perdidos: ", "   ·   packet loss: ") + perdidos + " %" : "");
            if (baseR >= 0) r += T("   ·   router: ", "   ·   router: ") + baseR + " ms";
            if (baseP < 9999) r += T("   ·   lo normal en esta PC: ", "   ·   normal on this PC: ") + (int)baseP + " ms";
            return r;
        }

        // Panel de datos de la pestana: la linea de latencia de arriba y, abajo, la conexion, el trafico en vivo y el diagnostico
        public override Control PanelExtra()
        {
            Label lat = PanelLatencia();
            float k = 1; try { k = lat.DeviceDpi / 96f; } catch { }
            Label l2 = Linea(k, false), l3 = Linea(k, false), ld = Linea(k, false), l4 = Linea(k, true);
            // Fila de la prueba de velocidad: el boton a la izquierda y el resultado (2 lineas) al lado
            Panel fv = new Panel(); fv.Dock = DockStyle.Top; fv.Height = (int)(60 * k);
            Label lv = new Label(); lv.Dock = DockStyle.Fill; lv.Font = new Font("Segoe UI", 9f);
            lv.Padding = new Padding((int)(8 * k), (int)(5 * k), (int)(12 * k), 0);
            FlowLayoutPanel fb = new FlowLayoutPanel(); fb.Dock = DockStyle.Left; fb.AutoSize = true; fb.WrapContents = false;
            fb.Padding = new Padding(0, (int)(3 * k), 0, 0);
            Button bv = MonitorSesion.Boton(fb, k);
            bv.Text = T("Probar velocidad", "Test speed");
            bv.Click += delegate { AbrirVeloc(bv); };
            Button bd = MonitorSesion.Boton(fb, k);   // muestra el DNS que estas usando y abre la ventana para medirlos
            bd.Text = "DNS";
            bool releerDns = true;
            bd.Click += delegate { AbrirDns(bd); releerDns = true; };
            fv.Controls.Add(lv); fv.Controls.Add(fb);   // el de la izquierda va ultimo
            Panel p = new Panel();
            p.Height = lat.Height + l2.Height + l3.Height + ld.Height + l4.Height + fv.Height;
            lat.Dock = DockStyle.Top;
            p.Controls.Add(fv); p.Controls.Add(l4); p.Controls.Add(ld); p.Controls.Add(l3); p.Controls.Add(l2); p.Controls.Add(lat);   // los que van arriba se agregan al reves
            Enlace en = null; Wifi wf = null;
            double lim = 0;
            int tick = 0;
            long rx0 = -1, ts0 = 0;
            double baja = -1, sube = 0;
            long tx0 = 0;
            System.Windows.Forms.Timer t = new System.Windows.Forms.Timer(); t.Interval = 1000;
            MethodInvoker poner = delegate
            {
                if (tick % 3 == 0) { en = LeerEnlace(); wf = en != null && en.Tipo == "WiFi" ? LeerWifi() : null; }
                if (tick % 10 == 0) lim = LimiteGB();
                if (releerDns || tick % 10 == 0) { bd.Text = "DNS: " + DnsRed.Nombre(DnsRed.Leer(null)); releerDns = false; }
                tick++;
                long rx, tx; Trafico(out rx, out tx);
                long ts = Stopwatch.GetTimestamp();
                if (rx0 >= 0 && ts > ts0)
                {
                    double s = (double)(ts - ts0) / Stopwatch.Frequency;
                    baja = Math.Max(0, (rx - rx0) * 8.0 / s / 1000000);
                    sube = Math.Max(0, (tx - tx0) * 8.0 / s / 1000000);
                }
                rx0 = rx; tx0 = tx; ts0 = ts;
                l2.Text = TextoConexion(en, wf);
                l3.Text = TextoAhora(baja, sube);
                Nivel nd, ndat;
                l4.Text = Diagnostico(en, wf, out nd);
                l4.ForeColor = nd == Nivel.Gris ? Color.Empty : Semaforo.Color(nd, App.Oscuro);
                ld.Text = TextoDatos(lim, out ndat);
                ld.ForeColor = ndat == Nivel.Gris ? Color.Empty : Semaforo.Color(ndat, App.Oscuro);
                lv.Text = TextoVeloc();
            };
            t.Tick += delegate { poner(); };
            poner();
            t.Start();
            p.Disposed += delegate { t.Stop(); t.Dispose(); };
            return p;
        }

        static Label Linea(float k, bool resaltada)
        {
            Label l = new Label();
            l.Dock = DockStyle.Top;
            l.Height = (int)(24 * k);
            l.Padding = new Padding((int)(12 * k), (int)(3 * k), (int)(12 * k), 0);
            l.AutoEllipsis = true;
            l.Font = new Font(resaltada ? "Segoe UI Semibold" : "Segoe UI", 9f);
            return l;
        }

        Label PanelLatencia()
        {
            Label l = new Label();
            float k = 1; try { k = l.DeviceDpi / 96f; } catch { }
            l.Height = (int)(30 * k);
            l.Padding = new Padding((int)(12 * k), (int)(6 * k), (int)(12 * k), 0);
            l.Font = new Font("Segoe UI Semibold", 9.5f);
            System.Windows.Forms.Timer t = new System.Windows.Forms.Timer(); t.Interval = 1000;
            MethodInvoker poner = delegate
            {
                l.Text = TextoLatencia();
                Nivel n = NivelLatencia();
                l.ForeColor = n == Nivel.Gris ? Color.Empty : Semaforo.Color(n, App.Oscuro);   // Empty: el color de texto del tema
            };
            t.Tick += delegate { poner(); };
            poner();
            t.Start();
            l.Disposed += delegate { t.Stop(); t.Dispose(); };
            return l;
        }

        // ---------- Reportes ----------
        void ReporteLag(int prom)
        {
            if (!Avisos.Activo("red_lag", Nivel.Amarillo)) return;
            List<string> L = new List<string>();
            L.Add(Semaforo.Marca(Nivel.Amarillo) + "LAG: " + Fecha(DateTime.Now) + T("   el ping subió a " + prom + " ms (lo normal en esta PC es " + (int)baseP + " ms)", "   ping went up to " + prom + " ms (normal on this PC is " + (int)baseP + " ms)"));
            L.Add("");
            long rx1, tx1, rx2, tx2;
            Trafico(out rx1, out tx1);
            if (Dormir(2000)) return;
            Trafico(out rx2, out tx2);
            double baja = Math.Round((rx2 - rx1) * 8.0 / 2 / 1000000, 1);
            double sube = Math.Round((tx2 - tx1) * 8.0 / 2 / 1000000, 1);
            List<Placa> placas = Placas();
            int pr = PingRouterProm(Router(placas));
            long pool = PoolMB();
            bool mucho = baja >= 20 || sube >= 3;
            List<string> sosp = new List<string>();
            foreach (Process p in Process.GetProcesses())
            {
                try { if (Sospechosos.IsMatch(p.ProcessName) && !sosp.Contains(p.ProcessName)) sosp.Add(p.ProcessName); } catch { }
                p.Dispose();
            }
            sosp.Sort(StringComparer.OrdinalIgnoreCase);
            CultureInfo ci = CultureInfo.InvariantCulture;
            string sBaja = Idioma == "en" ? baja.ToString(ci) : baja.ToString(), sSube = Idioma == "en" ? sube.ToString(ci) : sube.ToString();

            L.Add(T("QUÉ PASA:", "WHAT IS GOING ON:"));
            if (pool0 > 0 && pool > 0 && pool > pool0 * 2 && pool - pool0 > 300)
            {
                L.Add(T("  La memoria del kernel creció mucho (" + pool0 + " MB al abrir, ahora " + pool + " MB): algún driver pierde memoria.", "  Kernel memory grew a lot (" + pool0 + " MB at start, now " + pool + " MB): some driver is leaking memory."));
                L.Add(T("  Por eso se arregla al reiniciar. Casi siempre es el driver de red: hay que actualizarlo desde la página de la placa madre.", "  That is why a restart fixes it. It is almost always the network driver: update it from your motherboard page."));
            }
            if (pr >= 0 && baseR >= 0 && pr > baseR + 30)
            {
                L.Add(T("  El ping al router también subió (" + pr + " ms, normal " + baseR + " ms): el problema está entre la PC y el router.", "  Ping to the router went up too (" + pr + " ms, normal " + baseR + " ms): the problem is between the PC and the router."));
                if (mucho) L.Add(T("  La PC está usando mucho internet en este momento (ver abajo): eso llena la conexión y sube el ping.", "  The PC is using a lot of internet right now (see below): that fills the connection and raises ping."));
                else L.Add(T("  Si es WiFi: señal o interferencia. Si es cable: driver o placa de red.", "  On WiFi: signal or interference. On cable: driver or network card."));
            }
            else if (mucho)
            {
                L.Add(T("  La PC está bajando o subiendo mucho: eso llena la conexión y sube el ping (se llama bufferbloat).", "  The PC is downloading or uploading a lot: that fills the connection and raises ping (it is called bufferbloat)."));
                L.Add(T("  Cerrá o pausá lo que esté descargando o transmitiendo.", "  Close or pause whatever is downloading or streaming."));
            }
            else
            {
                L.Add(T("  El router responde bien y la PC no está usando mucho internet.", "  The router answers fine and the PC is not using much internet."));
                L.Add(T("  Si al reiniciar la PC se arregla, igual es algo de la PC (driver o una opción de red).", "  If restarting the PC fixes it, it is still something on the PC (driver or a network setting)."));
            }
            L.Add("");
            L.Add(T("PROBÁ ANTES DE REINICIAR:", "TRY BEFORE RESTARTING:"));
            L.Add(T("  Configuración > Red e Internet > Configuración de red avanzada > Deshabilitar la placa y volver a habilitarla.", "  Settings > Network & internet > Advanced network settings > Disable the adapter and enable it again."));
            L.Add(T("  Si con eso el ping vuelve a la normalidad, el culpable es el driver o una opción de la placa de red.", "  If ping goes back to normal after that, the culprit is the driver or a network card setting."));
            L.Add("");
            L.Add(T("DATOS:", "DATA:"));
            L.Add(T("  Internet usado ahora: baja " + sBaja + " Mbps, sube " + sSube + " Mbps", "  Internet in use now: down " + sBaja + " Mbps, up " + sSube + " Mbps"));
            if (pr >= 0) L.Add(T("  Ping al router: " + pr + " ms (normal " + baseR + " ms)", "  Ping to router: " + pr + " ms (normal " + baseR + " ms)"));
            else L.Add(T("  Ping al router: no responde", "  Ping to router: no answer"));
            if (pool > 0) L.Add(T("  Memoria del kernel (no paginada): " + pool + " MB (al abrir el monitor: " + pool0 + " MB)", "  Kernel memory (non-paged): " + pool + " MB (when the monitor started: " + pool0 + " MB)"));
            double hs = Math.Round(GetTickCount64() / 3600000.0, 1);
            L.Add(T("  Encendida hace: " + hs + " horas", "  Up for: " + hs.ToString(ci) + " hours"));
            foreach (Placa x in placas) if (x.Arriba && x.Vel > 0) L.Add(T("  Velocidad de ", "  Link speed of ") + x.Tipo + " " + x.Nombre + ": " + VelTexto(x.Vel));
            if (sosp.Count > 0) L.Add(T("  Programas abiertos que suelen usar mucho internet: ", "  Open programs that often use a lot of internet: ") + string.Join(", ", sosp.ToArray()));
            L.Add("");
            L.Add(T("OPCIONES DE RED DE BRIO EN ESTA PC:", "BRIO NETWORK OPTIONS ON THIS PC:"));
            foreach (string o in OpcionesScript()) L.Add("  " + o);

            foreach (string x in L) Log(x);
            Log("");
            Agregar(string.Join("\r\n", L.ToArray()).TrimEnd(), 1);
        }

        void Reporte()
        {
            if (!Avisos.Activo("red_corte", Nivel.Rojo)) return;
            double dur = Math.Round((fin - ini).TotalSeconds, 1);
            if (dur < 1) dur = 1;
            // Windows tarda un poco en anotar los eventos
            if (Dormir(2000)) return;

            List<Cambio> cambios = new List<Cambio>();
            List<Cambio> caidas = new List<Cambio>();
            foreach (Cambio c in hist)
            {
                if (c.T >= ini.AddSeconds(-5) && c.T <= fin.AddSeconds(2)) { cambios.Add(c); if (!c.Arriba) caidas.Add(c); }
            }
            string sDur = Idioma == "en" ? dur.ToString(CultureInfo.InvariantCulture) : dur.ToString();

            List<string> L = new List<string>();
            L.Add(Semaforo.Marca(Nivel.Rojo) + T("CORTE: ", "DROP: ") + Fecha(ini) + T("   (duró unos " + sDur + " s)", "   (lasted about " + sDur + " s)"));
            L.Add("");
            L.Add(T("QUÉ PASÓ:", "WHAT HAPPENED:"));
            if (caidas.Count > 0)
            {
                Cambio n = caidas[0];
                if (n.Tipo == "WiFi")
                {
                    L.Add(T("  El WiFi se desconectó (" + n.Nombre + ").", "  The WiFi disconnected (" + n.Nombre + ")."));
                    L.Add(T("  Suele ser señal débil, el router o el driver del WiFi.", "  It is usually weak signal, the router or the WiFi driver."));
                    L.Add(T("  Si aplicaste \"WiFi y cable a la vez\", probá restablecerlo.", "  If you applied \"WiFi and cable at the same time\", try resetting it."));
                }
                else
                {
                    L.Add(T("  La placa de red del cable perdió la conexión (" + n.Nombre + ").", "  The wired network card lost its link (" + n.Nombre + ")."));
                    L.Add(T("  Suele ser el driver, el ahorro de energía de la placa o el cable.", "  It is usually the driver, the card power saving or the cable."));
                    L.Add(T("  Actualizá el driver de red desde la página de tu placa madre (Buscar drivers de Brio).", "  Update the network driver from your motherboard page (Find drivers in Brio)."));
                    L.Add(T("  En placas de 2.5 Gbps (como las Realtek 2.5GbE) probá \"Limitar el cable a 1 Gbps\" y \"Desactivar el ahorro de energía de la red\".", "  On 2.5 Gbps cards (like Realtek 2.5GbE) try \"Limit the cable to 1 Gbps\" and \"Disable network power saving\"."));
                }
            }
            else if (gwProbado && gwFallo)
            {
                L.Add(T("  La placa siguió conectada, pero el router no respondió.", "  The card stayed connected, but the router did not answer."));
                L.Add(T("  El problema está entre la PC y el router: reiniciá el router y probá otro cable o puerto.", "  The problem is between the PC and the router: restart the router and try another cable or port."));
            }
            else if (gwProbado)
            {
                L.Add(T("  La PC y el router andaban bien: el corte vino del módem o del proveedor de internet.", "  The PC and the router were fine: the drop came from the modem or the internet provider."));
                L.Add(T("  No lo causa la PC ni el script. Si pasa seguido, hay que llamar al proveedor.", "  It is not caused by the PC or the script. If it happens often, call your provider."));
            }
            else L.Add(T("  La placa siguió conectada, pero no se pudo saber si el router respondía.", "  The card stayed connected, but it could not tell if the router was answering."));
            L.Add("");
            L.Add(T("CAMBIOS EN LAS PLACAS DE RED:", "NETWORK CARD CHANGES:"));
            if (cambios.Count > 0)
            {
                foreach (Cambio c in cambios)
                {
                    string e = T("se conectó", "connected");
                    if (c.Arriba && c.Vel > 0) e += T(" a ", " at ") + VelTexto(c.Vel);
                    if (!c.Arriba) e = T("SE DESCONECTÓ", "DISCONNECTED");
                    L.Add("  " + c.T.ToString("HH:mm:ss") + "  " + c.Tipo + " " + c.Nombre + " " + e);
                }
            }
            else L.Add(T("  Ninguno (las placas siguieron conectadas).", "  None (the cards stayed connected)."));
            L.Add("");
            L.Add(T("OPCIONES DE RED DE BRIO EN ESTA PC:", "BRIO NETWORK OPTIONS ON THIS PC:"));
            foreach (string o in OpcionesScript()) L.Add("  " + o);
            L.Add("");
            L.Add(T("EVENTOS DE WINDOWS (desde 1 minuto antes):", "WINDOWS EVENTS (from 1 minute before):"));
            List<EventRecord> ev = new List<EventRecord>();
            ev.AddRange(Eventos.Leer("System", ini.AddSeconds(-60), 30, false));
            ev.AddRange(Eventos.Leer("Microsoft-Windows-WLAN-AutoConfig/Operational", ini.AddSeconds(-60), 30, false));
            ev.Sort(delegate (EventRecord a, EventRecord b) { return Nullable.Compare(a.TimeCreated, b.TimeCreated); });
            int desde = Math.Max(0, ev.Count - 15);
            for (int i = 0; i < ev.Count; i++)
            {
                EventRecord e = ev[i];
                if (i >= desde)
                {
                    string[] lineas = Eventos.Lineas(e);
                    L.Add("  " + Eventos.Hora(e) + "  " + e.ProviderName + " (" + e.Id + "): " + Eventos.PrimeraLinea(e, 130));
                    foreach (string m in lineas) if (Regex.IsMatch(m, "Reason|Motivo")) { L.Add("            " + m); break; }
                }
                e.Dispose();
            }
            if (ev.Count == 0) L.Add(T("  Ninguno.", "  None."));

            foreach (string x in L) Log(x);
            Log("");
            Agregar(string.Join("\r\n", L.ToArray()).TrimEnd(), 1);
        }

        // ---------- Opciones de red de Brio puestas en esta PC (leidas del registro) ----------
        const string ClaseRed = @"SYSTEM\CurrentControlSet\Control\Class\{4d36e972-e325-11ce-bfc1-08002be10318}";
        static readonly string[] ClavesEee = { "*EEE", "EEE", "AdvancedEEE", "GreenEthernet", "EnableGreenEthernet", "PowerSavingMode" };
        static readonly Regex Rapida = new Regex(@"(?<![\d.])(2\.5|5|10)\s*Gbps", RegexOptions.IgnoreCase);
        static readonly Regex UnGiga = new Regex(@"(?<![\d.])(1(\.0)?\s*Gbps|1000\s*Mbps)", RegexOptions.IgnoreCase);

        static int Num(object v)
        {
            if (v is int) return (int)v;
            int n;
            if (v != null && int.TryParse(v.ToString(), out n)) return n;
            return -1;
        }

        List<string> OpcionesScript()
        {
            List<string> o = new List<string>();
            string ap = T("APLICADO", "APPLIED");
            try
            {
                using (RegistryKey k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Policies\Microsoft\Windows\WcmSvc\GroupPolicy"))
                {
                    if (k != null && Num(k.GetValue("fMinimizeConnections")) == 0) o.Add(T("\"WiFi y cable a la vez\": ", "\"WiFi and cable at the same time\": ") + ap);
                }
            }
            catch { }

            // Placas fisicas que no estan deshabilitadas (las deshabilitadas no aparecen en la lista)
            Dictionary<string, string> nombres = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (Placa p in Placas()) nombres[p.Id] = p.Nombre;
            try
            {
                using (RegistryKey cls = Registry.LocalMachine.OpenSubKey(ClaseRed))
                {
                    if (cls != null)
                    {
                        foreach (string sub in cls.GetSubKeyNames())
                        {
                            RegistryKey k = null;
                            try { k = cls.OpenSubKey(sub); } catch { }
                            if (k == null) continue;
                            using (k)
                            {
                                string id = k.GetValue("NetCfgInstanceId") as string;
                                string nom;
                                if (id == null || !nombres.TryGetValue(id, out nom)) continue;
                                List<string> apag = new List<string>();
                                foreach (string c in ClavesEee)
                                {
                                    object v = k.GetValue(c);
                                    if (v != null && v.ToString() == "0") apag.Add(c);
                                }
                                if (apag.Count > 0) o.Add(T("\"Desactivar el ahorro de energía de la red\": ", "\"Disable network power saving\": ") + ap + T(" en ", " on ") + nom + " (" + string.Join(", ", apag.ToArray()) + " = 0)");
                                // "Limitar el cable a 1 Gbps": placa de 2.5 Gbps o mas con Speed & Duplex fijo en 1 Gbps
                                object sd = k.GetValue("*SpeedDuplex");
                                if (sd != null)
                                {
                                    using (RegistryKey en = k.OpenSubKey(@"Ndi\params\*SpeedDuplex\enum"))
                                    {
                                        if (en != null)
                                        {
                                            bool rapida = false;
                                            foreach (string vn in en.GetValueNames()) if (Rapida.IsMatch(Convert.ToString(en.GetValue(vn)))) rapida = true;
                                            string actual = Convert.ToString(en.GetValue(sd.ToString()));
                                            if (rapida && actual != null && UnGiga.IsMatch(actual)) o.Add(T("\"Limitar el cable a 1 Gbps\": ", "\"Limit the cable to 1 Gbps\": ") + ap + T(" en ", " on ") + nom);
                                        }
                                    }
                                }
                            }
                        }
                    }
                }
            }
            catch { }

            try
            {
                using (RegistryKey ifs = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\Tcpip\Parameters\Interfaces"))
                {
                    bool nagle = false;
                    if (ifs != null)
                    {
                        foreach (string sub in ifs.GetSubKeyNames())
                        {
                            using (RegistryKey k = ifs.OpenSubKey(sub))
                            {
                                if (k != null && Num(k.GetValue("TCPNoDelay")) == 1) { nagle = true; break; }
                            }
                        }
                    }
                    if (nagle) o.Add(T("\"Desactivar el algoritmo de Nagle\": ", "\"Disable Nagle's algorithm\": ") + ap);
                }
            }
            catch { }
            if (o.Count == 0) o.Add(T("Ninguna opción de red del script está aplicada.", "None of the script network options are applied."));
            return o;
        }
    }
}
