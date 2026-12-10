using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using Microsoft.Win32.SafeHandles;

namespace Xuca
{
    // Bateria de los perifericos, de donde Windows la deja leer sin drivers ni programas del fabricante:
    //  - Bluetooth (clasico y LE): la misma que muestra Configuracion > Bluetooth (propiedad del dispositivo en PnP)
    //  - Mandos de Xbox inalambricos (XInput): Windows solo da el nivel aproximado (vacia/baja/media/llena)
    //  - Dispositivos HID que informan "Battery Strength" en su descripcion estandar (algunos receptores 2.4 GHz y mandos)
    //  - La bateria de la propia notebook
    //  - Mandos de PlayStation (DualShock 4 y DualSense), leyendo su propio reporte (ver Sony)
    // Los receptores con protocolo propio (Logitech Unifying/Bolt, Razer, etc.) no se pueden leer asi.
    public static class Baterias
    {
        public enum Tipo { Pc, Mouse, Teclado, Auriculares, Mando, Otro }

        public class Disp
        {
            public string Nombre, Via;
            public Tipo Clase;
            public int Pct;            // 0-100; -1 = conectado pero sin dato (Pista dice por que)
            public string Pista;
            public bool Aprox;         // XInput: 4 niveles nomas
            public bool Cargando;
        }

        public static List<Disp> Leer()
        {
            List<Disp> r = new List<Disp>();
            try { Notebook(r); } catch { }
            List<Disp> xi = new List<Disp>();
            try { XInput(xi); } catch { }
            try { Bluetooth(r, xi.Count > 0); } catch { }
            r.AddRange(xi);
            try { Sony(r); } catch { }
            try { Hid(r); } catch { }
            return r;
        }

        static string T(string es, string en) { return Modulo.T(es, en); }

        // ---------- Notebook ----------
        static void Notebook(List<Disp> r)
        {
            PowerStatus ps = SystemInformation.PowerStatus;
            if ((ps.BatteryChargeStatus & BatteryChargeStatus.NoSystemBattery) != 0 || ps.BatteryChargeStatus == BatteryChargeStatus.Unknown) return;
            if (ps.BatteryLifePercent < 0 || ps.BatteryLifePercent > 1) return;
            Disp d = new Disp();
            d.Nombre = T("Esta PC", "This PC"); d.Via = T("Batería interna", "Internal battery"); d.Clase = Tipo.Pc;
            d.Pct = (int)Math.Round(ps.BatteryLifePercent * 100);
            d.Cargando = ps.PowerLineStatus == PowerLineStatus.Online;
            r.Add(d);
        }

        // ---------- Mandos de Xbox ----------
        [StructLayout(LayoutKind.Sequential)] struct XBAT { public byte Tipo, Nivel; }
        [DllImport("xinput1_4.dll", EntryPoint = "XInputGetBatteryInformation")] static extern int XInputBateria(int usuario, byte disp, out XBAT b);

        static void XInput(List<Disp> r)
        {
            for (int i = 0; i < 4; i++)
            {
                XBAT b;
                if (XInputBateria(i, 0, out b) != 0) continue;   // 0 = conectado; 1167 = no hay mando en ese lugar
                if (b.Tipo == 0 || b.Tipo == 1) continue;        // desconectado o con cable (sin bateria que mostrar)
                Disp d = new Disp();
                d.Nombre = T("Mando Xbox", "Xbox controller") + (i > 0 ? " " + (i + 1) : "");
                d.Via = "Xbox Wireless"; d.Clase = Tipo.Mando; d.Aprox = true;
                d.Pct = b.Nivel == 0 ? 5 : b.Nivel == 1 ? 25 : b.Nivel == 2 ? 60 : 100;
                r.Add(d);
            }
        }

        // ---------- SetupAPI (Bluetooth y HID) ----------
        [StructLayout(LayoutKind.Sequential)] struct DEVINFO { public int cbSize; public Guid Clase; public int DevInst; public IntPtr Res; }
        [StructLayout(LayoutKind.Sequential)] struct IFDATA { public int cbSize; public Guid Clase; public int Flags; public IntPtr Res; }
        [StructLayout(LayoutKind.Sequential)] struct PROPKEY { public Guid Fmt; public int Pid; public PROPKEY(string g, int p) { Fmt = new Guid(g); Pid = p; } }

