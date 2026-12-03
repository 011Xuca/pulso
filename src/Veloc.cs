// Prueba de velocidad rapida (solo cuando el usuario toca el boton): ping, baja y sube datos de speed.cloudflare.com (el servicio
// publico de pruebas de Cloudflare) y le pregunta a ipwho.is (o, si no responde, a ipapi.co) desde que ciudad y proveedor sale tu internet.
// Nada se guarda en disco ni se manda a ningun otro lado: el resultado solo se muestra en la ventana de la prueba.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Text.RegularExpressions;
using System.Threading;

namespace Xuca
{
    internal class ResVeloc
    {
        public double BajaPico, BajaProm, SubePico, SubeProm;   // Mbps; pico = el mejor segundo medido
        public int Ping = -1;                                    // ms (mediana de 5), -1 = sin dato
        public long Bytes;                                       // lo que gasto la prueba (bajada + subida)
        public string Ip, Ciudad, Region, Pais, Proveedor;
        public volatile bool Fallo, Listo;                       // Listo = termino (bien o mal); si se cancelo, queda en false
        public bool BajaLimitada, SubeLimitada;                  // ningun servidor dejo medir esa fase (429 o no respondieron)
        public string Servidor = "speed.cloudflare.com";         // de donde se midio la bajada
        public DateTime Cuando;
    }

    internal static class Veloc
    {
        const string Servidor = "https://speed.cloudflare.com";
        // Se prueban en orden: el primero que conteste sirve (algunos proveedores de internet bloquean alguno de ellos)
        static readonly string[] Ubicadores = { "https://ipwho.is/", "https://ipapi.co/json/" };
        internal const int SegBaja = 8, SegSube = 6;   // segundos de cada fase (la ventana los usa para el grafico)

        // Mientras la prueba llena la conexion el ping sube: la pestaña Red no lo tiene que tomar como falla (y 12 s mas, lo que
        // tarda en salir de su promedio)
        static int activas;
        static DateTime termino = DateTime.MinValue;
        internal static bool Ocupando { get { return activas > 0 || (DateTime.Now - termino).TotalSeconds < 12; } }

        // Limitado = el servidor contesto 429 (muchas pruebas seguidas desde la misma IP): se corta esa fase y se avisa, no se muestra un 0
        // Si el primero no deja bajar (limite o no responde), se prueba el siguiente: son archivos de prueba publicos en CDN
        static readonly string[] Bajadas = { Servidor + "/__down?bytes=50000000", "https://cachefly.cachefly.net/100mb.test", "https://proof.ovh.net/files/100Mb.dat" };

        // Url = lo que se baja en esa fase. SinDatos = no llego ni un byte y hubo 429 o varios errores seguidos: se corta y se sigue con el siguiente
        class Fase { public long Bytes; public volatile bool Fin, Limitado; public volatile int Errores; public string Url; public bool SinDatos { get { return Limitado || Errores >= 6; } } }

        static bool EsLimite(Exception e)
        {
            WebException w = e as WebException;
            HttpWebResponse h = w != null ? w.Response as HttpWebResponse : null;
            return h != null && (int)h.StatusCode == 429;
        }

        static HttpWebRequest Pedir(string url, string metodo, int ms)
        {
            HttpWebRequest r = (HttpWebRequest)WebRequest.Create(url);
            r.Method = metodo; r.UserAgent = "Pulso"; r.Timeout = ms; r.ReadWriteTimeout = ms;
            return r;
        }

