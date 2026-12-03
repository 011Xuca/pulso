// Monitor de errores: avisa cuando Windows anota algo grave (driver de video colgado, pantallazo azul, apagon,
// error de hardware, disco con fallas, sin memoria, juego que se cerro) y explica que probar.
// No revisa nada cada tanto: Windows le pasa cada evento nuevo apenas lo escribe (EventLogWatcher).
using System;
using System.Collections.Generic;
using System.Diagnostics.Eventing.Reader;
using System.IO;
using System.Text.RegularExpressions;
using System.Threading;

namespace Xuca
{
    public class MonitorErrores : Modulo
    {
        public MonitorErrores()
        {
            Clave = "errores"; PestEs = "Errores"; PestEn = "Errors"; TipEs = "Err"; TipEn = "Err";
            NombreEs = "Monitor de errores"; NombreEn = "Error Monitor";
            RegistroArch = "registro_errores.txt"; HistArch = "historial_errores.txt";
            ContEs = "Errores"; ContEn = "Errors";
            VacioEs = "Todo bien por ahora. Si se cuelga el driver de video, hay un pantallazo azul, la PC se apaga de golpe o un juego se cierra solo, acá vas a ver qué pasó y qué probar.";
            VacioEn = "All good so far. If the video driver hangs, there is a blue screen, the PC shuts down suddenly or a game closes by itself, you will see here what happened and what to try.";
            ApagadoEs = "El monitor de errores está apagado. Prendelo con la casilla \"Activado\" para saber qué pasó cuando la pantalla se pone negra, hay un pantallazo azul o un juego se cierra.";
            ApagadoEn = "The error monitor is off. Turn it on with the \"Enabled\" box to find out what happened when the screen goes black, there is a blue screen or a game closes.";
        }

        // Solo errores y avisos del registro Sistema, y los programas que se cierran o se cuelgan
        const string QSistema = "*[System[(Level=1 or Level=2 or Level=3)]]";
        const string QApps = "*[System[(EventID=1000 or EventID=1002) and (Provider[@Name='Application Error'] or Provider[@Name='Application Hang'])]]";

        EventLogWatcher wSis, wApp;
        Timer espera;
        readonly List<EventRecord> lote = new List<EventRecord>();
        readonly object cerrojoLote = new object();
        readonly object cerrojoProc = new object();
        // Para no repetir el mismo aviso muchas veces seguidas
        readonly Dictionary<string, DateTime> ultimo = new Dictionary<string, DateTime>();
        readonly Dictionary<string, List<DateTime>> repes = new Dictionary<string, List<DateTime>>();

        protected override void Empezar()
        {
            espera = new Timer(delegate { Procesar(); }, null, Timeout.Infinite, Timeout.Infinite);
            // Lo que paso desde que se prendio la PC (pantallazo azul o apagon antes de reiniciar) y no se aviso todavia
            ThreadPool.QueueUserWorkItem(delegate { try { Pendientes(); } catch (Exception ex) { Log("Error: " + ex.Message); } });
            try
            {
                wSis = new EventLogWatcher(new EventLogQuery("System", PathType.LogName, QSistema));
                wSis.EventRecordWritten += Llego;
                wSis.Enabled = true;
            }
            catch (Exception ex) { Log("Error System: " + ex.Message); }
            try
            {
                wApp = new EventLogWatcher(new EventLogQuery("Application", PathType.LogName, QApps));
                wApp.EventRecordWritten += Llego;
                wApp.Enabled = true;
            }
            catch (Exception ex) { Log("Error Application: " + ex.Message); }
        }

        // Arriba de la pestaña, solo si Windows guardo volcados de pantallazos: un boton para abrir esa carpeta
        // (es lo que piden WhoCrashed o BlueScreenView, y lo que dice "QUÉ PROBAR" de un pantallazo)
        public override System.Windows.Forms.Control PanelExtra()
        {
            string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Minidump");
            int n = 0;
            try { if (Directory.Exists(dir)) n = Directory.GetFiles(dir, "*.dmp").Length; } catch { }
            if (n == 0) return null;
            System.Windows.Forms.FlowLayoutPanel f = new System.Windows.Forms.FlowLayoutPanel();
            float k = 1; try { k = f.DeviceDpi / 96f; } catch { }
            f.Height = (int)(40 * k); f.Padding = new System.Windows.Forms.Padding(0, (int)(6 * k), (int)(10 * k), 0);
            System.Windows.Forms.Button b = MonitorSesion.Boton(f, k);
            b.Text = T("Abrir minidumps (" + n + ")", "Open minidumps (" + n + ")");
            b.Click += delegate { try { System.Diagnostics.Process.Start("explorer.exe", "\"" + dir + "\""); } catch { } };
            return f;
        }

        protected override void Terminar()
        {
            foreach (EventLogWatcher w in new EventLogWatcher[] { wSis, wApp })
            {
                if (w == null) continue;
                try { w.Enabled = false; w.Dispose(); } catch { }
            }
            wSis = null; wApp = null;
            if (espera != null) { espera.Dispose(); espera = null; }
            lock (cerrojoLote) lote.Clear();
        }

        void Llego(object s, EventRecordWrittenEventArgs e)
        {
            if (e.EventRecord == null) return;
            lock (cerrojoLote) lote.Add(e.EventRecord);
            // Varios eventos seguidos (por ejemplo, el driver de video que se cuelga y vuelve) se muestran juntos
            Timer t = espera;
            if (t != null) try { t.Change(3000, Timeout.Infinite); } catch { }
        }

        [System.Runtime.InteropServices.DllImport("kernel32.dll")] static extern ulong GetTickCount64();

        // Pantallazos azules y apagones de golpe que Windows anoto al volver a prender (desde el ultimo arranque)
        void Pendientes()
        {
            DateTime arranque = DateTime.Now.AddMilliseconds(-(double)GetTickCount64());
            long vistoHasta = 0;
            long.TryParse(App.Ajuste("errores_visto") ?? "0", out vistoHasta);
            List<EventRecord> ev = new List<EventRecord>();
            string q = "*[System[((Provider[@Name='Microsoft-Windows-Kernel-Power'] and EventID=41) or (Provider[@Name='Microsoft-Windows-WER-SystemErrorReporting'] and EventID=1001) or (Provider[@Name='Microsoft-Windows-WHEA-Logger'])) and TimeCreated[timediff(@SystemTime) <= " + (long)(DateTime.Now - arranque.AddMinutes(-2)).TotalMilliseconds + "]]]";
            try
            {
                using (EventLogReader rd = new EventLogReader(new EventLogQuery("System", PathType.LogName, q)))
                {
                    EventRecord e;
                    while (ev.Count < 50 && (e = rd.ReadEvent()) != null)
                    {
                        if (e.RecordId.HasValue && e.RecordId.Value > vistoHasta) ev.Add(e); else e.Dispose();
                    }
                }
            }
            catch { }
            if (ev.Count == 0) return;
            lock (cerrojoLote) lote.AddRange(ev);
            Procesar();
        }

