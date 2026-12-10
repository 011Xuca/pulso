# Ficha de Pulso Monitor en la Microsoft Store

Textos listos para pegar en Partner Center, y los pasos que quedan. La parte técnica (nombre del paquete, publicador) ya está en `packaging/msix/AppxManifest.xml`.

## Datos del producto
- **Nombre reservado:** Pulso Monitor (tipo: MSIX or PWA app)
- **Package/Identity/Name:** `Xuca.PulsoMonitor`
- **Publisher display name:** `Xuca`
- **Store ID:** `9P430WVKTG5J`
- **Precio:** gratis. **Sistema:** Windows 10 versión 2004 (build 19041) o posterior, y Windows 11, x64.

## Paso a paso que queda
1. **Probar la app** compilada y subir la versión a 1.0.5 (`Version` en `src/App.cs` y `app.manifest`).
2. **Commit, push y un Release** con el tag `v1.0.5`: el workflow arma `Pulso.msix` y lo sube al Release.
3. **Política de privacidad:** `PRIVACY.md` tiene que estar en la rama `main` para que exista este enlace: `https://github.com/011Xuca/pulso/blob/main/PRIVACY.md`
4. En Partner Center: **Start submission** → Pricing and availability, Properties, Age ratings, **Packages** (subir `Pulso.msix`), Store listings (abajo) y Notes for certification.
5. Los secretos `PARTNER_CENTER_*` son opcionales: sirven para que las versiones siguientes se envíen solas. El primer envío es a mano.

## Properties
- **Categoría:** Utilities & tools (Utilidades y herramientas).
- **Política de privacidad (URL):** el enlace del paso 3.
- **Sitio web:** `https://xuca.app/pulso`
- **Soporte:** `https://github.com/011Xuca/pulso/issues`
- **Requisitos de sistema:** Windows 10 2004 o posterior, 64 bits. Algunas funciones piden permisos de administrador (Pulso los pide solo cuando hacen falta).

## Clasificación por edades (cuestionario IARC)
Es una herramienta: sin violencia, sin contenido sexual, sin lenguaje fuerte, sin compras, sin juegos de azar, sin chat ni contenido de usuarios, sin ubicación, sin recopilación de datos personales. Sí accede a internet (pings), y eso no afecta la clasificación. Debería salir apta para todo público; contestá lo que sea verdad si algo cambia.

## Ficha en español (Spanish)

**Nombre:** Pulso Monitor

**Descripción corta:** Monitoreo integral de tu PC desde la bandeja: red, USB, rendimiento en juegos, errores de Windows y hardware. Te dice qué pasó y qué probar.

**Descripción:**
```
Pulso Monitor vigila tu PC desde la bandeja del sistema (al lado del reloj) y, cuando algo falla, te dice qué pasó y qué probar.

• Red y latencia: ping en vivo, promedio, variación (jitter), paquetes perdidos y ping al router. Avisa cuando se corta internet o sube el ping. Tiene prueba de velocidad, consumo de datos con límite mensual y medición de DNS (lo cambia solo si lo confirmás).
• USB: te dice qué aparato se desconectó (mouse, teclado, auriculares, Bluetooth...) y si volvió solo.
• Rendimiento en juegos: overlay encima del juego con FPS, 1 % y 0.1 % low, frametime y temperaturas. Avisa cuando algo le saca el foco al juego.
• Errores de Windows: pantallazos azules explicados, apagados inesperados, reinicios del driver de video, errores de disco y de hardware, y programas que se cierran solos.
• Hardware: procesador, placa de video, memoria y discos (temperatura, uso, salud estimada y SMART).
• Grabador de sesión: mide unos minutos de uso real (o graba solo cuando abrís un juego, si lo activás) y arma un reporte con el cuello de botella y qué conviene hacer.
• Semáforo: verde = OK, amarillo = posible falla, rojo = falla. En Ajustes → Avisos elegís de qué te avisa.

Gratis, sin anuncios, sin cuenta y sin telemetría: tus registros se guardan en tu PC.

Importante: Pulso abre sin permisos de administrador. Las temperaturas, los vatios, la salud de los discos, los FPS y el cambio de DNS los necesitan: esas pestañas lo avisan y tienen un botón para reiniciar Pulso como administrador. La temperatura y los vatios reales del procesador pueden requerir PawnIO, un driver gratuito y opcional que Pulso no instala. Funciona en Windows 10 (versión 2004 o posterior) y Windows 11.
```