        // Llena "r" a medida que mide (la ventana de la prueba lo va leyendo). fase: 0 = ping y ubicacion, 1 = bajada, 2 = subida;
        // mbps = velocidad del ultimo segundo. cancelar() se mira seguido: si da true, corta y deja r.Listo en false.
        public static void Medir(ResVeloc r, Action<int, double> avance, Func<bool> cancelar)
        {
            r.Cuando = DateTime.Now;
            Interlocked.Increment(ref activas);
            try
            {
                ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072;   // TLS 1.2
                if (ServicePointManager.DefaultConnectionLimit < 16) ServicePointManager.DefaultConnectionLimit = 16;
                avance(0, 0);
                r.Ping = PingMediano();
                if (cancelar()) return;
                Ubicar(r);
                if (cancelar()) return;
                double pico; long b; bool lim;
                avance(1, 0);
                foreach (string u in Bajadas)
                {
                    r.Servidor = new Uri(u).Host;
                    r.BajaProm = Correr(Bajar, 4, SegBaja, delegate (double v) { avance(1, v); }, cancelar, u, out pico, out b, out lim);
                    r.BajaPico = pico; r.Bytes += b; r.BajaLimitada = lim;
                    if (cancelar()) return;
                    if (!lim) break;   // este anduvo
                }
                avance(2, 0);
                r.SubeProm = Correr(Subir, 6, SegSube, delegate (double v) { avance(2, v); }, cancelar, Servidor + "/__up", out pico, out b, out lim);
                r.SubePico = pico; r.Bytes += b; r.SubeLimitada = lim;
                if (cancelar()) return;
                r.Fallo = r.BajaProm <= 0 && r.SubeProm <= 0;
                r.Listo = true;
            }
            catch { r.Fallo = true; r.Listo = true; }
            finally { termino = DateTime.Now; Interlocked.Decrement(ref activas); }
        }

        // Ping a 1.1.1.1 con la conexion en reposo (antes de bajar o subir nada): la mediana de 5
        static int PingMediano()
        {
            List<int> v = new List<int>();
            try
            {
                using (Ping p = new Ping())
                    for (int i = 0; i < 5; i++)
                    {
                        PingReply a = p.Send("1.1.1.1", 800);
                        if (a.Status == IPStatus.Success) v.Add((int)a.RoundtripTime);
                    }
            }
            catch { }
            if (v.Count == 0) return -1;
            v.Sort();
            return v[v.Count / 2];
        }

        static void Ubicar(ResVeloc r)
        {
            foreach (string url in Ubicadores)
            {
                try
                {
                    HttpWebRequest q = Pedir(url, "GET", 4000);
                    q.Accept = "application/json";
                    string j;
                    using (WebResponse w = q.GetResponse())
                    using (StreamReader sr = new StreamReader(w.GetResponseStream())) j = sr.ReadToEnd();
                    if (Regex.IsMatch(j, "\"success\"\\s*:\\s*false")) continue;
                    r.Ip = Campo(j, "ip"); r.Ciudad = Campo(j, "city"); r.Region = Campo(j, "region");
                    string org = Campo(j, "isp") ?? Campo(j, "org");
                    if (org != null) r.Proveedor = Regex.Replace(org, @"^AS\d+\s+", "");
                    string pais = Campo(j, "country_name") ?? Campo(j, "country");
                    if (pais != null && pais.Length == 2) { try { pais = new RegionInfo(pais).DisplayName; } catch { } }
                    r.Pais = pais;
                    if (r.Ciudad != null || r.Ip != null) return;
                }
                catch { }
            }
            // sin ubicacion la prueba de velocidad igual sirve
        }

        static string Campo(string json, string k)
        {
            Match m = Regex.Match(json, "\"" + k + "\"\\s*:\\s*\"([^\"]*)\"");
            return m.Success && m.Groups[1].Value != "" ? m.Groups[1].Value : null;
        }

