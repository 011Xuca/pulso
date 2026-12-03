// DNS: dice cual estas usando, mide cuanto tarda en contestar cada uno (consultas DNS de verdad, por UDP, de sitios conocidos)
// y, solo si lo confirmas, lo cambia con netsh en la placa que sale a internet. Lo que habia antes queda anotado en los ajustes
// (dns_antes) para volver atras. Solo mide cuando se abre la ventana.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using Microsoft.Win32;

namespace Xuca
{
    internal class DnsOpcion
    {
        public string Nombre, NotaEs = "", NotaEn = "";
        public string[] V4, V6 = new string[0];
        public bool Filtra, Propio;             // Filtra = bloquea cosas (no se recomienda solo); Propio = el que ya tenias y no esta en la lista
        public volatile int Ms = -1;            // mediana en ms, -1 = no contesta
        public volatile bool Listo;
    }

    internal class DnsCfg
    {
        public string Id, Placa;
        public int Indice4, Indice6 = -1;
        public bool Cambiable;
        public List<string> V4 = new List<string>(), V6 = new List<string>();   // los que se usan ahora
        public string Fijo4 = "", Fijo6 = "";                                  // puestos a mano (vacio = automatico)
    }

    internal static class DnsRed
    {
        static readonly string[] Sitios = { "google.com", "youtube.com", "microsoft.com", "wikipedia.org", "steampowered.com" };

        public static List<DnsOpcion> Publicos()
        {
            List<DnsOpcion> l = new List<DnsOpcion>();
            l.Add(Nueva("Cloudflare", "1.1.1.1", "1.0.0.1", "2606:4700:4700::1111", "2606:4700:4700::1001", false, "", ""));
            l.Add(Nueva("Google", "8.8.8.8", "8.8.4.4", "2001:4860:4860::8888", "2001:4860:4860::8844", false, "", ""));
            l.Add(Nueva("OpenDNS", "208.67.222.222", "208.67.220.220", "2620:119:35::35", "2620:119:53::53", false, "", ""));
            l.Add(Nueva("Quad9", "9.9.9.9", "149.112.112.112", "2620:fe::fe", "2620:fe::9", true, "bloquea sitios maliciosos", "blocks malicious sites"));
            l.Add(Nueva("AdGuard", "94.140.14.14", "94.140.15.15", "2a10:50c0::ad1:ff", "2a10:50c0::ad2:ff", true, "bloquea publicidad", "blocks ads"));
            return l;
        }

        static DnsOpcion Nueva(string n, string a, string b, string c, string d, bool filtra, string es, string en)
        {
            DnsOpcion o = new DnsOpcion();
            o.Nombre = n; o.V4 = new string[] { a, b }; o.V6 = new string[] { c, d }; o.Filtra = filtra; o.NotaEs = es; o.NotaEn = en;
            return o;
        }

        // La placa por la que sale internet (o la de ese id) y sus DNS. null = no hay ninguna
        public static DnsCfg Leer(string id)
        {
            try
            {
                IPAddress local = null;
                if (id == null)
                    using (Socket s = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp))
                    {
                        s.Connect("1.1.1.1", 53);   // en UDP no manda nada: solo dice por que placa saldria
                        local = ((IPEndPoint)s.LocalEndPoint).Address;
                    }
                foreach (NetworkInterface n in NetworkInterface.GetAllNetworkInterfaces())
                {
                    IPInterfaceProperties p = n.GetIPProperties();
                    bool es = id != null && n.Id == id;
                    if (id == null) foreach (UnicastIPAddressInformation u in p.UnicastAddresses) if (u.Address.Equals(local)) es = true;
                    if (!es) continue;
                    DnsCfg c = new DnsCfg();
                    c.Id = n.Id; c.Placa = n.Name;
                    c.Indice4 = p.GetIPv4Properties().Index;
                    try { c.Indice6 = p.GetIPv6Properties().Index; } catch { }
                    NetworkInterfaceType t = n.NetworkInterfaceType;
                    c.Cambiable = t == NetworkInterfaceType.Ethernet || t == NetworkInterfaceType.Wireless80211 || t == NetworkInterfaceType.GigabitEthernet;
                    foreach (IPAddress a in p.DnsAddresses)
                    {
                        if (a.AddressFamily == AddressFamily.InterNetwork) c.V4.Add(a.ToString());
                        else if (!a.IsIPv6SiteLocal) c.V6.Add(a.ToString());   // los fec0:: son relleno de Windows, no un DNS de verdad
                    }
                    c.Fijo4 = Fijo("Tcpip", n.Id); c.Fijo6 = Fijo("Tcpip6", n.Id);
                    return c;
                }
            }
            catch { }
            return null;
        }