**Características (una por línea):**
- Latencia, jitter y pérdida de paquetes en vivo, con avisos cuando se corta internet.
- Diagnóstico de red (tu red o tu proveedor), Wi-Fi, tráfico en vivo y prueba de velocidad.
- Consumo de datos con límite mensual.
- Mide los DNS, y los cambia solo si lo confirmás (con vuelta atrás).
- Detecta qué aparato USB se desconectó y si volvió.
- Overlay de FPS, 1 % y 0.1 % low y temperaturas encima del juego.
- Explica pantallazos azules, apagados inesperados y errores de disco o de video.
- Temperatura, uso y salud de procesador, placa de video, memoria y discos.
- Reporte de sesión con el cuello de botella y qué hacer.
- Avisos con semáforo que podés personalizar.
- Gratis, sin cuenta y sin telemetría.

**Palabras de búsqueda (máx. 7, 30 caracteres cada una):** monitor de pc, overlay fps, temperatura cpu, ping, latencia, errores de windows, hardware

**Novedades de esta versión (1.0.7):** Clic derecho en el ícono de la bandeja: batería de tus dispositivos, RAM y tráfico en vivo. Y Pulso ya abre sin permisos de administrador: los pide solo en las pestañas que los necesitan, con un botón.

## Ficha en inglés (English)

**Name:** Pulso Monitor

**Short description:** All-in-one PC monitoring from the tray: network, USB, game performance, Windows errors and hardware. It tells you what happened and what to try.

**Description:**
```
Pulso Monitor watches your PC from the system tray (next to the clock) and, when something goes wrong, tells you what happened and what to try.

• Network and latency: live ping, average, variation (jitter), lost packets and ping to your router. It warns you when the internet drops or the ping goes up. It has a speed test, data usage with a monthly limit and DNS timing (it only changes it if you confirm).
• USB: tells you which device disconnected (mouse, keyboard, headset, Bluetooth...) and whether it came back on its own.
• Game performance: an overlay on top of the game with FPS, 1% and 0.1% lows, frametime and temperatures. It warns you when something takes focus away from the game.
• Windows errors: explained blue screens, unexpected shutdowns, video driver resets, disk and hardware errors, and programs that close by themselves.
• Hardware: processor, graphics card, memory and disks (temperature, load, estimated health and SMART).
• Session recorder: measures a few minutes of real use (or records on its own when you open a game, if you turn it on) and builds a report with the bottleneck and what to do.
• Traffic light: green = OK, yellow = possible failure, red = failure. In Settings → Alerts you choose what it warns you about.

Free, no ads, no account and no telemetry: your logs are saved on your PC.

Important: Pulso opens without administrator rights. Temperatures, watts, drive health, FPS and changing the DNS need them: those tabs say so and have a button to restart Pulso as administrator. The real CPU temperature and watts may require PawnIO, a free, optional driver that Pulso does not install. It works on Windows 10 (version 2004 or later) and Windows 11.
```

**Features (one per line):**
- Live latency, jitter and packet loss, with alerts when the internet drops.
- Network diagnosis (your network or your provider), Wi-Fi, live traffic and a speed test.
- Data usage with a monthly limit.
- DNS timing, with an optional change you confirm and can undo.
- Detects which USB device disconnected and whether it came back.
- FPS, 1% and 0.1% low and temperature overlay on top of the game.
- Explains blue screens, unexpected shutdowns and disk or video errors.
- Temperature, load and health of processor, graphics card, memory and disks.
- Session report with the bottleneck and what to do.
- Traffic-light alerts you can customize.
- Free, no account, no telemetry.

**Search terms (max 7, 30 characters each):** fps overlay, cpu temperature, hardware monitor, bluescreen, game performance, ping test, pc health

**What's new in this version (1.0.7):** Right-click the tray icon: your devices' battery, RAM and live traffic. And Pulso now opens without administrator rights: it asks only in the tabs that need them, with a button.