        void Procesar()
        {
            List<EventRecord> evs;
            lock (cerrojoLote) { evs = new List<EventRecord>(lote); lote.Clear(); }
            if (evs.Count == 0) return;
            lock (cerrojoProc)
            {
                try { Armar(evs); }
                catch (Exception ex) { Log("Error: " + ex.Message); }
                finally { foreach (EventRecord e in evs) try { e.Dispose(); } catch { } }
            }
        }

        // ---------- Que es cada evento ----------
        class Aviso { public string Tipo, Titulo; public List<string> Que = new List<string>(), Probar = new List<string>(), Pc = new List<string>(); public DateTime T; public List<string> Crudo = new List<string>(); public Nivel Nv = Nivel.Gris; public int Veces; public bool Solo; }   // Solo = apagon sin boton ni reposo

        // ---------- Driver del adaptador de red (Wi-Fi o cable) ----------
        // Intel Wi-Fi (Netwtw14, Netwbw02, Netwsw00...), Intel Ethernet (e1dexpress...), Realtek, Qualcomm y MediaTek
        static readonly Regex DriverRed = new Regex(@"^(Netw[a-z]{2}\d+|e1[a-z]?express|e1[a-z]\d+x64|rt640x64|rt68cx21x64|rtwlane\w*|rtux64w10|Qcamain\w*|mtkwl\w*)$", RegexOptions.IgnoreCase);
        const int RedMismaCaidaSeg = 60;   // un reinicio del driver anota 5 a 10 eventos en el mismo segundo: todo eso es UNA caida
        const int RedVentanaMin = 60;      // las caidas se cuentan en la ultima hora...
        const int RedRojoCaidas = 3;       // ...y desde 3 ya no es casualidad: rojo (1 o 2 = amarillo, indicio)

        public static bool EsDriverRed(EventRecord e) { return EsDriverRed(e.ProviderName, e.Id, e.Level.HasValue ? e.Level.Value : 4); }
        internal static bool EsDriverRed(string prov, int id, int nivel)
        {
            prov = prov ?? "";
            if (prov == "Microsoft-Windows-NDIS" && id == 10317) return true;            // "Fatal error: the miniport has..."
            if (prov == "Microsoft-Windows-WLAN-AutoConfig" && id == 10002) return true;  // "WLAN Extensibility Module has stopped"
            if (!DriverRed.IsMatch(prov)) return false;
            // Solo errores: estos drivers tambien anotan avisos sueltos (por ejemplo Netwtw 6062) que no son nada.
            // 5002/5005/5010 de Intel son "no funciona bien", "error interno" y "devolvio un valor invalido": se cuentan siempre
            return nivel <= 2 || (prov.StartsWith("Netw", StringComparison.OrdinalIgnoreCase) && (id == 5002 || id == 5005 || id == 5010));
        }

        // Suma una caida si el evento esta a mas de RedMismaCaidaSeg del evento ANTERIOR (no del comienzo de la caida: una
        // rafaga larga y seguida es una sola caida) y devuelve cuantas hubo en RedVentanaMin
        internal static int CaidasRed(List<DateTime> caidas, ref DateTime ultimo, DateTime t)
        {
            if (caidas.Count == 0 || Math.Abs((t - ultimo).TotalSeconds) > RedMismaCaidaSeg) caidas.Add(t);
            ultimo = t;
            caidas.RemoveAll(delegate (DateTime x) { return (t - x).TotalMinutes > RedVentanaMin; });
            return caidas.Count;
        }
        readonly List<DateTime> caidasRed = new List<DateTime>();
        DateTime ultimoRed = DateTime.MinValue;

        // Pantallazo que se aviso con el evento de apagado (Kernel-Power 41 con codigo): el informe 1001 de ese mismo
        // pantallazo puede llegar minutos despues del arranque y no se tiene que contar otra vez
        DateTime pantallazoPorApagado = DateTime.MinValue;

        // Kernel-Power 41: dato 5 = SleepInProgress, dato 6 = PowerButtonTimestamp (distinto de 0: se mantuvo apretado el boton)
        static bool Prop0(EventRecord e, int i) { string s; Prop(e, i, out s); return s == "" || s == "0" || s.Equals("false", StringComparison.OrdinalIgnoreCase); }

        // Boton de encendido mantenido: el dato 6, o LongPowerButtonPressDetected en los Windows que lo anotan. Muchas PCs de
        // escritorio no anotan ninguno, y el boton de la fuente o desenchufar son identicos a un corte de luz.
        static bool PorBoton(EventRecord e)
        {
            if (!Prop0(e, 6)) return true;
            try { return Regex.IsMatch(e.ToXml(), "LongPowerButtonPressDetected.>true<"); } catch { return false; }
        }

        // Que tan seguro es cada evento: Rojo = falla confirmada (se perdio lo que estaba andando o hay datos en riesgo),
        // Amarillo = Windows se recupero solo, lo corrigio el hardware o es un indicio (puede no ser nada si pasa una vez)
        static Nivel NivelDe(EventRecord e, string tipo)
        {
            string prov = e.ProviderName ?? "";
            switch (tipo)
            {
                case "pantallazo": return Nivel.Rojo;
                case "apagon": return Nivel.Amarillo;   // nunca rojo: pudiste haber sido vos (boton de la fuente, desenchufar) y Windows no lo distingue
                case "video": return prov == "Display" ? Nivel.Rojo : Nivel.Amarillo;                // 4101 = el driver se colgo de verdad
                case "hardware": return e.Level.HasValue && e.Level.Value <= 2 ? Nivel.Rojo : Nivel.Amarillo;   // nivel 3 = corregido
                case "disco": return (prov == "disk" && e.Id == 7) || (prov == "Microsoft-Windows-Ntfs" && e.Id == 55) ? Nivel.Rojo : Nivel.Amarillo;   // sector danado / sistema de archivos corrupto; el resto son reintentos
            }
            return Nivel.Amarillo;
        }

        static int Prop(EventRecord e, int i, out string s)
        {
            s = "";
            try { if (e.Properties != null && e.Properties.Count > i && e.Properties[i].Value != null) s = e.Properties[i].Value.ToString(); } catch { }
            return s.Length;
        }