        [DllImport("setupapi.dll", CharSet = CharSet.Unicode, EntryPoint = "SetupDiGetClassDevsW")] static extern IntPtr GetClassDevs(IntPtr clase, string enumerador, IntPtr hwnd, int flags);
        [DllImport("setupapi.dll", CharSet = CharSet.Unicode, EntryPoint = "SetupDiGetClassDevsW")] static extern IntPtr GetClassDevs(ref Guid clase, string enumerador, IntPtr hwnd, int flags);
        [DllImport("setupapi.dll", EntryPoint = "SetupDiEnumDeviceInfo")] static extern bool EnumDevice(IntPtr set, int i, ref DEVINFO d);
        [DllImport("setupapi.dll", EntryPoint = "SetupDiEnumDeviceInterfaces")] static extern bool EnumInterfaz(IntPtr set, IntPtr d, ref Guid clase, int i, ref IFDATA f);
        [DllImport("setupapi.dll", CharSet = CharSet.Unicode, EntryPoint = "SetupDiGetDeviceInterfaceDetailW")] static extern bool DetalleInterfaz(IntPtr set, ref IFDATA f, IntPtr det, int tam, out int req, ref DEVINFO d);
        [DllImport("setupapi.dll", CharSet = CharSet.Unicode, EntryPoint = "SetupDiGetDeviceInstanceIdW")] static extern bool InstanciaId(IntPtr set, ref DEVINFO d, StringBuilder id, int tam, out int req);
        [DllImport("setupapi.dll", EntryPoint = "SetupDiGetDevicePropertyW")] static extern bool Propiedad(IntPtr set, ref DEVINFO d, ref PROPKEY k, out int tipo, byte[] buf, int tam, out int req, int flags);
        [DllImport("setupapi.dll", EntryPoint = "SetupDiDestroyDeviceInfoList")] static extern bool Destruir(IntPtr set);
        const int PRESENTES = 0x2, TODAS = 0x4, INTERFAZ = 0x10;

        static PROPKEY kBateria = new PROPKEY("104EA319-6EE2-4701-BD47-8DDBF425BBE5", 2);
        static PROPKEY kNombre = new PROPKEY("a45c254e-df1c-4efd-8020-67d146a850e0", 14);
        static PROPKEY kDesc = new PROPKEY("a45c254e-df1c-4efd-8020-67d146a850e0", 2);
        static PROPKEY kContenedor = new PROPKEY("8c7ed206-3f8a-4827-b3ab-ae9e1faefc6c", 2);
        static PROPKEY kConectado = new PROPKEY("83DA6326-97A6-4088-9453-A1923F573B29", 15);
        static PROPKEY kClaseBt = new PROPKEY("2bd67d8b-8beb-48d5-87e0-6cda3428040a", 10);

        static byte[] Prop(IntPtr set, ref DEVINFO d, PROPKEY k, out int tipo)
        {
            byte[] b = new byte[512]; int req;
            if (!Propiedad(set, ref d, ref k, out tipo, b, b.Length, out req, 0)) return null;
            Array.Resize(ref b, Math.Min(req, b.Length));
            return b;
        }
        static string PropTexto(IntPtr set, ref DEVINFO d, PROPKEY k)
        {
            int t; byte[] b = Prop(set, ref d, k, out t);
            return b != null && t == 0x12 ? Encoding.Unicode.GetString(b).TrimEnd('\0') : null;
        }

        static readonly Regex SufijoBt = new Regex(@"\s+(Hands-Free( AG)?( Audio)?|Avrcp Transport|Stereo|A2DP SNK|Headset|LE)$", RegexOptions.IgnoreCase);

        class Grupo { public string Nombre; public bool DeDispositivo; public int Pct = -1; public bool Apagado; public int ClaseBt = -1; }

