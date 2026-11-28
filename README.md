<p align="center">
  <img src="assets/ivaro-mark.png" alt="IvaroVolt" height="56">
</p>

<h1 align="center">IvaroVolt</h1>

<p align="center">
  La batería de tu ratón, tus audífonos, tu teclado y tus mandos inalámbricos, junto al reloj de Windows.<br>
  <i>Battery levels of your wireless mouse, headset, keyboard and controllers, right in the Windows taskbar.</i>
</p>

<p align="center">
  <a href="https://github.com/fernandorc021-web/IvaroVolt/releases/latest"><b>⬇️ Descargar / Download</b></a> ·
  <a href="docs/GUIA-DE-USO.md">📘 Guía de uso</a> ·
  <a href="docs/COMO-FUNCIONA.md">🔧 Cómo funciona</a> ·
  <a href="#english">🇬🇧 English</a>
</p>

<p align="center">
  <img src="docs/img/iconos-barra.png" alt="Iconos de IvaroVolt en la barra de tareas">
</p>

---

## Por qué

Los programas de cada fabricante pesan, se abren al iniciar Windows y solo muestran sus propios dispositivos.
IvaroVolt es **un único `.exe`** que muestra todos tus periféricos en la barra de tareas:

- **Un icono por dispositivo**: dibujo del tipo (ratón, audífono, teclado, mando) y el porcentaje. Rayo ⚡ cuando carga
  y «z» cuando el dispositivo está en reposo.
- **Varias marcas en una sola app**: Logitech, Razer, HyperX, WLMOUSE, MCHOSE, mandos de Xbox, PlayStation y GameSir, y
  Bluetooth.
- **Se actualiza sola**: clic derecho → *Buscar actualizaciones…* descarga, verifica e instala la versión nueva.
- **Nada que instalar**: ni Python, ni .NET, ni controladores. Descomprimir y abrir.
- **Lecturas fiables**: filtra los saltos raros de porcentaje que dan muchos periféricos al despertar o al conectar el cable.
- **No molesta en los juegos**: se pausa sola con cualquier juego a pantalla completa, funciona con prioridad baja y en
  modo eficiencia. ~16 ms de CPU por consulta.
- **Privado**: solo se conecta a internet para buscar actualizaciones, y únicamente si lo pides. Sin telemetría, anuncios
  ni cuentas.

| Panel (clic izquierdo) | Ajustes |
|---|---|
| <img src="docs/img/panel.png" alt="Panel de IvaroVolt" width="320"> | <img src="docs/img/ajustes-dispositivos.png" alt="Ajustes de dispositivos" width="460"> |

## Dispositivos compatibles

| Marca | Dispositivos | Estado |
|---|---|---|
| **Logitech** | Ratones y teclados en receptores LIGHTSPEED, Unifying y Bolt (G502 X, G903, PRO X SUPERLIGHT, MX…), dispositivos HID++ por cable, y audífonos G533 / G633 / G635 / G733 / G933 / G935 / G PRO / G PRO X / G PRO X 2 | ✅ Probado (G502 LIGHTSPEED y G935, con G HUB abierto) |
| **Razer** | Ratones HyperSpeed y por cable (Basilisk, Viper, DeathAdder, Naga, Cobra, Pro Click, Orochi…), teclados HyperSpeed (BlackWidow, DeathStalker, Pro Type Ultra) y BlackShark V2 Pro | 🧪 Implementado, pendiente de confirmar |
| **HyperX** | Pulsefire Haste 2 Wireless; audífonos Cloud Flight Wireless, Cloud II Wireless, Cloud II Core Wireless, Cloud III Wireless, Cloud III S Wireless, Cloud Alpha Wireless y Cloud Alpha 2 | 🧪 Implementado, pendiente de confirmar |
| **MCHOSE** | V9 Turbo+ (receptor 2.4 GHz) | ✅ Probado en hardware real |
| **MCHOSE** | V9 Turbo, X9 | 🧪 Implementado |
| **WLMOUSE** | Beast X Pro (receptor 8K o cable) | ✅ Leído en hardware real |
| **WLMOUSE** | Beast X / 8K / Mini / Mini Pro / Max, Sword X, YING, Miao | 🧪 Implementado |
| **Mandos de Xbox** | Por USB, adaptador inalámbrico de Xbox o Bluetooth, con porcentaje exacto (Windows.Gaming.Input; XInput como respaldo) | 🧪 Implementado |
| **Mandos de PlayStation** | DualSense y DualSense Edge (PS5), DualShock 4 (PS4), por USB o Bluetooth* | 🧪 Implementado |
| **Mandos GameSir** | G7 Pro (todas las ediciones), Cyclone 2, Nova Pro, Tarantula Pro y otros modelos con receptor 2.4 GHz | 🧪 Implementado |
| **Bluetooth** | Cualquier dispositivo que muestre su batería en Windows | ✅ Probado (Sony WH-1000XM4) |

Los protocolos de Logitech, Razer, HyperX y de los mandos están documentados por la comunidad y probados en otros
proyectos, pero aún no se han confirmado con IvaroVolt. Si tienes uno, un diagnóstico ayuda mucho (ver abajo).

\* Por Bluetooth, los mandos de PlayStation solo envían la batería cuando un juego o Steam los tiene en modo completo.
IvaroVolt no cambia el modo del mando, porque hacerlo puede dejar sin controles a algunos juegos.

### ¿Tu dispositivo no aparece?

Cada marca usa su propio «idioma» por USB, así que el soporte se añade modelo a modelo. Puedes ayudar en 2 minutos:

1. Con el dispositivo encendido: clic derecho en el icono de IvaroVolt → **Generar diagnóstico…**
2. Abre una [solicitud de soporte](https://github.com/fernandorc021-web/IvaroVolt/issues/new/choose) y adjunta el archivo
   que aparece en el Escritorio.

El diagnóstico solo contiene la lista de dispositivos USB/Bluetooth y los bytes intercambiados con ellos.

## Instalación

1. Descarga `IvaroVolt-v….zip` de la [última versión](https://github.com/fernandorc021-web/IvaroVolt/releases/latest).
2. Descomprímelo en una carpeta fija (por ejemplo `Documentos\IvaroVolt`) y abre `IvaroVolt.exe`.
3. Si Windows avisa («Windows protegió su PC»), pulsa **Más información → Ejecutar de todas formas**.
   Sale porque el programa no está firmado con un certificado de pago.
4. Los iconos aparecen junto al reloj. En Windows 11, si no se ven, haz clic en la flecha **^** y arrástralos a la barra.

Requisitos: Windows 10 u 11 de 64 bits. Todo lo demás está en la [guía de uso](docs/GUIA-DE-USO.md).

> ¿Venías de **IvaroHub** (el nombre anterior)? IvaroVolt importa tus ajustes y tu «iniciar con Windows» la primera vez
> que lo abres. Cierra IvaroHub antes y, si quieres, borra su `.exe`.

## Qué puede saber y qué no

| | Lo informa | No lo informa |
|---|---|---|
| **Cargando** | Logitech, Razer, HyperX, MCHOSE (si contesta mientras carga), WLMOUSE por cable, mandos al enchufar el cable | Bluetooth (Windows no lo da) |
| **En reposo** | El receptor dice que el dispositivo no contesta | — |
| **Apagado** | — | Ningún receptor distingue «apagado» de «dormido»: ambos son «no lo oigo» |

## Compilar

Requiere el [SDK de .NET 10](https://dotnet.microsoft.com/download).

```powershell
dotnet publish IvaroVolt.csproj -c Release -o dist    # dist\IvaroVolt.exe, autocontenido
dotnet run --project tests -c Release                 # pruebas sin hardware
```

Estructura, protocolos y cómo añadir un dispositivo nuevo: [Cómo funciona](docs/COMO-FUNCIONA.md).
¿Quieres colaborar? Lee [CONTRIBUTING.md](CONTRIBUTING.md).

## Créditos

Los formatos de los mensajes de batería se basan en la documentación y la ingeniería inversa publicadas por la comunidad:
[Solaar](https://github.com/pwr-Solaar/Solaar) (Logitech HID++),
[OpenRazer](https://github.com/openrazer/openrazer) (Razer),
[HeadsetControl](https://github.com/Sapd/HeadsetControl) y
[HyperHeadset](https://github.com/LennardKittner/HyperHeadset) (audífonos),
[HaloBattery](https://github.com/HeyOkay/HaloBattery),
[mouse-battery-tray](https://github.com/TristanSibug/mouse-battery-tray),
[Wedgu](https://github.com/unioneon/Wedgu),
[mouse-gauge](https://github.com/djnawara/mouse-gauge),
[MCHOSE_Battery_Tray](https://github.com/BlastOff313/MCHOSE_Battery_Tray) y
[mchose-v9](https://github.com/NicolasBonnefont/mchose-v9). El código de IvaroVolt es propio.

---

<a id="english"></a>
## 🇬🇧 English

**IvaroVolt** shows the battery level of wireless mice, headsets, keyboards and game controllers as tray icons on the
Windows taskbar: a small device drawing with the percentage below, a ⚡ while charging and a «z» while the device sleeps.

- **Single self-contained `.exe`**, no installer, no Python/.NET/drivers. Windows 10/11 x64.
- **Brands**: Logitech (LIGHTSPEED / Unifying / Bolt receivers and G headsets, HID++ 2.0), Razer (HyperSpeed mice,
  keyboards, BlackShark V2 Pro), HyperX (Pulsefire Haste 2, Cloud II / III / III S / Alpha wireless), MCHOSE V9 Turbo+,
  WLMOUSE, Xbox controllers (exact % via Windows.Gaming.Input), PlayStation DualSense / DualShock 4, GameSir pads, and
  any Bluetooth device whose battery Windows knows.
- **Built-in updater**: right-click → *Buscar actualizaciones…* downloads, verifies (SHA-256) and installs the new version.
- **Game friendly**: pauses all device queries while a fullscreen or borderless-fullscreen app is in the foreground,
  runs at below-normal priority with Windows 11 EcoQoS (efficiency mode). ~16 ms CPU per query.
- **Private**: no network access except an update check you trigger (or opt into). No telemetry.
- **Settings window**: rename devices, change their icon type, hide them from the taskbar.

**Download** the latest `IvaroVolt-v….zip` from [Releases](https://github.com/fernandorc021-web/IvaroVolt/releases/latest),
unzip and run `IvaroVolt.exe` (Windows SmartScreen: *More info → Run anyway*). The UI is in Spanish.

**Device not supported?** Right-click the tray icon → *Generar diagnóstico…* (generate diagnostic) and attach the text
file from your Desktop to a [support request](https://github.com/fernandorc021-web/IvaroVolt/issues/new/choose).

**Build**: .NET 10 SDK, `dotnet publish IvaroVolt.csproj -c Release -o dist`. Technical docs (Spanish):
[docs/COMO-FUNCIONA.md](docs/COMO-FUNCIONA.md).

---

<sub>Creado por Fernando · © 2026 Fernando · <a href="LICENSE">Licencia</a></sub>