        void Armar(List<EventRecord> evs)
        {
            evs.Sort(delegate (EventRecord a, EventRecord b) { return Nullable.Compare(a.TimeCreated, b.TimeCreated); });
            Dictionary<string, Aviso> grupos = new Dictionary<string, Aviso>();
            List<string> orden = new List<string>();
            bool hayPantallazo = false;
            foreach (EventRecord e in evs) if (e.ProviderName == "Microsoft-Windows-WER-SystemErrorReporting" && e.Id == 1001) hayPantallazo = true;
            long maxRec = 0;

            foreach (EventRecord e in evs)
            {
                if (e.LogName == "System" && e.RecordId.HasValue && e.RecordId.Value > maxRec) maxRec = e.RecordId.Value;
                string prov = e.ProviderName ?? "";
                int id = e.Id;
                string tipo = null, clave = null;
                Aviso a;

                if ((prov == "Display" && id == 4101) || (prov == "nvlddmkm" && (id == 13 || id == 14 || id == 153)) || ((prov == "amdkmdag" || prov == "amdwddmg" || prov == "igfx" || prov == "igfxn") && e.Level.HasValue && e.Level.Value <= 2))
                    tipo = "video";
                else if (prov == "Microsoft-Windows-WER-SystemErrorReporting" && id == 1001)
                {
                    DateTime t = e.TimeCreated ?? DateTime.Now;
                    if (t >= pantallazoPorApagado && t <= pantallazoPorApagado.AddMinutes(30)) continue;   // ya se aviso con el Kernel-Power 41
                    tipo = "pantallazo";
                }
                else if (prov == "Microsoft-Windows-Kernel-Power" && id == 41)
                {
                    if (hayPantallazo) continue;   // el 1001 del mismo lote ya lo explica
                    // Con codigo de pantallazo y sin el 1001 (Windows no llego a guardar el volcado: pasa justo cuando falla el disco)
                    // tambien es un pantallazo; antes se descartaba y no se avisaba nada
                    tipo = Prop0(e, 0) ? "apagon" : "pantallazo";
                    if (tipo == "pantallazo") pantallazoPorApagado = e.TimeCreated ?? DateTime.Now;
                }
                else if (prov == "Microsoft-Windows-WHEA-Logger") tipo = "hardware";
                else if (EsDriverRed(e)) tipo = "red";
                else if ((prov == "disk" && (id == 7 || id == 11 || id == 51 || id == 153)) || (prov == "Microsoft-Windows-Ntfs" && (id == 55 || id == 98)) || ((prov == "stornvme" || prov == "storahci" || prov == "iaStorAC" || prov == "iaStorA") && (id == 11 || id == 129))) tipo = "disco";
                else if (prov == "Microsoft-Windows-Resource-Exhaustion-Detector" && id == 2004) tipo = "memoria";
                else if (prov == "Microsoft-Windows-Kernel-Processor-Power" && id == 37) tipo = "cpu";
                else if ((prov == "Application Error" && id == 1000) || (prov == "Application Hang" && id == 1002)) tipo = "app";
                if (tipo == null) continue;

                Nivel nv = NivelDe(e, tipo);
                int caidas = 0;
                if (tipo == "red") { caidas = CaidasRed(caidasRed, ref ultimoRed, e.TimeCreated ?? DateTime.Now); if (caidas >= RedRojoCaidas) nv = Nivel.Rojo; }
                if (!Avisos.Activo("err_" + tipo, nv)) continue;   // Ajustes > Avisos (err_pantallazo, err_red, err_app...)
                clave = tipo;
                // Un error de hardware corregido y uno fatal (o un reintento de disco y un sector dañado) no se mezclan:
                // el texto sale del primer evento del grupo y diria "lo corrigio solo" aunque despues venga uno fatal
                if (tipo == "hardware" || tipo == "disco") clave = tipo + "|" + nv;
                string appNom = "";
                if (tipo == "app") { Prop(e, 0, out appNom); clave = "app|" + appNom.ToLowerInvariant() + "|" + id; }
                if (!grupos.TryGetValue(clave, out a))
                {
                    a = new Aviso(); a.Tipo = tipo; a.T = e.TimeCreated ?? DateTime.Now;
                    grupos[clave] = a; orden.Add(clave);
                    // Si en el lote hay un 4101 (el driver se reinicio de verdad), el texto sale de ese y no del error previo de nvlddmkm/amd
                    EventRecord ex = e;
                    if (tipo == "video") foreach (EventRecord o in evs) if (o.ProviderName == "Display" && o.Id == 4101) { ex = o; break; }
                    // Driver de red: el nombre del adaptador sale del evento del propio driver (el de NDIS o WLAN lo dice distinto)
                    if (tipo == "red") foreach (EventRecord o in evs) if (DriverRed.IsMatch(o.ProviderName ?? "")) { ex = o; break; }
                    Explicar(a, ex, appNom);
                }
                a.Nv = Semaforo.Peor(a.Nv, nv);
                a.Veces = Math.Max(a.Veces, caidas);
                if (a.Crudo.Count < 4) a.Crudo.Add(Eventos.Hora(e) + "  " + prov + " (" + id + "): " + Eventos.PrimeraLinea(e, tipo == "pantallazo" ? 400 : 140));
            }
            if (maxRec > 0) App.GuardarAjuste("errores_visto", maxRec.ToString());

            foreach (string k in orden)
            {
                Aviso a = grupos[k];
                // El mismo tipo de aviso (o el mismo programa) se muestra como mucho cada 10 minutos
                DateTime u;
                // Los que se callan igual se cuentan: el proximo que se muestre dice "x N en la ultima hora"
                int veces = Recientes(repes, k, a.T, 60);
                // (el driver de red en rojo tampoco se calla: es justo cuando se repite)
                if (ultimo.TryGetValue(k, out u) && (a.T - u).TotalMinutes < 10 && a.Tipo != "pantallazo" && a.Tipo != "apagon" && !(a.Tipo == "red" && a.Nv == Nivel.Rojo)) continue;
                ultimo[k] = a.T;
                if (veces > 1) a.Titulo += T("  (x " + veces + " en la última hora)", "  (x " + veces + " in the last hour)");
                if (a.Tipo == "red" && a.Veces > 1)
                    a.Que.Add(T("Ya van " + a.Veces + " caídas del driver en la última hora" + (a.Nv == Nivel.Rojo ? ": se repite, así que no es casualidad." : "."), "That is " + a.Veces + " driver drops in the last hour" + (a.Nv == Nivel.Rojo ? ": it keeps happening, so it is not a fluke." : ".")));
                try { ContextoPc(a); } catch { }
                List<string> L = new List<string>();
                L.Add(Semaforo.Marca(a.Nv) + a.Titulo + " (" + Semaforo.Palabra(a.Nv) + "): " + Fecha(a.T));
                L.Add("");
                L.Add(T("QUÉ PASÓ:", "WHAT HAPPENED:"));
                foreach (string x in a.Que) L.Add("  " + x);
                if (a.Pc.Count > 0)
                {
                    L.Add("");
                    L.Add(T("CÓMO ESTABA LA PC:", "HOW THE PC WAS:"));
                    foreach (string x in a.Pc) L.Add("  " + x);
                }
                if (a.Probar.Count > 0)
                {
                    L.Add("");
                    L.Add(T("QUÉ PROBAR:", "WHAT TO TRY:"));
                    foreach (string x in a.Probar) L.Add("  - " + x);
                }
                L.Add("");
                L.Add(T("LO QUE ANOTÓ WINDOWS:", "WHAT WINDOWS LOGGED:"));
                foreach (string x in a.Crudo) L.Add("  " + x);
                foreach (string x in L) Log(x);
                Log("");
                Agregar(string.Join("\r\n", L.ToArray()).TrimEnd(), 1);
            }
        }

