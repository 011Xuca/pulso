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
- **Requisitos de sistema:** Windows 10 2004 o posterior, 64 bits. No pide permisos de administrador.

## Clasificación por edades (cuestionario IARC)
Es una herramienta: sin violencia, sin contenido sexual, sin lenguaje fuerte, sin compras, sin juegos de azar, sin chat ni contenido de usuarios, sin ubicación, sin recopilación de datos personales. Sí accede a internet (pings), y eso no afecta la clasificación. Debería salir apta para todo público; contestá lo que sea verdad si algo cambia.

## Ficha en español (Spanish)

**Nombre:** Pulso Monitor

**Descripción corta:** Monitoreo integral de tu PC desde la bandeja: red, USB, rendimiento en juegos, errores de Windows y hardware. Te dice qué pasó y qué probar.

**Descripción:**
```
Pulso Monitor vigila tu PC desde la bandeja del sistema (al lado del reloj) y, cuando algo falla, te dice qué pasó y qué probar.

• Red y latencia: ping en vivo, promedio, variación (jitter), paquetes perdidos y ping al router. Avisa cuando se corta internet o sube el ping. Tiene prueba de velocidad, consumo de datos con límite mensual y medición de DNS, con los pasos para cambiarlo en Windows.
• USB: te dice qué aparato se desconectó (mouse, teclado, auriculares, Bluetooth...) y si volvió solo.
• Rendimiento en juegos: overlay encima del juego con el uso de procesador, placa de video y memoria, y la temperatura de la placa de video. Avisa cuando algo le saca el foco al juego.
• Errores de Windows: pantallazos azules explicados, apagados inesperados, reinicios del driver de video, errores de disco y de hardware, y programas que se cierran solos.
• Hardware: uso de procesador y memoria; uso y temperatura de la placa de video; temperatura y salud estimada de los discos (según lo que informe cada uno).
• Grabador de sesión: mide unos minutos de uso real (o graba solo cuando abrís un juego, si lo activás) y arma un reporte con el cuello de botella y qué conviene hacer.
• Semáforo: verde = OK, amarillo = posible falla, rojo = falla. En Ajustes → Avisos elegís de qué te avisa.

Gratis, sin anuncios, sin cuenta y sin telemetría: tus registros se guardan en tu PC.

Importante: esta versión no pide permisos de administrador. Por eso no mide los FPS, no lee la temperatura real del procesador, su voltaje ni los ventiladores de la placa madre, y no cambia el DNS por su cuenta. Funciona en Windows 10 (versión 2004 o posterior) y Windows 11.
```

**Características (una por línea):**
- Latencia, jitter y pérdida de paquetes en vivo, con avisos cuando se corta internet.
- Diagnóstico de red (tu red o tu proveedor), Wi-Fi, tráfico en vivo y prueba de velocidad.
- Consumo de datos con límite mensual.
- Mide los DNS y te dice cómo cambiarlos en Windows.
- Detecta qué aparato USB se desconectó y si volvió.
- Overlay encima del juego con uso de procesador, placa de video y memoria.
- Explica pantallazos azules, apagados inesperados y errores de disco o de video.
- Uso de procesador y memoria, temperatura de la placa de video y salud de los discos.
- Reporte de sesión con el cuello de botella y qué hacer.
- Avisos con semáforo que podés personalizar.
- Gratis, sin cuenta y sin telemetría.

**Palabras de búsqueda (máx. 7, 30 caracteres cada una):** monitor de pc, overlay para juegos, prueba de velocidad, ping, latencia, errores de windows, hardware

**Novedades de esta versión (1.0.9):** Clic derecho en el ícono de la bandeja: batería de tus dispositivos, RAM y tráfico en vivo. Esta versión nunca pide permisos de administrador, y las pestañas aclaran qué datos no puede leer.

## Ficha en inglés (English)

**Name:** Pulso Monitor

**Short description:** All-in-one PC monitoring from the tray: network, USB, game performance, Windows errors and hardware. It tells you what happened and what to try.

**Description:**
```
Pulso Monitor watches your PC from the system tray (next to the clock) and, when something goes wrong, tells you what happened and what to try.

• Network and latency: live ping, average, variation (jitter), lost packets and ping to your router. It warns you when the internet drops or the ping goes up. It has a speed test, data usage with a monthly limit and DNS timing, with the steps to change it in Windows.
• USB: tells you which device disconnected (mouse, keyboard, headset, Bluetooth...) and whether it came back on its own.
• Game performance: an overlay on top of the game with processor, graphics card and memory usage, and the graphics card temperature. It warns you when something takes focus away from the game.
• Windows errors: explained blue screens, unexpected shutdowns, video driver resets, disk and hardware errors, and programs that close by themselves.
• Hardware: processor and memory usage; graphics card usage and temperature; drive temperature and estimated health (depending on what each drive reports).
• Session recorder: measures a few minutes of real use (or records on its own when you open a game, if you turn it on) and builds a report with the bottleneck and what to do.
• Traffic light: green = OK, yellow = possible failure, red = failure. In Settings → Alerts you choose what it warns you about.

Free, no ads, no account and no telemetry: your logs are saved on your PC.

Important: this version never asks for administrator rights. Because of that it does not measure FPS, read the real CPU temperature, its voltage or the motherboard fans, or change the DNS on its own. It works on Windows 10 (version 2004 or later) and Windows 11.
```

