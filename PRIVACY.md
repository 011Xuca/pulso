# Política de privacidad / Privacy policy

**Pulso** (en la Microsoft Store: **Pulso Monitor**), de Xuca. Última actualización / Last updated: 2026-12-21.

[Español](#español) · [English](#english)

## Español

Pulso es una app de Windows que monitorea tu PC. Funciona en tu computadora y **no envía tus datos a nadie**.

### Qué datos usa y dónde quedan
- **Lee, solo para mostrártelo:** sensores de hardware (temperaturas, uso, vatios, discos y su SMART), el visor de eventos de Windows, los aparatos USB conectados, el estado de tu conexión (placa y señal Wi-Fi) y cuántos datos usás, los nombres de los procesos y los títulos de las ventanas que pasan al frente (para avisarte cuando algo le saca el foco a un juego) y el rendimiento del juego que estés usando.
- **Lo que guarda queda en tu PC**, en la carpeta `Documentos\Pulso` (registros, ajustes y reportes de sesión). Esos archivos pueden incluir nombres de programas y títulos de ventanas. Podés borrarlos cuando quieras.
- No hay cuenta, publicidad, análisis de uso ni telemetría.

### Conexiones a internet
- **Latencia:** hace pings (paquetes ICMP) a `1.1.1.1` (Cloudflare), a `8.8.8.8` (Google) y a tu router para medir tu conexión. Esos servicios ven tu dirección IP como la de cualquier ping; Pulso no les manda otra cosa.
- **Actualizaciones:** la versión de la Microsoft Store no consulta actualizaciones (las hace la Store). La versión de GitHub o winget consulta una vez al abrir la API pública de GitHub (`api.github.com`) para saber si hay una versión nueva, y descarga la actualización desde GitHub si la aceptás.
- **Prueba de velocidad:** solo cuando tocás "Probar velocidad", Pulso baja y sube datos de prueba de `speed.cloudflare.com` (Cloudflare; si limita la bajada, baja archivos de prueba públicos de `cachefly.cachefly.net` o `proof.ovh.net`) y consulta `ipwho.is` (o, si no responde, `ipapi.co`) para mostrarte desde qué ciudad y proveedor sale tu internet. Esos servicios ven tu dirección IP como en cualquier visita. El resultado solo se muestra en pantalla y no se guarda.
- **DNS:** solo cuando abrís la ventana DNS, Pulso les hace consultas de sitios conocidos (google.com, youtube.com, etc.) a Cloudflare, Google, OpenDNS y al DNS que ya tenés, para medir cuánto tardan. La versión de la Microsoft Store solo los mide. En la de GitHub o winget, si confirmás un cambio, Windows pasa a mandarle todas tus consultas DNS al que elegiste, con la política de privacidad de ese servicio. El DNS anterior queda anotado en los ajustes para volver atrás.
- **Enlaces:** los botones que abren Ko-fi, GitHub, xuca.app o pawnio.eu abren tu navegador solo cuando los tocás.

### Permisos
La versión de la Microsoft Store no pide permisos de administrador. La de GitHub o winget los pide al abrir (se puede apagar en Ajustes), porque hacen falta para medir los FPS, leer algunos sensores y cambiar el DNS. "Iniciar con Windows" es opcional y crea una tarea programada solo si lo activás.

### Copiar reporte
Los botones "Copiar" ponen texto en tu portapapeles solo cuando los tocás. Intentan sacar tu nombre de usuario, el nombre de la PC y tu carpeta de usuario antes de copiar; revisá el texto antes de compartirlo.

### Menores
Pulso no recopila datos de nadie, tampoco de menores.

### Cambios y contacto
Si esta política cambia, se actualiza acá con su fecha. Consultas: https://github.com/011Xuca/pulso/issues

## English

Pulso is a Windows app that monitors your PC. It runs on your computer and **does not send your data to anyone**.

### What data it uses and where it stays
- **It reads, only to show it to you:** hardware sensors (temperatures, load, watts, disks and their SMART data), the Windows event log, connected USB devices, the state of your connection (adapter and Wi-Fi signal) and how much data you use, the names of processes and the titles of windows that come to the front (to warn you when something takes focus away from a game), and the performance of the game you are using.
- **What it saves stays on your PC**, in the `Documents\Pulso` folder (logs, settings and session reports). Those files can include program names and window titles. You can delete them whenever you want.
- There is no account, advertising, usage analytics or telemetry.

### Internet connections
- **Latency:** it sends pings (ICMP packets) to `1.1.1.1` (Cloudflare), `8.8.8.8` (Google) and your router to measure your connection. Those services see your IP address like any ping; Pulso sends them nothing else.
- **Updates:** the Microsoft Store version does not check for updates (the Store does). The GitHub or winget version checks once on startup the public GitHub API (`api.github.com`) to see if there is a new version, and downloads the update from GitHub if you accept it.
- **Speed test:** only when you click "Test speed", Pulso downloads and uploads test data from `speed.cloudflare.com` (Cloudflare; if it limits the download, it downloads public test files from `cachefly.cachefly.net` or `proof.ovh.net`) and queries `ipwho.is` (or, if it does not answer, `ipapi.co`) to show you which city and provider your internet comes from. Those services see your IP address like on any visit. The result is only shown on screen and is not saved.
- **DNS:** only when you open the DNS window, Pulso sends queries for well-known sites (google.com, youtube.com, etc.) to Cloudflare, Google, OpenDNS and the DNS you already have, to measure how long they take. The Microsoft Store version only times them. In the GitHub or winget version, if you confirm a change, Windows will send all your DNS queries to the one you chose, under that service's privacy policy. The previous DNS is saved in the settings so you can undo it.
- **Links:** the buttons that open Ko-fi, GitHub, xuca.app or pawnio.eu open your browser only when you click them.

### Permissions
The Microsoft Store version does not ask for administrator rights. The GitHub or winget version asks for them on startup (you can turn that off in Settings), because they are needed to measure FPS, read some sensors and change the DNS. "Start with Windows" is optional and creates a scheduled task only if you turn it on.

### Copy report
The "Copy" buttons put text on your clipboard only when you click them. They try to remove your user name, the PC name and your user folder before copying; check the text before sharing it.

### Children
Pulso does not collect data from anyone, including children.

### Changes and contact
If this policy changes, it is updated here with its date. Questions: https://github.com/011Xuca/pulso/issues