        // ---------- Como estaba la PC cuando paso (si alguna pestaña de hardware esta prendida) ----------
        // Para pantallazos y apagones se usa lo ultimo que anoto antes del corte (queda guardado en disco).
        void ContextoPc(Aviso a)
        {
            if (MonitorPC.Instancia == null || !MonitorPC.Instancia.Activo) return;
            int tj = MonitorPC.TjMax;
            Foto p;
            if (a.Tipo == "pantallazo" || a.Tipo == "apagon")
            {
                DateTime ult;
                p = MonitorPC.PicoAntesDelCorte(Path.GetDirectoryName(LogF), out ult);
                if (p == null) return;
                DateTime arranque = DateTime.Now.AddMilliseconds(-(double)GetTickCount64());
                if ((arranque - ult).TotalMinutes > 15)
                {
                    a.Pc.Add(T("Lo último que anotó el monitor de hardware es de las " + ult.ToString("HH:mm") + ", bastante antes del corte: no hay datos de justo antes.", "The last thing the hardware monitor logged is from " + ult.ToString("HH:mm") + ", well before the crash: there is no data from right before."));
                    return;
                }
                a.Pc.Add(T("Lo último que anotó antes del corte (" + ult.ToString("HH:mm:ss") + "), con los picos de sus últimos 2 minutos:", "The last thing logged before the crash (" + ult.ToString("HH:mm:ss") + "), with the peaks of its last 2 minutes:"));
            }
            else
            {
                p = MonitorPC.PicoEntre(a.T.AddSeconds(-90), a.T.AddSeconds(5));
                if (p == null) return;
                a.Pc.Add(T("Picos del último minuto y medio antes de que pasara:", "Peaks in the 90 seconds before it happened:"));
            }
            string res = MonitorPC.Resumen(p);
            if (res == "") { a.Pc.Clear(); return; }
            a.Pc.Add("  " + res);
            bool cpuCal = Foto.Hay(p.CpuT) && p.CpuT >= tj - 3;
            bool gpuCal = (Foto.Hay(p.GpuT) && p.GpuT >= MonitorPC.TempRojo) || (Foto.Hay(p.GpuH) && p.GpuH >= 105);
            bool hayTemps = Foto.Hay(p.CpuT) || Foto.Hay(p.GpuT);
            switch (a.Tipo)
            {
                case "video":
                    if (gpuCal)
                    {
                        a.Pc.Add(T("→ La placa de video estaba muy caliente: es un indicio fuerte de que el calor colgó el driver.", "→ The graphics card was very hot: a strong hint that heat hung the driver."));
                        a.Probar.Insert(0, T("Primero lo térmico: limpiá el polvo de la placa, fijate que sus ventiladores giren y, si el hot spot pasa al núcleo por más de 25 °C, cambiá la pasta térmica.", "Thermals first: clean the dust off the card, check its fans spin and, if the hot spot is more than 25 °C above the core, replace the thermal paste."));
                    }
                    else if (Foto.Hay(p.GpuT))
                        a.Pc.Add(T("→ La temperatura de la placa estaba bien (" + (int)p.GpuT + " °C): no parece calor. Los sospechosos son el driver, un overclock/undervolt o la fuente.", "→ The card temperature was fine (" + (int)p.GpuT + " °C): it does not look like heat. The suspects are the driver, an overclock/undervolt or the power supply."));
                    if (Foto.Hay(p.GpuW) && p.GpuW >= 250)
                        a.Pc.Add(T("→ Estaba consumiendo " + (int)p.GpuW + " W: si la fuente es justa o vieja, un pico así puede hacer que la placa se corte.", "→ It was drawing " + (int)p.GpuW + " W: if the power supply is borderline or old, a spike like that can make the card drop out."));
                    break;
                case "apagon":
                case "pantallazo":
                    if (cpuCal || gpuCal)
                    {
                        a.Pc.Add(T("→ Justo antes estaba muy caliente: un apagado por temperatura es posible (la PC se corta sola para protegerse).", "→ Right before, it was very hot: a thermal shutdown is possible (the PC cuts off to protect itself)."));
                        if (a.Tipo == "apagon") a.Probar.Insert(0, T("Revisá la refrigeración antes que nada: polvo, ventiladores y pasta térmica.", "Check cooling before anything else: dust, fans and thermal paste."));
                    }
                    else if (hayTemps)
                        a.Pc.Add(T("→ Las temperaturas estaban normales justo antes: no parece ser calor.", "→ Temperatures were normal right before: it does not look like heat."));
                    if (a.Tipo == "apagon" && a.Solo && !cpuCal && !gpuCal && p.Juego != "")   // con el boton o en reposo no es la fuente
                        a.Pc.Add(T("→ Estabas jugando (" + p.Juego + ")" + (Foto.Hay(p.GpuW) ? " con la placa a " + (int)p.GpuW + " W" : "") + ": si no la apagaste vos, un apagón de golpe jugando, sin calor, es un indicio de la fuente de poder (no lo confirma: probala con OCCT).", "→ You were playing (" + p.Juego + ")" + (Foto.Hay(p.GpuW) ? " with the card at " + (int)p.GpuW + " W" : "") + ": if you did not turn it off yourself, a sudden shutdown while gaming, without heat, hints at the power supply (it does not confirm it: test it with OCCT)."));
                    break;
                case "app":
                    if (gpuCal || cpuCal) a.Pc.Add(T("→ La PC estaba muy caliente cuando se cerró: puede tener que ver.", "→ The PC was very hot when it closed: it may be related."));
                    else if (hayTemps) a.Pc.Add(T("→ Temperaturas normales: no parece calor.", "→ Normal temperatures: it does not look like heat."));
                    break;
                case "cpu":
                    if (Foto.Hay(p.CpuT) && p.CpuT >= tj - 6) a.Pc.Add(T("→ Es temperatura: el procesador llegó a " + (int)p.CpuT + " °C y su límite es " + tj + " °C.", "→ It is temperature: the CPU reached " + (int)p.CpuT + " °C and its limit is " + tj + " °C."));
                    else if (Foto.Hay(p.CpuT)) a.Pc.Add(T("→ No parece temperatura (" + (int)p.CpuT + " °C): el indicio apunta a un límite de energía (plan de energía, notebook a batería o límites de la BIOS).", "→ It does not look like temperature (" + (int)p.CpuT + " °C): the hint points to a power limit (power plan, laptop on battery or BIOS limits)."));
                    break;
                case "hardware":
                    if (cpuCal) a.Pc.Add(T("→ El procesador estaba en su límite de temperatura: el calor puede causar este tipo de errores.", "→ The CPU was at its temperature limit: heat can cause this kind of error."));
                    break;
            }
        }