        static void Bluetooth(List<Disp> r, bool hayXInput)
        {
            Dictionary<string, Grupo> g = new Dictionary<string, Grupo>();
            foreach (string en in new string[] { "BTHENUM", "BTHLE", "BTHLEDEVICE" })
            {
                IntPtr set = GetClassDevs(IntPtr.Zero, en, IntPtr.Zero, PRESENTES | TODAS);
                if (set == IntPtr.Zero || set == new IntPtr(-1)) continue;
                try
                {
                    DEVINFO d = new DEVINFO(); d.cbSize = Marshal.SizeOf(typeof(DEVINFO));
                    for (int i = 0; EnumDevice(set, i, ref d); i++)
                    {
                        int t;
                        byte[] cont = Prop(set, ref d, kContenedor, out t);
                        if (cont == null || cont.Length < 16) continue;
                        string clave = new Guid(cont.Length == 16 ? cont : Recortar(cont, 16)).ToString();
                        Grupo x;
                        if (!g.TryGetValue(clave, out x)) { x = new Grupo(); g[clave] = x; }

                        byte[] bat = Prop(set, ref d, kBateria, out t);
                        if (bat != null && bat.Length >= 1) { int p = bat[0]; if (p >= 0 && p <= 100) x.Pct = Math.Max(x.Pct, p); }
                        byte[] con = Prop(set, ref d, kConectado, out t);
                        if (con != null && t == 0x11 && con.Length >= 1 && con[0] == 0) x.Apagado = true;
                        byte[] cod = Prop(set, ref d, kClaseBt, out t);
                        if (cod != null && t == 0x7 && cod.Length >= 4) x.ClaseBt = BitConverter.ToInt32(cod, 0);

                        StringBuilder sb = new StringBuilder(512); int req;
                        string id = InstanciaId(set, ref d, sb, sb.Capacity, out req) ? sb.ToString() : "";
                        bool esDisp = id.StartsWith("BTHENUM\\DEV_", StringComparison.OrdinalIgnoreCase) || id.StartsWith("BTHLE\\DEV_", StringComparison.OrdinalIgnoreCase);
                        string nom = PropTexto(set, ref d, kNombre) ?? PropTexto(set, ref d, kDesc);
                        if (string.IsNullOrEmpty(nom)) continue;
                        nom = SufijoBt.Replace(nom.Trim(), "");
                        // El nombre del nodo del dispositivo gana; si no, el mas corto de sus servicios
                        if (x.Nombre == null || (esDisp && !x.DeDispositivo) || (esDisp == x.DeDispositivo && nom.Length < x.Nombre.Length)) { x.Nombre = nom; x.DeDispositivo = esDisp; }
                    }
                }
                finally { Destruir(set); }
            }
            foreach (Grupo x in g.Values)
            {
                if (x.Pct < 0 || x.Apagado || x.Nombre == null) continue;
                Disp d = new Disp();
                d.Nombre = x.Nombre; d.Via = "Bluetooth"; d.Pct = x.Pct;
                d.Clase = x.ClaseBt >= 0 ? PorClaseBt(x.ClaseBt) : Tipo.Otro;
                if (d.Clase == Tipo.Otro) d.Clase = PorNombre(x.Nombre);
                if (hayXInput && d.Clase == Tipo.Mando && x.Nombre.IndexOf("xbox", StringComparison.OrdinalIgnoreCase) >= 0) continue;   // ya sale por XInput
                r.Add(d);
            }
        }

        static byte[] Recortar(byte[] b, int n) { byte[] c = new byte[n]; Array.Copy(b, c, n); return c; }

        // Clase de dispositivo Bluetooth: clase mayor 4 = audio, 5 = periferico (teclado / mouse), 2 de las menores
        static Tipo PorClaseBt(int cod)
        {
            int mayor = (cod >> 8) & 0x1F, menor = (cod >> 2) & 0x3F;
            if (mayor == 4) return Tipo.Auriculares;
            if (mayor == 5)
            {
                int kp = (menor >> 4) & 3;
                if (kp == 1) return Tipo.Teclado;
                if (kp == 2 || kp == 3) return Tipo.Mouse;
                int sub = menor & 0xF;
                if (sub == 1 || sub == 2) return Tipo.Mando;
            }
            return Tipo.Otro;
        }

        static Tipo PorNombre(string n)
        {
            string s = n.ToLowerInvariant();
            if (Regex.IsMatch(s, "controller|gamepad|xbox|dualsense|dualshock|joy-?con|mando")) return Tipo.Mando;
            if (Regex.IsMatch(s, "mouse|mx master|mx anywhere|rat[oó]n|trackball|trackpad")) return Tipo.Mouse;
            if (Regex.IsMatch(s, "keyboard|teclado|keys|mx keys|k380")) return Tipo.Teclado;
            if (Regex.IsMatch(s, "head|buds|airpods|ear|auricular|wh-|wf-|jbl|bose|beats|sony|soundcore|speaker|parlante")) return Tipo.Auriculares;
            return Tipo.Otro;
        }