**Features (one per line):**
- Live latency, jitter and packet loss, with alerts when the internet drops.
- Network diagnosis (your network or your provider), Wi-Fi, live traffic and a speed test.
- Data usage with a monthly limit.
- DNS timing, with the steps to change it in Windows.
- Detects which USB device disconnected and whether it came back.
- Overlay on top of the game with processor, graphics card and memory usage.
- Explains blue screens, unexpected shutdowns and disk or video errors.
- Processor and memory usage, graphics card temperature and drive health.
- Session report with the bottleneck and what to do.
- Traffic-light alerts you can customize.
- Free, no account, no telemetry.

**Search terms (max 7, 30 characters each):** game overlay, speed test, hardware monitor, bluescreen, game performance, ping test, pc health

**What's new in this version (1.0.9):** Right-click the tray icon: your devices' battery, RAM and live traffic. This version never asks for administrator rights, and the tabs say which data it cannot read.

## Notes for certification (en inglés, máx. 2000 caracteres; pegar tal cual)
```
Pulso Monitor is a free PC monitoring tool that lives in the notification area. To test: install and click the tray icon to open the window; right-click it for the quick panel. Tabs: Network, USB, Performance, Errors, CPU, GPU, Memory, Disks, Session. The Settings button holds Alerts, Tabs, Language, Theme and the optional "Start with Windows" (a scheduled task with normal user rights, created only if enabled).

CHANGED SINCE THE LAST REVIEW (10.6.3): allowElevation was removed from the manifest. The packaged app always runs as a standard user and never requests elevation. FPS, the real CPU temperature and changing the DNS are not available in this version; the affected tabs and the description say so. Those tabs have a "Learn more" button that opens the product page (https://xuca.app/pulso), which also hosts the non-Store build. The app itself downloads and installs nothing.

Restricted capability: runFullTrust, because the app is a desktop (.NET Framework 4.8 WinForms) application.

No kernel driver is bundled or installed.

Network: ICMP pings to 1.1.1.1, 8.8.8.8 and the default gateway. Self-update is disabled when packaged. The optional "Test speed" button, only on click, transfers test data with speed.cloudflare.com (or cachefly.cachefly.net / proof.ovh.net) and queries ipwho.is (or ipapi.co) for the city and provider; nothing is saved. The "DNS" window only times queries to public DNS servers and explains how to change it in Windows Settings. Data stays local in Documents\Pulso. Privacy policy: https://github.com/011Xuca/pulso/blob/main/PRIVACY.md

Donations: a button opens the developer's Ko-fi page in the browser. It sells nothing and unlocks no features; there are no in-app purchases.
```

## Rechazos por allowElevation (10/12/2026 y 21/12/2026)
Microsoft negó dos veces `allowElevation` (política **10.6.3 Capabilities**), primero en la 1.0.6 y después en la 1.0.7. Desde la 1.0.9 el paquete de la Store no la declara y Pulso no se eleva nunca ahí (`SinElevar` en `src/Admin.cs`). No volver a agregarla al manifiesto.

La política **10.1.5** no deja que una app promocione productos que se consiguen fuera de la Store. Por eso el botón de las pestañas dice **Más información** y abre `https://xuca.app/pulso`, sin pedir que instalen la versión de GitHub. La diferencia entre las dos versiones se explica en la página (`web/faq.json`).

## Capturas de pantalla
Hacen falta al menos 1 (recomendado 4 a 6), PNG, de 1366×768 o más (lo ideal es 1920×1080). Qué mostrar, en este orden:
1. Pestaña Red con la latencia en vivo.
2. Pestaña Errores con un aviso explicado y el semáforo.
3. Overlay encima de un juego (sin FPS: la versión de la Store no los mide).
4. Pestaña GPU con la temperatura. No usar la de CPU sacada como administrador: muestra datos que la versión de la Store no tiene.
5. Pestaña Sesión con el veredicto de una línea y el reporte.
6. Ajustes → Avisos.
Sacalas en tema oscuro y con zoom de pantalla en 100 % para que se lean bien. Antes de subirlas, revisá que no se vea tu usuario de Windows, nombres de ventanas ni rutas personales.