        // Corre varios hilos durante "seg" segundos y mide cada 250 ms. Devuelve el promedio (Mbps) sin contar el arranque (los primeros
        // 1,5 s, cuando la conexion todavia esta subiendo la velocidad); pico = el mejor segundo seguido.
        static double Correr(ParameterizedThreadStart trabajo, int hilos, int seg, Action<double> avance, Func<bool> cancelar, string url, out double pico, out long bytes, out bool limitado)
        {
            Fase f = new Fase();
            f.Url = url;
            List<Thread> hs = new List<Thread>();
            for (int i = 0; i < hilos; i++)
            {
                Thread t = new Thread(trabajo); t.IsBackground = true; hs.Add(t); t.Start(f);
            }
            List<long> ts = new List<long>(), bs = new List<long>();
            System.Diagnostics.Stopwatch sw = System.Diagnostics.Stopwatch.StartNew();
            pico = 0;
            while (sw.ElapsedMilliseconds < seg * 1000 && !cancelar() && !(f.SinDatos && Interlocked.Read(ref f.Bytes) == 0))
            {
                Thread.Sleep(250);
                long ms = sw.ElapsedMilliseconds, b = Interlocked.Read(ref f.Bytes);
                ts.Add(ms); bs.Add(b);
                // Ventana de 1 s: el primer segundo no cuenta para el pico (la conexion todavia esta arrancando)
                int j = ts.Count - 1;
                while (j > 0 && ms - ts[j] < 1000) j--;
                if (ms >= 1500 && ms - ts[j] >= 1000)
                {
                    double v = (b - bs[j]) * 8.0 / ((ms - ts[j]) / 1000.0) / 1000000;
                    if (v > pico) pico = v;
                    avance(v);
                }
            }
            long total = Interlocked.Read(ref f.Bytes);
            double dur = sw.ElapsedMilliseconds / 1000.0;
            f.Fin = true;
            foreach (Thread t in hs) t.Join(3000);
            bytes = Interlocked.Read(ref f.Bytes);
            limitado = f.SinDatos && bytes == 0;
            int ar = ts.FindIndex(delegate (long x) { return x >= 1500; });
            if (ar >= 0 && dur - ts[ar] / 1000.0 >= 1 && total > bs[ar]) { total -= bs[ar]; dur -= ts[ar] / 1000.0; }
            return dur > 0 ? total * 8.0 / dur / 1000000 : 0;
        }

        static void Bajar(object o)
        {
            Fase f = (Fase)o;
            byte[] buf = new byte[65536];
            while (!f.Fin)
            {
                HttpWebRequest q = null;
                try
                {
                    q = Pedir(f.Url, "GET", 10000);
                    using (WebResponse w = q.GetResponse())
                    using (Stream s = w.GetResponseStream())
                    {
                        int n;
                        while (!f.Fin && (n = s.Read(buf, 0, buf.Length)) > 0) Interlocked.Add(ref f.Bytes, n);
                        q.Abort();   // cortar lo que falte, si no el cierre intenta leerlo todo
                    }
                }
                catch (Exception e)
                {
                    if (EsLimite(e)) { f.Limitado = true; return; }
                    f.Errores++;
                    if (!f.Fin) Thread.Sleep(300);
                }
            }
        }

        static void Subir(object o)
        {
            Fase f = (Fase)o;
            byte[] buf = new byte[65536];
            const int Largo = 25000000;   // grande y sin esperar el "100-continue": con pedidos chicos la subida mide a los saltos
            while (!f.Fin)
            {
                HttpWebRequest q = null;
                try
                {
                    q = Pedir(f.Url, "POST", 10000);
                    q.ServicePoint.Expect100Continue = false;
                    q.ContentType = "application/octet-stream";
                    q.AllowWriteStreamBuffering = false;
                    q.ContentLength = Largo;
                    using (Stream s = q.GetRequestStream())
                    {
                        long falta = Largo;
                        while (!f.Fin && falta > 0)
                        {
                            int n = (int)Math.Min(buf.Length, falta);
                            s.Write(buf, 0, n);
                            falta -= n;
                            Interlocked.Add(ref f.Bytes, n);
                        }
                        if (falta > 0) { q.Abort(); return; }
                    }
                    using (q.GetResponse()) { }
                }
                catch (Exception e)
                {
                    if (EsLimite(e)) { f.Limitado = true; return; }
                    f.Errores++;
                    if (!f.Fin) Thread.Sleep(300);
                }
            }
        }
    }
}