        // Codigos de pantallazo azul mas comunes: nombre y que suele ser
        static string[] Pantallazo(string cod)
        {
            switch (cod)
            {
                case "133": return new string[] { "DPC_WATCHDOG_VIOLATION", T("Un driver tardó demasiado en responder. Muy seguido es el del SSD, el de red o el de video.", "A driver took too long to respond. Very often it is the SSD, network or video driver.") };
                case "1A": return new string[] { "MEMORY_MANAGEMENT", T("Problema con la memoria RAM. Suele ser el perfil EXPO/XMP o un módulo de RAM con fallas.", "Problem with the RAM. It is usually the EXPO/XMP profile or a faulty RAM stick.") };
                case "124": return new string[] { "WHEA_UNCORRECTABLE_ERROR", T("Error de hardware: procesador, RAM o placa madre. Muy común con overclock, undervolt (Curve Optimizer) o EXPO/XMP inestables.", "Hardware error: CPU, RAM or motherboard. Very common with unstable overclock, undervolt (Curve Optimizer) or EXPO/XMP.") };
                case "101": return new string[] { "CLOCK_WATCHDOG_TIMEOUT", T("Un núcleo del procesador dejó de responder. Muy seguido es overclock o undervolt inestable (o un Intel 13.ª/14.ª gen con BIOS vieja).", "A CPU core stopped responding. Very often an unstable overclock or undervolt (or a 13th/14th gen Intel with an old BIOS).") };
                case "8E": return new string[] { "KERNEL_MODE_EXCEPTION_NOT_HANDLED", T("Un driver falló. Si se repite con distintos drivers, sospechá de la RAM o de EXPO/XMP.", "A driver failed. If it keeps happening with different drivers, suspect the RAM or EXPO/XMP.") };
                case "24": return new string[] { "NTFS_FILE_SYSTEM", T("Error del sistema de archivos del disco. Corré \"chkdsk C: /scan\" y revisá la salud del disco.", "Drive file system error. Run \"chkdsk C: /scan\" and check the drive health.") };
                case "13A": return new string[] { "KERNEL_MODE_HEAP_CORRUPTION", T("Un driver dañó la memoria del sistema. Actualizá los drivers (video y red primero).", "A driver corrupted system memory. Update the drivers (video and network first).") };
                case "FC": return new string[] { "ATTEMPTED_EXECUTE_OF_NOEXECUTE_MEMORY", T("Un driver quiso ejecutar memoria protegida. Suele ser un driver viejo o la RAM.", "A driver tried to run protected memory. Usually an old driver or the RAM.") };
                case "3B": return new string[] { "SYSTEM_SERVICE_EXCEPTION", T("Un driver hizo algo que no debía. Suele ser el de video, un antitrampas o un antivirus.", "A driver did something it should not. It is usually the video driver, an anti-cheat or an antivirus.") };
                case "D1": return new string[] { "DRIVER_IRQL_NOT_LESS_OR_EQUAL", T("Un driver usó memoria que no debía. Muy seguido es el de red (cable o WiFi).", "A driver used memory it should not. Very often it is the network driver (cable or WiFi).") };
                case "A": return new string[] { "IRQL_NOT_LESS_OR_EQUAL", T("Un driver o la RAM. Si pasa seguido, probá sin EXPO/XMP y actualizá los drivers.", "A driver or the RAM. If it happens often, try without EXPO/XMP and update your drivers.") };
                case "50": return new string[] { "PAGE_FAULT_IN_NONPAGED_AREA", T("La RAM o un driver. También puede ser un antivirus o un antitrampas.", "The RAM or a driver. It can also be an antivirus or an anti-cheat.") };
                case "7E": return new string[] { "SYSTEM_THREAD_EXCEPTION_NOT_HANDLED", T("Un driver falló. Suele ser el de video.", "A driver failed. It is usually the video driver.") };
                case "1E": return new string[] { "KMODE_EXCEPTION_NOT_HANDLED", T("Un driver falló.", "A driver failed.") };
                case "139": return new string[] { "KERNEL_SECURITY_CHECK_FAILURE", T("Un driver o la RAM. Actualizá drivers y probá sin EXPO/XMP.", "A driver or the RAM. Update drivers and try without EXPO/XMP.") };
                case "116": return new string[] { "VIDEO_TDR_FAILURE", T("La placa de video dejó de responder y Windows no pudo recuperarla.", "The graphics card stopped responding and Windows could not recover it.") };
                case "119": return new string[] { "VIDEO_SCHEDULER_INTERNAL_ERROR", T("Problema con la placa de video o su driver.", "Problem with the graphics card or its driver.") };
                case "9F": return new string[] { "DRIVER_POWER_STATE_FAILURE", T("Un driver no supo entrar o salir del reposo. Suele pasar al suspender o al despertar la PC.", "A driver could not go into or out of sleep. It usually happens when the PC sleeps or wakes up.") };
                case "EF": return new string[] { "CRITICAL_PROCESS_DIED", T("Se cerró una parte vital de Windows. Puede ser el disco o archivos de Windows dañados.", "A vital part of Windows closed. It can be the drive or damaged Windows files.") };
                case "C2": return new string[] { "BAD_POOL_CALLER", T("Un driver usó mal la memoria.", "A driver misused memory.") };
                case "19": return new string[] { "BAD_POOL_HEADER", T("Un driver o la RAM.", "A driver or the RAM.") };
                case "7A": return new string[] { "KERNEL_DATA_INPAGE_ERROR", T("Windows no pudo leer del disco. Revisá la salud del disco y su cable.", "Windows could not read from the drive. Check the drive health and its cable.") };
                case "F4": return new string[] { "CRITICAL_OBJECT_TERMINATION", T("Se cerró algo vital. Suele ser el disco (cable, SSD con fallas).", "Something vital closed. It is usually the drive (cable, failing SSD).") };
                case "51": return new string[] { "REGISTRY_ERROR", T("Windows no pudo leer o escribir el registro. Suele ser el disco (SSD con fallas o su cable), la RAM o archivos de Windows dañados.", "Windows could not read or write the registry. Usually the drive (failing SSD or its cable), the RAM or damaged Windows files.") };
                case "7F": return new string[] { "UNEXPECTED_KERNEL_MODE_TRAP", T("El procesador marcó un error grave. Muy seguido es RAM, overclock o undervolt inestable.", "The CPU flagged a serious error. Very often RAM or an unstable overclock or undervolt.") };
                case "C5": return new string[] { "DRIVER_CORRUPTED_EXPOOL", T("Un driver dañó la memoria. Actualizá los drivers (red y video primero).", "A driver corrupted memory. Update the drivers (network and video first).") };
                case "154": return new string[] { "UNEXPECTED_STORE_EXCEPTION", T("Falló el almacenamiento. Suele ser el SSD (driver, cable o salud del disco).", "Storage failed. Usually the SSD (driver, cable or drive health).") };
                case "117": return new string[] { "VIDEO_TDR_TIMEOUT_DETECTED", T("La placa de video tardó demasiado en responder.", "The graphics card took too long to respond.") };
                case "141": return new string[] { "VIDEO_ENGINE_TIMEOUT_DETECTED", T("La placa de video dejó de responder. Driver, overclock o fuente.", "The graphics card stopped responding. Driver, overclock or power supply.") };
                case "1CA": return new string[] { "SYNTHETIC_WATCHDOG_TIMEOUT", T("El sistema se quedó colgado un rato largo. Suele ser un driver o el procesador inestable.", "The system hung for a long time. Usually a driver or an unstable CPU.") };
                case "A0": return new string[] { "INTERNAL_POWER_ERROR", T("Falló la administración de energía. Probá actualizar BIOS y chipset.", "Power management failed. Try updating the BIOS and chipset.") };
                case "BE": return new string[] { "ATTEMPTED_WRITE_TO_READONLY_MEMORY", T("Un driver quiso escribir donde no debía.", "A driver tried to write where it should not.") };
            }
            return null;
        }