        static string Fijo(string pila, string id)
        {
            try
            {
                using (RegistryKey k = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\" + pila + @"\Parameters\Interfaces\" + id))
                    return k == null ? "" : Limpio(Convert.ToString(k.GetValue("NameServer")));
            }
            catch { return ""; }
        }

        // Solo direcciones IP validas, separadas por coma (va a parar a la linea de comandos de netsh)
        public static string Limpio(string lista)
        {
            List<string> l = new List<string>();
            foreach (string s in (lista ?? "").Split(new char[] { ',', ' ', ';' }, StringSplitOptions.RemoveEmptyEntries))
            {
                IPAddress a;
                if (IPAddress.TryParse(s, out a)) l.Add(a.ToString());
            }
            return string.Join(",", l.ToArray());
        }

        public static string Nombre(DnsCfg c)
        {
            if (c == null || c.V4.Count == 0) return "—";
            foreach (DnsOpcion o in Publicos()) if (Array.IndexOf(o.V4, c.V4[0]) >= 0) return o.Nombre;
            return c.V4[0];
        }

        // Mediana de 15 consultas (5 sitios conocidos, 3 vueltas). -1 si contesta menos de la mitad
        public static int Medir(string servidor)
        {
            List<double> v = new List<double>();
            try
            {
                IPAddress ip = IPAddress.Parse(servidor);
                using (Socket s = new Socket(ip.AddressFamily, SocketType.Dgram, ProtocolType.Udp))
                {
                    s.ReceiveTimeout = 1000;
                    s.Connect(ip, 53);
                    Random azar = new Random(Guid.NewGuid().GetHashCode());
                    byte[] resp = new byte[1500];
                    int fallos = 0;
                    for (int i = 0; i < Sitios.Length * 3 && fallos < 8; i++)
                    {
                        int id = azar.Next(65536);
                        byte[] q = Consulta(id, Sitios[i % Sitios.Length]);
                        Stopwatch sw = Stopwatch.StartNew();
                        try
                        {
                            s.Send(q);
                            while (sw.ElapsedMilliseconds < 1000)
                            {
                                int n = s.Receive(resp);
                                // la respuesta de ESTA consulta, sin error (una atrasada de la anterior no cuenta)
                                if (n >= 12 && resp[0] == (byte)(id >> 8) && resp[1] == (byte)id && (resp[2] & 0x80) != 0 && (resp[3] & 0x0F) == 0) { v.Add(sw.Elapsed.TotalMilliseconds); break; }
                            }
                        }
                        catch (SocketException) { fallos++; }
                    }
                }
            }
            catch { }
            if (v.Count < 8) return -1;
            v.Sort();
            return (int)Math.Round(v[v.Count / 2]);
        }

        static byte[] Consulta(int id, string sitio)
        {
            MemoryStream m = new MemoryStream();
            byte[] cab = { (byte)(id >> 8), (byte)id, 1, 0, 0, 1, 0, 0, 0, 0, 0, 0 };   // pide recursion, 1 pregunta
            m.Write(cab, 0, cab.Length);
            foreach (string parte in sitio.Split('.')) { byte[] b = Encoding.ASCII.GetBytes(parte); m.WriteByte((byte)b.Length); m.Write(b, 0, b.Length); }
            byte[] fin = { 0, 0, 1, 0, 1 };   // registro A, clase internet
            m.Write(fin, 0, fin.Length);
            return m.ToArray();
        }

        // Las ordenes de netsh para dejar esa lista (vacia = automatico) en una placa. pila = "ipv4" o "ipv6"
        internal static List<string> Ordenes(string pila, int indice, string lista)
        {
            List<string> l = new List<string>();
            string[] s = Limpio(lista).Split(new char[] { ',' }, StringSplitOptions.RemoveEmptyEntries);
            if (s.Length == 0) l.Add("interface " + pila + " set dnsservers name=" + indice + " source=dhcp");
            else
            {
                l.Add("interface " + pila + " set dnsservers name=" + indice + " source=static address=" + s[0] + " register=primary validate=no");
                for (int i = 1; i < s.Length; i++) l.Add("interface " + pila + " add dnsservers name=" + indice + " address=" + s[i] + " index=" + (i + 1) + " validate=no");
            }
            return l;
        }

        // v6 = null: IPv6 no se toca. true si Windows quedo con lo pedido
        public static bool Poner(DnsCfg c, string v4, string v6)
        {
            bool ok = true;
            foreach (string o in Ordenes("ipv4", c.Indice4, v4)) ok &= Correr("netsh.exe", o);
            if (v6 != null && c.Indice6 >= 0) foreach (string o in Ordenes("ipv6", c.Indice6, v6)) ok &= Correr("netsh.exe", o);
            Correr("ipconfig.exe", "/flushdns");
            DnsCfg d = Leer(c.Id);
            return ok && d != null && d.Fijo4 == Limpio(v4);
        }

        static bool Correr(string exe, string args)
        {
            try
            {
                ProcessStartInfo i = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, exe), args);
                i.UseShellExecute = false; i.CreateNoWindow = true;
                using (Process p = Process.Start(i)) return p.WaitForExit(15000) && p.ExitCode == 0;
            }
            catch { return false; }
        }
    }
}