        // ---------- Mandos de PlayStation ----------
        // Por cable mandan la bateria en cada reporte. Por Bluetooth arrancan en un modo corto (botones y palancas nomas) y
        // pasan al largo, con bateria, recien cuando alguien les pide el reporte de caracteristicas 0x02 (DS4) o 0x05 (DualSense),
        // como hacen Steam y DS4Windows. Ese cambio dura hasta que se apaga el mando y algunos juegos que lo leen "a la Windows"
        // dejan de verlo: por eso Pulso solo lo pide con la opcion de Ajustes prendida (SonyBt). Si ya esta en modo largo, lo lee igual.
        public static volatile bool SonyBt;

        static void Sony(List<Disp> r)
        {
            Guid hg; HidD_GetHidGuid(out hg);
            IntPtr set = GetClassDevs(ref hg, null, IntPtr.Zero, PRESENTES | INTERFAZ);
            if (set == IntPtr.Zero || set == new IntPtr(-1)) return;
            try
            {
                IFDATA f = new IFDATA(); f.cbSize = Marshal.SizeOf(typeof(IFDATA));
                for (int i = 0; EnumInterfaz(set, IntPtr.Zero, ref hg, i, ref f); i++)
                {
                    string ruta = RutaInterfaz(set, ref f);
                    if (ruta == null) continue;
                    Match m = Regex.Match(ruta, @"vid&?[0-9a-f]{0,4}054c_pid&([0-9a-f]{4})", RegexOptions.IgnoreCase);
                    if (!m.Success) m = Regex.Match(ruta, @"vid_054c&pid_([0-9a-f]{4})", RegexOptions.IgnoreCase);
                    if (!m.Success) continue;
                    string pid = m.Groups[1].Value.ToLowerInvariant();
                    bool ds4 = pid == "05c4" || pid == "09cc" || pid == "0ba0";
                    bool ds5 = pid == "0ce6" || pid == "0df2";
                    if (!ds4 && !ds5) continue;
                    Disp d = LeerSony(ruta, ds5, ruta.IndexOf("{00001124-", StringComparison.OrdinalIgnoreCase) >= 0);
                    if (d != null) r.Add(d);
                }
            }
            finally { Destruir(set); }
        }

        static Disp LeerSony(string ruta, bool ds5, bool bt)
        {
            SafeFileHandle h = CreateFile(ruta, 0xC0000000, 3, IntPtr.Zero, 3, 0x40000000, IntPtr.Zero);   // con FILE_FLAG_OVERLAPPED: lectura con tiempo maximo
            if (h.IsInvalid) { h.Dispose(); return null; }
            Disp d = new Disp();
            d.Nombre = ds5 ? "DualSense" : T("Mando de PS4", "PS4 controller");
            d.Via = bt ? "Bluetooth" : "USB";
            d.Clase = Tipo.Mando;
            d.Pct = -1;
            IntPtr pp;
            int largoEnt = 64, largoCar = 64;
            if (HidD_GetPreparsedData(h, out pp))
            {
                byte[] caps = new byte[64];
                if (HidP_GetCaps(pp, caps) == HIDP_OK) { largoEnt = BitConverter.ToUInt16(caps, 4); largoCar = BitConverter.ToUInt16(caps, 8); }
                HidD_FreePreparsedData(pp);
            }
            using (FileStream fs = new FileStream(h, FileAccess.ReadWrite, Math.Max(64, largoEnt), true))
            {
                bool pedido = false;
                for (int k = 0; k < 16; k++)
                {
                    byte[] rep = new byte[Math.Max(64, largoEnt)];
                    IAsyncResult a = fs.BeginRead(rep, 0, largoEnt, null, null);
                    if (!a.AsyncWaitHandle.WaitOne(400)) break;   // al cerrarse el FileStream se cancela la lectura pendiente
                    int n = fs.EndRead(a);
                    if (Interpretar(rep, n, ds5, bt, d)) return d;
                    // Por Bluetooth y en modo corto: con la opcion prendida se le pide el reporte que lo pasa al modo largo
                    if (bt && !pedido && SonyBt && rep[0] == 0x01)
                    {
                        pedido = true;
                        byte[] fr = new byte[Math.Max(64, largoCar)];
                        fr[0] = (byte)(ds5 ? 0x05 : 0x02);
                        HidD_GetFeature(h, fr, largoCar);
                    }
                    else if (bt && !SonyBt && k >= 2) break;   // sigue corto y no se puede cambiar: no tiene sentido esperar
                }
            }
            if (bt && !SonyBt) d.Pista = T("Prendé la opción en Ajustes", "Turn on the option in Settings");
            else d.Pista = T("No mandó el dato de batería", "It didn't send the battery data");
            return d;
        }