## Notes for certification (en inglés, máx. 2000 caracteres; pegar tal cual)
```
Pulso Monitor is a free PC monitoring tool that lives in the notification area. To test: install and click the tray icon to open the window (no UAC prompt at launch); right-click it for the quick panel. Tabs: Network, USB, Performance, Errors, CPU, GPU, Memory, Disks, Session. The Settings button holds Alerts, Tabs, Language, Theme and the optional "Start with Windows" (it creates a scheduled task only if enabled).

Restricted capabilities:
- runFullTrust: the app is a desktop (.NET Framework 4.8 WinForms) application.
- allowElevation: the app runs as a standard user (asInvoker). It relaunches elevated (standard UAC prompt) only when the user clicks "Restart as administrator" in the hardware, Performance or Session tabs, or confirms a DNS change: hardware sensors, drive SMART, FPS (ETW) and netsh need it. See the restricted capability justification.

The app does not install or bundle any kernel driver. The sensor library can use PawnIO (a free, signed, open source driver) if the user installed it; the app only shows a link and never downloads or installs it.

Network: ICMP pings to 1.1.1.1, 8.8.8.8 and the user's default gateway to measure latency. The self-update code is disabled when the app runs packaged (the Store updates it). The only other traffic is the optional "Test speed" button, which only on click downloads and uploads test data from speed.cloudflare.com (or public test files from cachefly.cachefly.net / proof.ovh.net) and queries ipwho.is (or ipapi.co) for the user's city and provider; nothing is saved. The "DNS" window times queries to public DNS servers and changes the adapter's DNS (netsh) only after the user confirms; it can be restored there. Data stays local in Documents\Pulso. Privacy policy: https://github.com/011Xuca/pulso/blob/main/PRIVACY.md

Donations: a button opens the developer's Ko-fi page in the browser for voluntary support. It sells nothing and unlocks no features; there are no in-app purchases.
```

## Reconsideración de allowElevation (rechazo del 10/12/2026)
El primer envío (1.0.6) falló por la política **10.6.3 Capabilities**: Microsoft negó `allowElevation`. Para pedir que lo reconsideren hay que mandar información **nueva o ampliada**: por qué hace falta, qué alternativas se probaron, cómo se limita al mínimo, qué salvaguardas hay y una declaración de que solo se usa para eso.

Lo nuevo de verdad es la 1.0.7: Pulso abre **sin administrador** y lo pide solo cuando hace falta (botón **Reiniciar como administrador** en las pestañas que lo necesitan). Se reenvía con el paquete 1.0.7. El texto va en el campo de justificación de la capacidad restringida (Submission options → Restricted capabilities). Máx. 2000 caracteres; pegar tal cual:
```
WHY: Pulso is a hardware/game diagnostics tool. Some features read data Windows only exposes to administrators: CPU/motherboard sensors (MSR, SMBus, Super I/O via LibreHardwareMonitor), drive SMART/NVMe health (DeviceIoControl on \.\PhysicalDriveN) and FPS/frametime (a real-time ETW session on the DXGI and D3D9 providers; StartTrace needs admin). Changing the DNS (netsh) also needs it.

NEW SINCE THE LAST SUBMISSION (v1.0.7): the app now runs as a standard user (asInvoker) and only asks for elevation when the user wants a feature that needs it. Network, USB, Windows errors and the tray panel work without it. The tabs that need it show why, with a "Restart as administrator" button; DNS asks before changing. In the Store version it never elevates on its own: only after a click, or if the user turns on "Always open as administrator" or "Start with Windows" (both off by default).

ALTERNATIVES: 1) Standard user only: the hardware tabs and FPS overlay are empty, and they are the core of the app. 2) A SYSTEM service: needs other restricted capabilities and keeps privileged code running all the time; elevating the app on demand is a smaller surface. 3) Performance Log Users group: needs admin plus a sign-out and covers only ETW.

LEAST PRIVILEGE: elevation is always the standard UAC prompt after a user click, never silent. No service, no kernel driver bundled or installed, no listening sockets, no code download (self-update is off when packaged). DNS values are validated as IP addresses, with one-click restore. HKLM is read-only. "Start with Windows" is off by default and creates one scheduled task, Pulso_Inicio.

SAFEGUARDS: no remote input, no telemetry, public source (github.com/011Xuca/pulso).

ASSURANCE: elevation is used only for the purposes above; the app writes only to Documents\Pulso, the Pulso_Inicio task when enabled, and the DNS of the adapter the user confirms.
```

## Capturas de pantalla
Hacen falta al menos 1 (recomendado 4 a 6), PNG, de 1366×768 o más (lo ideal es 1920×1080). Qué mostrar, en este orden:
1. Pestaña Red con la latencia en vivo.
2. Pestaña Errores con un aviso explicado y el semáforo.
3. Overlay de FPS encima de un juego.
4. Pestaña CPU/GPU con temperaturas.
5. Pestaña Sesión con el veredicto de una línea y el reporte.
6. Ajustes → Avisos.
Sacalas en tema oscuro y con zoom de pantalla en 100 % para que se lean bien. Antes de subirlas, revisá que no se vea tu usuario de Windows, nombres de ventanas ni rutas personales.