        void Explicar(Aviso a, EventRecord e, string appNom)
        {
            string mod, codigo;
            switch (a.Tipo)
            {
                case "video":
                    a.Titulo = T("PANTALLA NEGRA / DRIVER DE VIDEO", "BLACK SCREEN / VIDEO DRIVER");
                    if (e.ProviderName == "Display")
                    {
                        a.Que.Add(T("El driver de la placa de video dejó de responder y Windows lo reinició.", "The graphics card driver stopped responding and Windows restarted it."));
                        a.Que.Add(T("Por eso la pantalla se pone negra unos segundos o el juego se cierra.", "That is why the screen goes black for a few seconds or the game closes."));
                    }
                    else
                        a.Que.Add(T("El driver de video anotó un error (" + e.ProviderName + " " + e.Id + "), sin que Windows lo tuviera que reiniciar: es un indicio. Si coincide con una pantalla negra, artefactos o un juego que se cerró, es esto.", "The video driver logged an error (" + e.ProviderName + " " + e.Id + ") without Windows having to restart it: a hint. If it matches a black screen, artifacts or a game that closed, this is it."));
                    a.Probar.Add(T("Si tenés overclock o undervolt en la placa de video (MSI Afterburner, etc.), sacalo.", "If you have an overclock or undervolt on the graphics card (MSI Afterburner, etc.), remove it."));
                    a.Probar.Add(T("Reinstalá el driver de video limpio: DDU y después el driver nuevo (DDU está en Apps recomendadas de Brio).", "Reinstall the video driver cleanly: DDU and then the new driver (DDU is in Brio's Recommended apps)."));
                    a.Probar.Add(T("Mirá la temperatura de la placa en la pestaña GPU mientras jugás. Si llega a 90 °C (o el hot spot a 105 °C), limpiá el polvo.", "Check the card temperature in the GPU tab while gaming. If it reaches 90 °C (or the hot spot 105 °C), clean the dust."));
                    a.Probar.Add(T("Si se repite con juegos pesados, puede ser la fuente (poca potencia o vieja).", "If it keeps happening with heavy games, it can be the power supply (too weak or old)."));
                    break;
                case "pantallazo":
                    Prop(e, 0, out codigo);
                    string cod = "";
                    bool porApagado = e.ProviderName == "Microsoft-Windows-Kernel-Power";
                    uint bc;
                    if (porApagado) { if (uint.TryParse(codigo, out bc)) cod = bc.ToString("X"); }   // el 41 lo trae en decimal
                    else
                    {
                        Match m = Regex.Match(codigo ?? "", "0x0*([0-9a-fA-F]+)");
                        if (m.Success) cod = m.Groups[1].Value.ToUpperInvariant();
                    }
                    // 0x1000007E y similares son el mismo pantallazo que 0x7E (Windows le prende un bit para avisar que trae mas datos)
                    string codBase = cod.Length == 8 && cod.StartsWith("1000") ? cod.Substring(4).TrimStart('0') : cod;
                    string[] info = Pantallazo(codBase);
                    a.Titulo = T("PANTALLAZO AZUL", "BLUE SCREEN");
                    a.Que.Add(T("La PC tuvo un pantallazo azul y se reinició", "The PC had a blue screen and restarted") + (cod != "" ? T(" (código ", " (code ") + "0x" + cod.PadLeft(8, '0') + (info != null ? " " + info[0] : "") + ")." : "."));
                    if (info != null) a.Que.Add(T("Lo que suele ser (indicio, no confirma la causa): ", "What it usually is (a hint, it does not confirm the cause): ") + info[1]);
                    else if (cod != "") a.Que.Add(T("Pulso no tiene explicación para ese código: buscalo como \"bugcheck 0x" + cod + "\".", "Pulso has no explanation for that code: search for \"bugcheck 0x" + cod + "\"."));
                    if (porApagado) a.Que.Add(T("Windows no llegó a guardar el informe del pantallazo (el código sale del evento de apagado): eso pasa cuando falla el disco o el volcado de memoria está apagado.", "Windows could not save the crash report (the code comes from the shutdown event): that happens when the drive fails or memory dumps are turned off."));
                    a.Probar.Add(T("Si tenés overclock, undervolt o EXPO/XMP, probá unos días sin eso. Si no vuelve a pasar, era eso.", "If you have overclock, undervolt or EXPO/XMP, try a few days without it. If it does not happen again, that was it."));
                    a.Probar.Add(T("Actualizá los drivers desde la página de tu placa madre (Buscar drivers de Brio) y el de video.", "Update the drivers from your motherboard page (Find drivers in Brio) and the video driver."));
                    a.Probar.Add(T("Si se repite, el archivo del pantallazo está en C:\\Windows\\Minidump: se puede abrir con WhoCrashed o BlueScreenView para ver qué driver fue.", "If it keeps happening, the crash file is in C:\\Windows\\Minidump: open it with WhoCrashed or BlueScreenView to see which driver it was."));
                    break;
                case "apagon":
                    a.Titulo = T("SE APAGÓ SIN CERRAR WINDOWS", "SHUT DOWN WITHOUT CLOSING WINDOWS");
                    a.Que.Add(T("La PC se apagó o se reinició sin apagarse bien y sin pantallazo azul.", "The PC turned off or restarted without shutting down properly and without a blue screen."));
                    if (PorBoton(e))
                        a.Que.Add(T("Windows anotó que se mantuvo apretado el botón de encendido: la apagaste a mano. Si fue porque estaba colgada, el cuelgue es lo que hay que investigar.", "Windows logged that the power button was held down: it was turned off by hand. If that was because it froze, the freeze is what to look into."));
                    else
                    {
                        a.Que.Add(T("¿Fuiste vos (el botón de la fuente, desenchufarla, el botón de reset o mantener apretado el de encendido)? Entonces no hay nada que arreglar: para Windows eso es igual que un corte de luz, y Pulso no puede distinguirlo. Para que no salga, apagala desde Inicio > Apagar.",
                                    "Was it you (the power supply switch, unplugging it, the reset button or holding the power button)? Then there is nothing to fix: to Windows it looks the same as a power cut, and Pulso cannot tell them apart. To avoid this alert, shut down from Start > Shut down."));
                        if (!Prop0(e, 5))
                            a.Que.Add(T("Si no fuiste vos: se cortó en suspensión o hibernación; suele ser la batería agotada, un corte de luz o un driver que no supo despertar.", "If it was not you: it lost power while asleep or hibernating; usually a drained battery, a power cut or a driver that failed to wake up."));
                        else
                        {
                            a.Solo = true;
                            a.Que.Add(T("Si no fuiste vos ni se cortó la luz, los sospechosos más comunes son la fuente y la temperatura (es un indicio, no una causa confirmada).", "If it was not you and there was no power cut, the most common suspects are the power supply and the temperature (a hint, not a confirmed cause)."));
                        }
                    }
                    a.Probar.Add(T("Mirá las temperaturas en las pestañas CPU y GPU mientras jugás: que nada llegue al rojo.", "Check temperatures in the CPU and GPU tabs while gaming: nothing should reach red."));
                    a.Probar.Add(T("Si pasa con juegos pesados, la fuente puede quedarse corta. Probá con OCCT (prueba de fuente) para confirmarlo.", "If it happens with heavy games, the power supply may not be enough. Test with OCCT (power test) to confirm it."));
                    a.Probar.Add(T("Si tenés overclock o undervolt, sacalo.", "If you have overclock or undervolt, remove it."));
                    break;
                case "hardware":
                    bool fatal = e.Level.HasValue && e.Level.Value <= 2;
                    a.Titulo = T("ERROR DE HARDWARE", "HARDWARE ERROR");
                    a.Que.Add(fatal ? T("Windows encontró un error de hardware grave.", "Windows found a serious hardware error.")
                                    : T("Windows encontró un error de hardware y lo corrigió solo. Uno suelto no pasa nada; si se repite, algo está inestable.", "Windows found a hardware error and fixed it by itself. A single one is fine; if it keeps happening, something is unstable."));
                    string[] l = Eventos.Lineas(e);
                    foreach (string x in l) if (Regex.IsMatch(x, "Component|Componente|Error Source|Origen del error")) { a.Que.Add("  " + x); }
                    a.Probar.Add(T("Si dice Processor/Procesador: overclock o undervolt (Curve Optimizer) inestable. Sacalo o bajalo.", "If it says Processor: unstable overclock or undervolt (Curve Optimizer). Remove it or lower it."));
                    a.Probar.Add(T("Si dice Memory/Memoria: probá sin EXPO/XMP.", "If it says Memory: try without EXPO/XMP."));
                    a.Probar.Add(T("Si dice PCI Express: probá la placa de video o el SSD en otra ranura, o poné esa ranura en Gen 4 o Gen 3 en la BIOS.", "If it says PCI Express: try the graphics card or SSD in another slot, or set that slot to Gen 4 or Gen 3 in the BIOS."));
                    break;
                case "red":
                    // "Intel(R) Wi-Fi 6E AX210 160MHz : has determined that..." -> el nombre del adaptador
                    Match na = Regex.Match(Eventos.PrimeraLinea(e, 200), @"^(?:Miniport\s+)?(.+?)(?:\s+:\s|,\s*\{)");
                    string adap = na.Success ? " (" + na.Groups[1].Value.Trim() + ")" : "";
                    a.Titulo = T("DRIVER DEL ADAPTADOR DE RED", "NETWORK ADAPTER DRIVER");
                    a.Que.Add(T("El driver del adaptador de red" + adap + " falló y Windows intentó reiniciarlo: la conexión de ese adaptador (Wi-Fi o cable) se corta, y puede aparecer como desconectado en la pestaña USB. Normalmente vuelve en unos segundos.",
                                "The network adapter driver" + adap + " failed and Windows tried to restart it: that adapter's connection (Wi-Fi or cable) drops, and it may show up as disconnected in the USB tab. It usually comes back in a few seconds."));
                    a.Que.Add(T("¿Es normal? Una vez suelta puede pasar (sobre todo al salir de la suspensión) y es un indicio, no una falla confirmada. Si se repite, no es normal: casi siempre es el driver o el ahorro de energía del adaptador, no tu internet ni el router.",
                                "Is it normal? A single one can happen (especially when waking from sleep) and it is a hint, not a confirmed failure. If it keeps happening, it is not normal: it is usually the driver or the adapter's power saving, not your internet or the router."));
                    a.Probar.Add(T("Actualizá el driver desde la página del fabricante de tu notebook o placa madre, o desde Intel (Intel Driver & Support Assistant) si es un Wi-Fi Intel.", "Update the driver from your laptop or motherboard maker's page, or from Intel (Intel Driver & Support Assistant) if it is an Intel Wi-Fi."));
                    a.Probar.Add(T("Administrador de dispositivos > Adaptadores de red > tu adaptador > Propiedades > Administración de energía: destildá \"Permitir que el equipo apague este dispositivo para ahorrar energía\".", "Device Manager > Network adapters > your adapter > Properties > Power Management: untick \"Allow the computer to turn off this device to save power\"."));
                    a.Probar.Add(T("Opciones de energía > Cambiar la configuración avanzada > Configuración del adaptador inalámbrico > Modo de ahorro de energía: Rendimiento máximo.", "Power Options > Change advanced power settings > Wireless Adapter Settings > Power Saving Mode: Maximum Performance."));
                    a.Probar.Add(T("Fijate si pasa al suspender o reanudar la PC: si es así, es el ahorro de energía del adaptador o un driver viejo.", "Check whether it happens when the PC sleeps or wakes up: if so, it is the adapter's power saving or an old driver."));
                    a.Probar.Add(T("Si el adaptador no vuelve a aparecer: apagá la PC, cortá la fuente (o desenchufala) 30 segundos y prendela. Si se repite así, puede ser la placa mal calzada o fallando.", "If the adapter does not come back: shut the PC down, switch off the power supply (or unplug it) for 30 seconds and turn it on. If it keeps happening like this, the card may be badly seated or failing."));
                    a.Probar.Add(T("Si usás cable y no usás Wi-Fi, podés deshabilitar ese adaptador en el Administrador de dispositivos (el Bluetooth va aparte).", "If you use a cable and no Wi-Fi, you can disable that adapter in Device Manager (Bluetooth is separate)."));
                    break;
                case "disco":
                    a.Titulo = T("ERROR DEL DISCO", "DRIVE ERROR");
                    a.Que.Add(T("Windows tuvo problemas para leer o escribir en un disco. Puede causar tirones, juegos que tardan o archivos dañados.", "Windows had trouble reading or writing a drive. It can cause stutters, slow game loading or damaged files."));
                    if (NivelDe(e, "disco") == Nivel.Amarillo)
                        a.Que.Add(T("Fue un reintento o una demora (Windows lo resolvió): uno suelto, por ejemplo al sacar un pendrive sin expulsarlo, no es grave; si se repite, es un indicio de cable, puerto o disco.", "It was a retry or a delay (Windows handled it): a single one, for example when pulling a USB stick without ejecting it, is not serious; if it repeats, it hints at the cable, port or drive."));
                    a.Probar.Add(T("Mirá la salud del disco con CrystalDiskInfo (está en Apps recomendadas de Brio). Si no dice \"Bueno\", hacé una copia de tus archivos.", "Check the drive health with CrystalDiskInfo (in Brio's Recommended apps). If it does not say \"Good\", back up your files."));
                    a.Probar.Add(T("Si es un disco SATA, cambiá el cable de datos o el puerto de la placa madre.", "If it is a SATA drive, change the data cable or the motherboard port."));
                    a.Probar.Add(T("Si es un SSD NVMe, actualizá su firmware desde la página de la marca.", "If it is an NVMe SSD, update its firmware from the brand's page."));
                    break;
                case "memoria":
                    a.Titulo = T("SIN MEMORIA", "OUT OF MEMORY");
                    a.Que.Add(T("Windows avisó que se está quedando sin memoria virtual (RAM más archivo de paginación): los programas pueden trabarse o cerrarse.", "Windows warned it is running low on virtual memory (RAM plus page file): programs may freeze or close."));
                    foreach (string x in Eventos.Lineas(e)) if (Regex.IsMatch(x, @"\(\d+\)\s*(consumed|consumi)")) a.Que.Add("  " + x);
                    a.Probar.Add(T("Cerrá lo que no uses mientras jugás (pestañas del navegador, programas de fondo).", "Close what you do not use while gaming (browser tabs, background programs)."));
                    a.Probar.Add(T("Dejá el archivo de paginación en automático (no lo desactives).", "Leave the page file on automatic (do not disable it)."));
                    a.Probar.Add(T("Si un programa usa muchísima memoria, puede tener una pérdida: actualizalo o reinstalalo.", "If one program uses a huge amount of memory, it may have a leak: update or reinstall it."));
                    break;
                case "cpu":
                    a.Titulo = T("PROCESADOR LIMITADO", "CPU LIMITED");
                    a.Que.Add(T("El firmware (BIOS) limitó la velocidad del procesador: es un indicio de temperatura o de un límite de energía, y baja los FPS. Si pasa solo al arrancar o unos segundos, no importa.", "The firmware (BIOS) limited the CPU speed: a hint of temperature or a power limit, and it lowers FPS. If it only happens at startup or for a few seconds, it does not matter."));
                    a.Probar.Add(T("Mirá la temperatura del procesador en la pestaña CPU. Si llega al rojo, revisá el cooler y la pasta térmica.", "Check the CPU temperature in the CPU tab. If it reaches red, check the cooler and thermal paste."));
                    a.Probar.Add(T("En notebook: usala enchufada y con el plan de energía en rendimiento.", "On a laptop: keep it plugged in and on a performance power plan."));
                    break;
                case "app":
                    bool colgado = e.Id == 1002;
                    Prop(e, 3, out mod);
                    a.Titulo = colgado ? T("PROGRAMA COLGADO", "PROGRAM HUNG") : T("PROGRAMA CERRADO", "PROGRAM CRASHED");
                    a.Que.Add(colgado ? T(appNom + " dejó de responder y Windows lo cerró.", appNom + " stopped responding and Windows closed it.")
                                      : T(appNom + " se cerró solo por un error.", appNom + " closed by itself because of an error."));
                    if (!colgado && mod != "")
                    {
                        a.Que.Add(T("Falló en: ", "It failed in: ") + mod);
                        string ml = mod.ToLowerInvariant();
                        if (Regex.IsMatch(ml, "^(nvwgf2um|nvd3dum|nvoglv|nvlddmkm|nvgpucomp|nvapi)"))
                            a.Probar.Add(T("Falló en el driver de NVIDIA: reinstalalo limpio con DDU, o probá la versión anterior.", "It failed in the NVIDIA driver: reinstall it cleanly with DDU, or try the previous version."));
                        else if (Regex.IsMatch(ml, "^(atidxx|atiumd|amdxx|amdvlk|amdihk|aticfx)"))
                            a.Probar.Add(T("Falló en el driver de AMD: reinstalalo limpio con DDU, o probá la versión anterior.", "It failed in the AMD driver: reinstall it cleanly with DDU, or try the previous version."));
                        else if (Regex.IsMatch(ml, "^(igd|igc|igxe|ig\\d)"))
                            a.Probar.Add(T("Falló en el driver de video de Intel: actualizalo.", "It failed in the Intel video driver: update it."));
                        else if (Regex.IsMatch(ml, "overlay|discord|rtss|gameoverlayrenderer|obs|nvspcap|medal|overwolf"))
                            a.Probar.Add(T("Falló en un overlay (Discord, Steam, RTSS, OBS, NVIDIA, etc.): apagá ese overlay y probá de nuevo.", "It failed in an overlay (Discord, Steam, RTSS, OBS, NVIDIA, etc.): turn that overlay off and try again."));
                        else if (Regex.IsMatch(ml, "^(d3d|dxgi|dxcore|vulkan)"))
                            a.Probar.Add(T("Falló en DirectX/Vulkan: actualizá el driver de video.", "It failed in DirectX/Vulkan: update the video driver."));
                    }
                    if (Regex.IsMatch((appNom ?? "").ToLowerInvariant(), "win64|shipping|game|\\.exe"))
                        a.Probar.Add(T("Si es un juego: verificá los archivos (Steam: Propiedades > Archivos instalados > Verificar).", "If it is a game: verify the files (Steam: Properties > Installed files > Verify)."));
                    a.Probar.Add(T("Si tenés overclock, undervolt o EXPO/XMP y los juegos se cierran seguido, probá sin eso.", "If you have overclock, undervolt or EXPO/XMP and games close often, try without it."));
                    break;
            }
        }
    }
}