        // DS4: USB reporte 0x01, byte 30; Bluetooth reporte 0x11, byte 32. Nivel 0-8 a bateria, 0-11 con cable (bit 4).
        // DualSense: USB 0x01, byte 53; Bluetooth 0x31, byte 54. Nivel 0-10 y estado arriba (1 = cargando, 2 = llena).
        static bool Interpretar(byte[] r, int n, bool ds5, bool bt, Disp d)
        {
            int pos;
            if (!ds5) pos = bt ? (r[0] == 0x11 ? 32 : -1) : (r[0] == 0x01 ? 30 : -1);
            else pos = bt ? (r[0] == 0x31 ? 54 : -1) : (r[0] == 0x01 ? 53 : -1);
            if (pos < 0 || n <= pos) return false;
            int b = r[pos], nivel = b & 0x0F;
            if (!ds5)
            {
                bool cable = (b & 0x10) != 0;
                d.Pct = Math.Min(100, nivel * 100 / (cable ? 11 : 8));
                d.Cargando = cable && nivel < 11;
            }
            else
            {
                int estado = b >> 4;
                d.Pct = estado == 2 ? 100 : Math.Min(100, nivel * 10 + 5);
                d.Cargando = estado == 1;
            }
            return true;
        }

        // ---------- HID estandar: "Battery Strength" (Generic Device Controls) o el Battery System de los UPS ----------
        [DllImport("hid.dll")] static extern void HidD_GetHidGuid(out Guid g);
        [DllImport("hid.dll")] static extern bool HidD_GetPreparsedData(SafeFileHandle h, out IntPtr pp);
        [DllImport("hid.dll")] static extern bool HidD_FreePreparsedData(IntPtr pp);
        [DllImport("hid.dll")] static extern int HidP_GetCaps(IntPtr pp, byte[] caps);
        [DllImport("hid.dll")] static extern int HidP_GetValueCaps(int tipo, byte[] caps, ref short n, IntPtr pp);
        [DllImport("hid.dll")] static extern int HidP_GetUsageValue(int tipo, short pagina, short coleccion, short uso, out int valor, IntPtr pp, byte[] rep, int tam);
        [DllImport("hid.dll")] static extern bool HidD_GetInputReport(SafeFileHandle h, byte[] rep, int tam);
        [DllImport("hid.dll")] static extern bool HidD_GetFeature(SafeFileHandle h, byte[] rep, int tam);
        [DllImport("hid.dll", CharSet = CharSet.Unicode)] static extern bool HidD_GetProductString(SafeFileHandle h, StringBuilder s, int tam);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern SafeFileHandle CreateFile(string f, uint acceso, int comp, IntPtr seg, int crear, int flags, IntPtr plantilla);
        const int HIDP_OK = 0x110000;

