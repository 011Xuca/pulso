// Prueba de velocidad rapida (solo cuando el usuario toca el boton): baja y sube datos de speed.cloudflare.com (el servicio publico
// de pruebas de Cloudflare) y le pregunta a ipinfo.io desde que ciudad y proveedor sale tu internet.
// Nada se guarda en disco ni se manda a ningun otro lado: el resultado solo se muestra en la pestana Red.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Text.RegularExpressions;
using System.Threading;

namespace Xuca
{
    internal class ResVeloc
    {
        public double BajaPico, BajaProm, SubePico, SubeProm;   // Mbps; pico = el mejor segundo medido
        public long Bytes;                                       // lo que gasto la prueba (bajada + subida)
        public string Ip, Ciudad, Region, Pais, Proveedor;
        public bool Fallo;
        public DateTime Cuando;
    }

    internal static class Veloc
    {
        const string Servidor = "https://speed.cloudflare.com";
        const int SegBaja = 8, SegSube = 6;

        class Fase { public long Bytes; public volatile bool Fin; }

        static HttpWebRequest Pedir(string url, string metodo, int ms)
        {
            HttpWebRequest r = (HttpWebRequest)WebRequest.Create(url);
            r.Method = metodo; r.UserAgent = "Pulso"; r.Timeout = ms; r.ReadWriteTimeout = ms;
            return r;
        }

        // fase: 0 = ubicacion, 1 = bajada, 2 = subida; mbps = velocidad del ultimo segundo (0 en la ubicacion)
        public static ResVeloc Medir(Action<int, double> avance)
        {
            ResVeloc r = new ResVeloc();
            r.Cuando = DateTime.Now;
            try
            {
                ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072;   // TLS 1.2
                if (ServicePointManager.DefaultConnectionLimit < 16) ServicePointManager.DefaultConnectionLimit = 16;
                avance(0, 0);
                Ubicar(r);
                double pico, prom;
                long b;
                prom = Correr(Bajar, 4, SegBaja, delegate (double v) { avance(1, v); }, out pico, out b);
                r.BajaProm = prom; r.BajaPico = pico; r.Bytes += b;
                prom = Correr(Subir, 3, SegSube, delegate (double v) { avance(2, v); }, out pico, out b);
                r.SubeProm = prom; r.SubePico = pico; r.Bytes += b;
                r.Fallo = r.BajaProm <= 0 && r.SubeProm <= 0;
            }
            catch { r.Fallo = true; }
            return r;
        }

        static void Ubicar(ResVeloc r)
        {
            try
            {
                HttpWebRequest q = Pedir("https://ipinfo.io/json", "GET", 6000);
                q.Accept = "application/json";
                using (WebResponse w = q.GetResponse())
                using (StreamReader sr = new StreamReader(w.GetResponseStream()))
                {
                    string j = sr.ReadToEnd();
                    r.Ip = Campo(j, "ip"); r.Ciudad = Campo(j, "city"); r.Region = Campo(j, "region");
                    string org = Campo(j, "org");
                    if (org != null) r.Proveedor = Regex.Replace(org, @"^AS\d+\s+", "");   // "AS7303 Telecom Argentina S.A." -> "Telecom Argentina S.A."
                    string cc = Campo(j, "country");
                    if (cc != null) { try { r.Pais = new RegionInfo(cc).DisplayName; } catch { r.Pais = cc; } }
                }
            }
            catch { }   // sin ubicacion la prueba de velocidad igual sirve
        }

        static string Campo(string json, string k)
        {
            Match m = Regex.Match(json, "\"" + k + "\"\\s*:\\s*\"([^\"]*)\"");
            return m.Success && m.Groups[1].Value != "" ? m.Groups[1].Value : null;
        }

        // Corre varios hilos durante "seg" segundos y mide cada 250 ms. Devuelve el promedio (Mbps); pico = el mejor segundo seguido.
        static double Correr(ParameterizedThreadStart trabajo, int hilos, int seg, Action<double> avance, out double pico, out long bytes)
        {
            Fase f = new Fase();
            List<Thread> hs = new List<Thread>();
            for (int i = 0; i < hilos; i++)
            {
                Thread t = new Thread(trabajo); t.IsBackground = true; hs.Add(t); t.Start(f);
            }
            List<long> ts = new List<long>(), bs = new List<long>();
            System.Diagnostics.Stopwatch sw = System.Diagnostics.Stopwatch.StartNew();
            pico = 0;
            while (sw.ElapsedMilliseconds < seg * 1000)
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
                    q = Pedir(Servidor + "/__down?bytes=50000000", "GET", 10000);
                    using (WebResponse w = q.GetResponse())
                    using (Stream s = w.GetResponseStream())
                    {
                        int n;
                        while (!f.Fin && (n = s.Read(buf, 0, buf.Length)) > 0) Interlocked.Add(ref f.Bytes, n);
                        q.Abort();   // cortar lo que falte, si no el cierre intenta leerlo todo
                    }
                }
                catch { if (!f.Fin) Thread.Sleep(300); }
            }
        }

        static void Subir(object o)
        {
            Fase f = (Fase)o;
            byte[] buf = new byte[65536];
            const int Largo = 8000000;
            while (!f.Fin)
            {
                HttpWebRequest q = null;
                try
                {
                    q = Pedir(Servidor + "/__up", "POST", 10000);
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
                catch { if (!f.Fin) Thread.Sleep(300); }
            }
        }
    }
}