        static void Hid(List<Disp> r)
        {
            Guid hg; HidD_GetHidGuid(out hg);
            IntPtr set = GetClassDevs(ref hg, null, IntPtr.Zero, PRESENTES | INTERFAZ);
            if (set == IntPtr.Zero || set == new IntPtr(-1)) return;
            HashSet<string> vistos = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                IFDATA f = new IFDATA(); f.cbSize = Marshal.SizeOf(typeof(IFDATA));
                for (int i = 0; EnumInterfaz(set, IntPtr.Zero, ref hg, i, ref f); i++)
                {
                    string ruta = RutaInterfaz(set, ref f);
                    if (ruta == null) continue;
                    // Los de Bluetooth ya salen arriba con la bateria que lee Windows
                    if (ruta.IndexOf("{00001124-", StringComparison.OrdinalIgnoreCase) >= 0 || ruta.IndexOf("bthledevice", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                    if (ruta.IndexOf("vid_054c", StringComparison.OrdinalIgnoreCase) >= 0) continue;   // PlayStation: ver Sony
                    Disp d = LeerHid(ruta);
                    if (d == null) continue;
                    Match m = Regex.Match(ruta, "vid_([0-9a-f]{4})&pid_([0-9a-f]{4})", RegexOptions.IgnoreCase);
                    string clave = m.Success ? m.Value : d.Nombre;
                    if (vistos.Add(clave)) r.Add(d);
                }
            }
            finally { Destruir(set); }
        }

        static string RutaInterfaz(IntPtr set, ref IFDATA f)
        {
            DEVINFO d = new DEVINFO(); d.cbSize = Marshal.SizeOf(typeof(DEVINFO));
            int req;
            DetalleInterfaz(set, ref f, IntPtr.Zero, 0, out req, ref d);
            if (req <= 0) return null;
            IntPtr buf = Marshal.AllocHGlobal(req);
            try
            {
                Marshal.WriteInt32(buf, IntPtr.Size == 8 ? 8 : 6);   // cbSize de SP_DEVICE_INTERFACE_DETAIL_DATA_W
                if (!DetalleInterfaz(set, ref f, buf, req, out req, ref d)) return null;
                return Marshal.PtrToStringUni(new IntPtr(buf.ToInt64() + 4));
            }
            finally { Marshal.FreeHGlobal(buf); }
        }

        // Busca el valor de bateria en los reportes de entrada (0) y de caracteristicas (2) de la coleccion
        static Disp LeerHid(string ruta)
        {
            using (SafeFileHandle h0 = CreateFile(ruta, 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero))
            {
                if (h0.IsInvalid) return null;
                IntPtr pp;
                if (!HidD_GetPreparsedData(h0, out pp)) return null;
                try
                {
                    byte[] caps = new byte[64];
                    if (HidP_GetCaps(pp, caps) != HIDP_OK) return null;
                    int largoEnt = BitConverter.ToUInt16(caps, 4), largoCar = BitConverter.ToUInt16(caps, 8);
                    int nEnt = BitConverter.ToUInt16(caps, 48), nCar = BitConverter.ToUInt16(caps, 60);   // NumberInputValueCaps, NumberFeatureValueCaps
                    foreach (int tipo in new int[] { 2, 0 })
                    {
                        int n = tipo == 0 ? nEnt : nCar, largo = tipo == 0 ? largoEnt : largoCar;
                        if (n <= 0 || largo <= 0) continue;
                        short cant = (short)n;
                        byte[] vc = new byte[72 * n];
                        if (HidP_GetValueCaps(tipo, vc, ref cant, pp) != HIDP_OK) continue;
                        for (int k = 0; k < cant; k++)
                        {
                            int o = k * 72;
                            int pag = BitConverter.ToUInt16(vc, o), uso = BitConverter.ToUInt16(vc, o + 56);
                            bool esBat = (pag == 0x06 && uso == 0x20) || (pag == 0x85 && (uso == 0x64 || uso == 0x65 || uso == 0x66));
                            if (!esBat) continue;
                            int id = vc[o + 2], col = BitConverter.ToUInt16(vc, o + 6);
                            int min = BitConverter.ToInt32(vc, o + 40), max = BitConverter.ToInt32(vc, o + 44);
                            int val;
                            if (!LeerValor(ruta, h0, tipo, id, largo, pag, col, uso, pp, out val)) continue;
                            if (max <= min) { min = 0; max = 100; }
                            int pct = (int)Math.Round((val - min) * 100.0 / (max - min));
                            if (pct < 0 || pct > 100) continue;
                            Disp d = new Disp();
                            StringBuilder sb = new StringBuilder(128);
                            d.Nombre = HidD_GetProductString(h0, sb, 256) && sb.Length > 0 ? sb.ToString().Trim() : T("Dispositivo USB", "USB device");
                            d.Via = pag == 0x85 ? "UPS" : T("Inalámbrico", "Wireless");
                            d.Clase = PorNombre(d.Nombre);
                            d.Pct = pct;
                            return d;
                        }
                    }
                }
                finally { HidD_FreePreparsedData(pp); }
            }
            return null;
        }

        static bool LeerValor(string ruta, SafeFileHandle h0, int tipo, int id, int largo, int pag, int col, int uso, IntPtr pp, out int val)
        {
            val = 0;
            byte[] rep = new byte[largo];
            rep[0] = (byte)id;
            // Primero con lectura/escritura (hace falta para pedir reportes); los teclados y mouse los tiene Windows en exclusiva
            using (SafeFileHandle h = CreateFile(ruta, 0xC0000000, 3, IntPtr.Zero, 3, 0, IntPtr.Zero))
            {
                SafeFileHandle u = h.IsInvalid ? h0 : h;
                bool ok = tipo == 0 ? HidD_GetInputReport(u, rep, largo) : HidD_GetFeature(u, rep, largo);
                if (!ok) return false;
            }
            return HidP_GetUsageValue(tipo, (short)pag, (short)col, (short)uso, out val, pp, rep, largo) == HIDP_OK;
        }
    }
}
