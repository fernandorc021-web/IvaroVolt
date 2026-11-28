# Cómo funciona IvaroVolt por dentro

Este documento explica la arquitectura, los protocolos de cada dispositivo y las decisiones de diseño.
Para el uso diario, mira la [guía de uso](GUIA-DE-USO.md).

---

## Resumen

IvaroVolt es una aplicación de bandeja para Windows escrita en **C# / .NET 10 con WinForms**.
Habla directamente con los receptores USB mediante la API HID de Windows (`hid.dll`, `setupapi.dll`, `kernel32.dll`)
por P/Invoke, sin librerías externas ni controladores. Se publica como un único `.exe` autocontenido: el runtime de .NET
va dentro, así que el usuario no instala nada.

```
           ┌────────────────────── Hilo de interfaz (WinForms) ──────────────────────┐
           │  TrayApp ── NotifyIcon por dispositivo ── DevicePanel ── menú contextual │
           │     ▲                     ▲                                              │
           │     │ Updated / LowBattery (SynchronizationContext.Post)                 │
           └─────┼─────────────────────┼──────────────────────────────────────────────┘
                 │                     │
           ┌─────┴─────────────────────┴───── Hilo "BatteryMonitor" ─────────────────┐
           │  BatteryMonitor: bucle de consulta → filtro de lecturas → avisos         │
           │      │                                                                    │
           │      ├── WlmouseProvider   ── HidChannel (feature reports)                │
           │      ├── MchoseProvider    ── HidChannel (output/input reports)           │
           │      └── BluetoothProvider ── SetupAPI (propiedades de dispositivo)       │
           └──────────────────────────────────────────────────────────────────────────┘
                 ▲
     DeviceWatcher (WM_DEVICECHANGE) y reanudación tras suspensión → RefreshNow()
```

## Estructura del código

| Archivo | Responsabilidad |
|---|---|
| `src/Program.cs` | Punto de entrada: instancia única (mutex), modo `--diag`, arranque de la bandeja. |
| `src/Native/Win32.cs` | Declaraciones P/Invoke de Windows. |
| `src/Native/Hid.cs` | Enumeración de colecciones HID (`Hid.Enumerate`) y E/S con ellas (`HidChannel`). |
| `src/Devices/*.cs` | Un *proveedor* por familia de dispositivos. Cada uno traduce bytes a `BatteryReading`. |
| `src/Core/BatteryMonitor.cs` | Bucle de consulta, filtro de lecturas, estado por dispositivo y avisos de batería baja. |
| `src/Core/Settings.cs` | Ajustes en JSON, personalización por dispositivo e inicio con Windows (clave `Run` del registro). |
| `src/Core/Performance.cs` | Modo eficiencia y detección de pantalla completa. |
| `src/Core/Diagnostics.cs` | Informe de diagnóstico. |
| `src/UI/*.cs` | Iconos de bandeja, panel emergente, ventana de ajustes y vigilancia de dispositivos. |
| `tests/Program.cs` | Pruebas sin hardware. |
| `tools/make-icon.ps1` | Genera el icono de la app a partir del logo de la marca. |

---

## 1. Descubrir dispositivos: colecciones HID

Un receptor USB no es "un dispositivo" para Windows: expone varias **colecciones HID**, cada una con su página de uso
(*usage page*) y uso (*usage*). Por ejemplo, un receptor de ratón suele tener una colección de ratón (`0001:0002`),
una de teclas multimedia y una o más de **fabricante** (páginas `FF00`–`FFFF`), que es donde viaja la batería.

`Hid.Enumerate()`:

1. Pide a SetupAPI todas las interfaces de la clase HID presentes (`SetupDiGetClassDevs` + `SetupDiEnumDeviceInterfaces`).
2. Abre cada una **con acceso 0**. Así se pueden leer los atributos incluso de ratones y teclados, que Windows abre en exclusiva.
3. Lee VID/PID (`HidD_GetAttributes`), la página y el uso, y las longitudes de los informes de entrada, salida y función
   (`HidP_GetCaps`), además del fabricante y el producto.

Cada proveedor filtra esa lista por VID, PID y página de uso, y solo abre para lectura y escritura la colección que necesita.

## 2. E/S con el dispositivo: `HidChannel`

Hay dos formas de hablar con una colección HID, y cada fabricante usa una:

- **Informes de función (*feature reports*)**: petición y respuesta síncronas por el canal de control
  (`HidD_SetFeature` / `HidD_GetFeature`). Las usa WLMOUSE.
- **Informes de salida y entrada**: se escribe un informe (`WriteFile`) y la respuesta llega como informe de entrada
  (`ReadFile`), mezclada con otros mensajes del dispositivo. Las usa MCHOSE.

La lectura y escritura usan **E/S superpuesta** (*overlapped*) con memoria nativa fija (`PendingIo`). Esto permite:

- **Esperar con tiempo límite.** Si el dispositivo no contesta, la operación se cancela con `CancelIoEx`,
  sin dejar el hilo bloqueado.
- **Dejar una lectura pendiente antes de escribir.** Así no se pierde una respuesta muy rápida, y se tolera un receptor
  que no completa la escritura (problema conocido en algunos receptores MCHOSE).

La memoria del búfer y de la estructura `OVERLAPPED` se libera solo cuando la operación terminó o se canceló,
para que el kernel nunca escriba en memoria ya liberada.

---

## 3. Protocolos por dispositivo

Todos los mensajes son **de solo lectura**: piden el estado y no cambian ningún ajuste del dispositivo.
Los formatos provienen de la ingeniería inversa publicada por la comunidad (ver créditos); la implementación es propia.

### Logitech (VID `046D`, HID++ 2.0) — `LogitechProvider`

- **Colecciones:** corta `FF00:0001` (7 bytes, ID `0x10`) y larga `FF00:0002` (20 bytes, ID `0x11`) de la misma
  interfaz; los audífonos G usan `FF43:0202` y el PRO X3 SUPERSTRIKE `FF43:0301/0302`. Las peticiones van por la larga y
  las respuestas se escuchan en las dos a la vez (`HidMultiReader`): los receptores mandan los errores por la corta.
- **Ranuras:** 1–6 en un receptor (Bolt, Unifying, Nano, LIGHTSPEED: lista de Solaar), `FF` en un dispositivo por cable
  o un audífono.
- **Petición:** `11 [ranura] [índice de característica] [función<<4 | swid] [parámetros]`. El *software id* rota entre
  `0A` y `0F` para no confundir una respuesta tardía con la de otra petición (G HUB puede usar el mismo receptor).
- **Errores:** `10 [ranura] 8F …` o `11 [ranura] FF …`, con código `08` = ranura vacía, `09`/`04` = emparejado pero
  apagado. Un dispositivo dormido no contesta.
- **Primer contacto:** se busca la primera característica de batería que tenga (`0x1004`, `0x1000`, `0x1001`; los
  audífonos `0x1F20`), y el nombre y tipo con `0x0005`. Se recuerda por ranura; las consultas siguientes son una sola
  petición.

| Característica | Respuesta | Interpretación |
|---|---|---|
| `0x1004` batería unificada (función 1) | `[%] [nivel] [estado]` | estado 0 descarga, 1/2/4 cargando, 3 cargado. Sin %: nivel aproximado (8 ≈90, 4 ≈50, 2 ≈20, 1 ≈5) |
| `0x1000` estado (función 0) | `[%] [siguiente] [estado]` | igual que la anterior |
| `0x1001` voltaje (función 0) | `[mV alto] [mV bajo] [banderas]` | bit 7 cargando, bits 0–1 = 1 cargado; mV → % con la curva Li-ion de Solaar |
| `0x1F20` ADC, audífonos (función 0) | `[mV alto] [mV bajo] [banderas]` | bit 0 conectado, bit 1 cargando |

Con el cargador puesto, un dispositivo que solo informa voltaje marca ~4,2 V sea cual sea su carga: en ese caso se
muestra «cargando» y se conserva el último nivel conocido.

### HyperX Cloud Flight (VID `0951`, Kingston) — `HyperXCloudFlightProvider`

Receptores `16C4` y `1723`, colección `FF53` o `FF90` con uso `0303`. Informe de salida de 20 bytes `21 FF 05`; la
respuesta lleva el voltaje en big-endian en los bytes 3–4. Por encima de `0x100B` (4107 mV) está cargando y no hay nivel
útil; si no, se estima con la curva de HeadsetControl. Se ignoran los avisos `0x64` (encendido/apagado) y `0x65` (silencio).

### Razer (VID `1532`) — `RazerProvider`

Informe de función de 90 bytes (91 con el ID de informe 0), el mismo que Synapse y OpenRazer:

| Byte | Campo |
|---|---|
| 0 | estado: `00` petición · `02` correcto · `01` ocupado · `03` fallo · `04` el dispositivo no contesta · `05` no soportado |
| 1 | id de transacción: `1F` la mayoría de ratones, `3F` audífonos y algunos cables, `9F` teclados por receptor, `FF` antiguos |
| 5 · 6 · 7 | tamaño `02` · clase `07` (energía) · orden `80` (batería) o `84` (cargando) |
| 9 | valor: batería 0–255 (→ %) o 1 = cargando |
| 88 | CRC: XOR de los bytes 2–87 |

Se prueba cada colección con informe de función de 91 bytes y cada id de transacción (empezando por el de la tabla de
modelos de OpenRazer) hasta que uno contesta `02`; esa combinación se recuerda. Si llega un `02` de otra orden (Synapse o
un programa RGB usando la misma colección), se sigue leyendo y se reenvía la petición. `04` en la combinación que ya
funcionó significa «dormido o apagado». Receptor y cable del mismo modelo se agrupan por nombre.

### HyperX (VID `03F0`) — `HyperXProvider`

Cada familia tiene su propio intercambio (informe de salida y respuesta por informe de entrada), definido en una tabla:

| Familia | Colección | Petición | Respuesta |
|---|---|---|---|
| Pulsefire Haste 2 (NGENUITY) | `FF00:0001` | `50 02` | `51 02 [%] [carga]` |
| Cloud Alpha 2 | `FF13:FF00` | `50 02` | `51 02 [%] …` |
| Cloud II Wireless | `FF90:0303` | `06 FF BB 02` / `03` | `06 FF BB 02 … [7]=%` · `06 FF BB 03 [4]=1 cargando` |
| Cloud III Wireless / Cloud II Core | `FF13:0001` | `66 89` / `66 8A` | `66 (89|0D) … [4]=%` · `66 (8A|0C) [2]=1/2 cargando` (algunos receptores solo lo aceptan como informe de función) |
| Cloud III S Wireless | de fabricante | `0C 02 03 01 00 06` / `48` | `0C … [5]=orden [6]=valor` |
| Cloud Alpha Wireless | `FF43:0202` | `21 BB 0B` / `0C` | `21 BB 0B [3]=%` · `21 BB 0C [3]=1 cargando` |

Antes de cada petición se descartan los informes pendientes, y luego se lee hasta encontrar la respuesta esperada
(los receptores también envían teclas multimedia, mute, etc.).

### WLMOUSE Beast X Pro (VID `36A7`)

| PID | Conexión |
|---|---|
| `A870` | Beast X Pro, receptor 8K (confirmado en hardware real: aparece como «WL WLMOUSE BEAST X PRO 8K RECEIVER») |
| `A871` | Beast X Pro, cable USB |
| `A882` / `A883` / `A884` | Beast X / 8K (receptor / receptor / cable) |
| `A868` / `A869` | Beast X Mini Pro (receptor / cable) |
| `A880` / `A881` | Beast X Max (receptor / cable) |
| `A885`, `A878`, `A874`, `A866` / `A867` | Beast X Mini, Sword X 8K, YING, Miao |
| `A887` / `A888` | Beast X 4K: **excluido**, usa otro protocolo |

- **Colección:** página `FFFF`, uso `0000`, informes de función de 65 bytes (ID de informe 0 + 64 de datos).
- **Petición** (`HidD_SetFeature`), rellena con ceros hasta la longitud de la colección. Se envía primero en la
  posición habitual y, si no hay respuesta, desplazada un byte (no todos los receptores la colocan igual):

  ```
  índice:  0  1  2  3  4  5  6  7
          00 00 00 02 02 00 83 00 …      (habitual)
          00 00 00 00 02 02 00 83 …      (alternativa)
  ```

- **Respuesta** (`HidD_GetFeature`, ID 0): hasta 15 lecturas cada 40 ms por petición. Se busca en cualquier posición
  el patrón `[estado] 00 02 02 00 83 [carga] [batería]`; todo lo demás se ignora:

  | Campo | Significado |
  |---|---|
  | estado | `A0` = ratón dormido · `A1`/`A2` = respondió |
  | carga | `00` = descargando · distinto de 0 = cargando |
  | batería | % (0–100; un valor mayor se descarta) |

- **Plan B, el latido:** si no hay respuesta, se escucha durante 1,5 s en las colecciones de fabricante con informes de
  entrada (en el A870: `FFA0:0001` y `FFFF:0001`) el mensaje que el ratón envía por su cuenta:
  `03 00 [batería] [carga]`. Se leen como mucho 400 informes para no gastar CPU si el receptor envía datos sin parar.
- **Ratón apagado:** tras 3 consultas seguidas sin respuesta, el receptor solo se vuelve a probar cada 5 ciclos
  (mientras tanto se muestra el último valor en gris).
- **Software oficial abierto:** el diagnóstico real de un A870 mostró respuestas a otras órdenes (`01 80`, `01 81`,
  `01 82`) en lugar de la nuestra, típico de otro programa preguntando al mismo receptor. El diagnóstico lista los
  programas que podrían interferir.
- **Receptor y cable a la vez:** el mismo ratón aparece con dos PID. Ambos se agrupan en un solo dispositivo
  (`wlmouse:beastxpro`) y se prefiere la lectura por cable, donde el estado de carga es fiable.

### MCHOSE V9 Turbo+ (VID `3837`)

| PID | Modelo |
|---|---|
| `600A` | V9 Turbo+ |
| `600D`, `6009` | V9 Turbo |
| `6045` | X9 |

- **Colección:** página `FF90`, uso `0001`, informes de entrada y salida de 64 bytes.
- **Petición:** informe de salida `55 65 01`, relleno con ceros hasta 64 bytes.
- **Respuesta:** informe de entrada que empieza por `55 65`:

  | Índice | Significado |
  |---|---|
  | 2 | Batería en % |
  | 3 | Estado: `02` descargando · `03` cargando · `04` cargado · `00` conectado a corriente · `1A` dormido o apagado |

- **Notificación del receptor:** `00 1A …` significa que el audífono está desconectado.
- Por la misma colección llegan informes de teclas multimedia y telefonía: se ignoran y se sigue esperando
  hasta 1,5 s (2 intentos).
- **Mientras carga, el V9 Turbo+ a veces no contesta.** El monitor conserva el último valor y lo marca como
  "sin respuesta (¿cargando o apagado?)".

- **Confirmado en hardware real** (V9 Turbo+, `600A`): `55 65 64 02` = 100 %, descargando, respuesta en 22 ms.

### Mandos de Xbox: Windows.Gaming.Input (`GamingInput`)

Primero se usa `Windows.Gaming.Input.RawGameController`: `TryGetBatteryReport()` da la capacidad restante y total en mWh
y el estado (`Charging`, `Discharging`, `Idle`), así que el porcentaje es exacto. Funciona con mandos de Xbox por USB, por
el adaptador inalámbrico o por Bluetooth. Se ignoran los mandos Sony y GameSir (tienen su propio proveedor) y el valor de
relleno `1000/1000` que dan algunos receptores de otras marcas. Requiere compilar para `net10.0-windows10.0.19041.0`
(Windows 10 2004 o posterior). Si WGI devuelve algún mando, XInput no se usa: no hay forma fiable de emparejar las
posiciones de XInput con los mandos de WGI.

### Mandos GameSir (VID `3537`) — `GameSirProvider`

Para Windows son un «Xbox 360 Controller» con cable, así que ni XInput ni WGI dan su batería real. Su colección
`FFF0:0040` (la de GameSir Connect) contesta a la petición de solo lectura `0F 0B` («leer perfil actual») con el
informe de entrada `0x12`: byte 35 = 1 cargando, byte 36 = batería en %. Un primer informe todo a cero (al cargar) se
ignora. Confirmado por HaloBattery en G7 Pro 8K y Cyclone 2; para otros modelos con la misma colección se intenta igual.

Los modelos que GameSir Connect maneja con su DLL «SAPJoyUni» (Nova Pro: receptor `103E`, cable `100E`; Tarantula Pro:
cable `1050`) usan otra colección, `FFA0`. Ahí se envía la orden de solo lectura «información del dispositivo»
(`07 03 0A 01`, rellenada a 32 bytes) y la respuesta repite `0A 01` en los bytes 2–3: byte 4 = id, 5–6 = firmware,
7–12 = MAC, **13 = batería** (255 = cargando, sin nivel) y 14 = tipo. Derivado de GameSir Connect y de su DLL; aún sin
confirmar en un mando real.

### Mandos de PlayStation (VID `054C`) — `PlayStationProvider`

Solo se escucha el informe de entrada del mando, en la colección de mando `0001:0005`; no se envía nada. Valores del
driver `hid-playstation` de Linux:

| Mando | Informe | Byte | Codificación |
|---|---|---|---|
| DualSense / Edge por USB | `0x01` (64 bytes) | 53 | nibble bajo = nivel 0–10 (×10+5 %), nibble alto = 0 descarga, 1 cargando, 2 cargado |
| DualSense / Edge por Bluetooth | `0x31` (78 bytes) | 54 | igual |
| DualShock 4 por USB | `0x01` | 30 | nibble bajo = nivel, bit 4 = cable (con cable: &lt;10 cargando, 10–11 cargado) |
| DualShock 4 por Bluetooth | `0x11` | 32 | igual |

Por Bluetooth el mando manda el informe simplificado (sin batería) hasta que un juego o Steam activa el completo; activarlo
desde IvaroVolt cambiaría el modo del mando y algunos juegos dejarían de ver sus controles, así que no se hace.

### Mandos de Xbox y compatibles: respaldo XInput

Si WGI no da nada, `XInputGetBatteryInformation` (`xinput1_4.dll`) para las cuatro posiciones de mando. Windows solo da el tipo de batería
(sin conectar, con cable, alcalina, NiMH) y cuatro niveles; IvaroVolt los muestra como valores aproximados:
vacío ≈5 %, bajo ≈25 %, medio ≈60 %, lleno ≈100 %. Si un mando que se vio con batería pasa a «con cable», se está
cargando: se devuelve una lectura sin nivel con `ChargeState.Charging` y el monitor conserva el último nivel conocido.
Un mando que siempre fue con cable no tiene batería y no se muestra. Estos valores no pasan por el
filtro de saltos (van por escalones). Sirve también para mandos de otras marcas que se presentan como mando de Xbox.

### Bluetooth (cualquier marca)

Windows guarda el nivel de batería de muchos dispositivos Bluetooth (el que muestra *Configuración → Bluetooth*)
como una **propiedad del dispositivo**. IvaroVolt la lee directamente, sin hablar con el dispositivo:

| Propiedad | Clave (`DEVPROPKEY`) |
|---|---|
| Batería (%) | `{104EA319-6EE2-4701-BD47-8DDBF425BBE5}, 2` |
| Dirección Bluetooth | `{2BD67D8B-8BEB-48D5-87E0-6CDA3428040A}, 1` |
| Clase de dispositivo | `{2BD67D8B-8BEB-48D5-87E0-6CDA3428040A}, 10` |
| Conectado | `{83DA6326-97A6-4088-9453-A1923F573B29}, 15` |

1. Se recorren los nodos de los enumeradores `BTHENUM`, `BTHLE` y `BTHLEDEVICE`.
2. La batería suele estar en un nodo de *servicio* (p. ej. "Hands-Free AG"). Se agrupa por dirección Bluetooth.
3. El nombre y el estado de conexión se toman del nodo del *dispositivo* (`…\DEV_<dirección>`).
   El nodo de servicio informa "no conectado" aunque lo esté, por eso no se usa para eso.
4. La clase de dispositivo indica si es un audífono, un ratón, un teclado o un mando.

Los dispositivos desconectados no se muestran.

---

## 4. El monitor: bucle de consulta

`BatteryMonitor` corre en un hilo propio:

1. Si hay un juego o una app a pantalla completa en primer plano (y la opción está activada), no hace nada y vuelve
   a mirar en 15 s (ver «Rendimiento»).
2. Toma la lista de colecciones HID de la **caché**: solo se vuelve a enumerar cuando Windows avisa de un cambio de
   dispositivos, al volver de suspensión o cada 10 minutos.
3. Cada proveedor devuelve una lectura por dispositivo presente, **aunque no responda**
   (`LinkState.NoResponse` o `Asleep`). Así se distingue "receptor conectado pero ratón dormido"
   de "receptor desconectado".
4. Aplica el filtro de lecturas (siguiente sección), actualiza el estado de cada dispositivo y le aplica la
   personalización del usuario (nombre, tipo, visible en la barra; `Settings.Devices`).
5. Los dispositivos que ya no aparecen se retiran.
6. Notifica a la interfaz y espera el intervalo configurado (60 s por defecto).

La espera se interrumpe antes de tiempo (`RefreshNow`) cuando:
- se pulsa *Actualizar* (aunque haya pantalla completa: si pulsas el botón, no estás jugando);
- Windows avisa de un cambio de dispositivos (`WM_DEVICECHANGE`, con 2 s de margen para agrupar avisos), que además
  invalida la caché;
- el PC vuelve de suspensión (5 s después, para dar tiempo a que los receptores despierten).

Un candado global (`PollGate`) impide que dos consultas hablen con el mismo dispositivo a la vez
(por ejemplo, el monitor y un diagnóstico).

### Rendimiento

Medido en un PC de pruebas con la app real (`dist\IvaroVolt.exe`), consultando cada 15 s durante 2 minutos:

| | v0.2.0 | v0.3.0 |
|---|---|---|
| CPU por consulta | ~51 ms | **~16 ms** |
| CPU media (intervalo 15 s) | 0,34 % de un núcleo | **0,10 %** |
| CPU media (intervalo 1 min, por defecto) | ~0,08 % | **~0,03 %** |
| Memoria privada | ~52 MB | ~52 MB |
| Prioridad | Normal | **BelowNormal + EcoQoS** |

Qué se hizo:

- **Pausa a pantalla completa** (`FullscreenDetector`): `SHQueryUserNotificationState` detecta pantalla completa
  exclusiva (Direct3D) y apps a pantalla completa; además, si la ventana activa cubre el monitor entero
  (juegos en «ventana sin bordes»), también cuenta. Comprobarlo cuesta ~0,2 ms. Mientras dure, no hay ninguna E/S
  con los receptores: ni un solo informe HID compite con el ratón durante la partida.
- **Modo eficiencia** (`Performance.EnableEfficiencyMode`): prioridad `BelowNormal` y `ProcessPowerThrottling`
  (EcoQoS), que en Windows 11 manda el proceso a los núcleos de eficiencia y a baja frecuencia. El hilo del monitor
  corre además con prioridad `BelowNormal`.
- **Caché de dispositivos USB:** enumerar abre cada colección HID del sistema (35 en uno de los PC de prueba); ahora se hace
  solo cuando algo cambia.
- **Bluetooth más barato:** de ~20 a ~6 ms de CPU. Antes se leían todas las propiedades de cada nodo Bluetooth; ahora
  primero la batería y solo se sigue si el nodo la tiene o es el nodo del dispositivo.
- **Iconos solo si cambian:** cada icono guarda una clave (porcentaje, estado, tipo, estilo, tema) y no se redibuja si
  es la misma.
- **Runtime:** sin GC concurrente ni PGO dinámico (`ConcurrentGarbageCollection`, `TieredPGO`): menos hilos
  trabajando en segundo plano.

El coste de cada parte se puede ver con las pruebas (`dotnet run --project tests`), que imprimen una tabla.

## 5. Filtro de lecturas: por qué no salen porcentajes raros

Los ratones y audífonos inalámbricos reportan a veces valores erráticos: al despertar, al conectar el cable
o por una medida puntual de voltaje bajo carga. El filtro (`BatteryMonitor.Apply`) aplica cuatro reglas:

| Regla | Ejemplo |
|---|---|
| **Salto brusco → confirmación.** Un cambio de 15 puntos o más, sin cambio de estado de carga y con una lectura buena hace menos de 10 min, no se muestra hasta que la siguiente lectura (±5) lo confirme. | 80 % → 30 % se retiene; si luego llega 31 %, se acepta; si llega 82 %, se descarta. |
| **Sin rebotes hacia arriba al descargar.** Mientras descarga, subidas de 1 a 3 puntos se ignoran. | 70 % → 72 % sigue mostrando 70 %. |
| **Cambio de estado de carga = valor nuevo inmediato.** | Conectar el cable: 69 % → 95 % cargando se acepta al momento. |
| **Sin respuesta → último valor.** Se conserva hasta 2 horas, marcado en gris. Pasado ese tiempo se muestra "–". | El audífono deja de contestar mientras carga. |

El **aviso de batería baja** se lanza una sola vez al cruzar el umbral. Se rearma al cargar
o al subir más de 5 puntos por encima del umbral, para no avisar en bucle si el valor oscila.

## 6. Interfaz

- **Un icono de bandeja por dispositivo**, dibujado en tiempo real (`IconRenderer`). Tres estilos:
  - **Dispositivo y número** (`Minimal`, por defecto desde la 0.5.3): apilado y sin márgenes. Arriba, la silueta
    rellena del tipo de dispositivo (`DeviceKind`: ratón, audífono, teclado, mando u otro), coloreada según el nivel;
    debajo, 1 px de separación y el porcentaje en la mitad inferior, ensanchado para llenar el ancho. La división cae
    en un píxel entero. El número usa blanco o negro según el tema de la barra de tareas
    (`SystemUsesLightTheme` en el registro) y se redibuja al cambiar el tema (`SystemEvents.UserPreferenceChanged`).
    En barra oscura se usan variantes más claras de los colores para mantener el contraste.
  - **Solo el número** (`BigNumber`): el porcentaje en el color del nivel, ocupando casi todo el icono.
  - **Clásico**: cuadrado redondeado del color del nivel con el número en blanco.

  Todos los estilos se dibujan a 8× y se reducen promediando bloques de 8×8 píxeles (alfa premultiplicado): así los
  bordes quedan suaves y los huecos de las siluetas (cruceta, teclas) se ven limpios a 16 px.

  En los iconos (y en el panel) se añade una **marca de estado** (`IconRenderer.BadgeFor`): un rayo relleno si
  `ChargeState` es `Charging` o `Full` con el dispositivo respondiendo, y una «z» trazada si `LinkState.Asleep`.
  «Apagado» no existe como estado: ningún receptor distingue un dispositivo apagado de uno dormido.

  El tipo de dispositivo lo fija cada proveedor (WLMOUSE → ratón, MCHOSE → audífono) o, en Bluetooth, la *clase de
  dispositivo* (clase mayor 4 = audio, 5 = periférico, con subclase teclado, apuntador o mando). Los mismos glifos se
  usan en el panel. El número se encoge si no cabe. Cada `HICON` creado se libera con `DestroyIcon` al reemplazarlo.
- **Posiciones fijas:** Windows identifica cada icono de bandeja por la ruta del `.exe` y un número interno que
  WinForms asigna por orden de creación. IvaroVolt guarda una posición fija por dispositivo (`Slots` en los ajustes)
  y crea los iconos siempre en ese orden. Así, si eliges "mostrar siempre" un icono, Windows lo recuerda entre reinicios.
- **¿Por qué no un widget dentro de la barra de tareas?** Windows 11 eliminó la API de barras de herramientas en la
  barra de tareas (*deskbands*). Otras apps dibujan una ventana flotante encima de la barra, lo que falla con escalado,
  barra centrada, varios monitores o al cambiar el tema. Los iconos de bandeja funcionan igual en Windows 10 y 11.
- **Panel:** ventana sin bordes, dibujada a mano (`OnPaint`), con esquinas redondeadas de Windows 11
  (`DwmSetWindowAttribute`), sombra, tema claro u oscuro según Windows, y escalado por DPI.

### Tamaño y números del icono

El icono se dibuja al tamaño exacto de la bandeja según la escala del monitor de la barra de tareas
(`GetDpiForWindow(Shell_TrayWnd)` + `GetSystemMetricsForDpi(SM_CXSMICON)`: 16 px al 100 %, 20 al 125 %, 24 al 150 %),
para que Windows no lo reescale. En la 0.5.1 el estilo por defecto pasó a «solo el número» porque el dibujo de líneas
no se entendía a 16 px. En la 0.5.3 vuelve el dispositivo con siluetas rellenas y sin márgenes, y quien tenía «solo el
número» pasa una vez al nuevo (`IconDefaultsVersion` = 2).

Los números se dibujan como trazado (`GraphicsPath.AddString`, relleno *winding*) con **Bahnschrift SemiBold Condensed**
(incluida en Windows 10/11; si falta, Segoe UI) y se escalan para ocupar exactamente su recuadro, sin los márgenes de la
fuente. En el estilo apilado se ensanchan hasta 1,7× para llenar el ancho.

### Actualizaciones (`Updater`)

1. `GET https://api.github.com/repos/fernandorc021-web/IvaroVolt/releases/latest` (sin datos del usuario; agente
   `IvaroVolt-Updater/<versión>`), y comparación de la etiqueta `vX.Y.Z` con la versión instalada.
2. Descarga de `IvaroVolt.exe` a `%LOCALAPPDATA%\IvaroVolt\update\` y verificación del tamaño y del **SHA-256** que
   GitHub publica para ese archivo (`digest` del asset). Si no coincide, no se instala nada.
3. El `.exe` en uso se renombra a `.old` (Windows permite renombrar un ejecutable abierto), el nuevo ocupa su lugar y se
   abre con `--updated`; esa instancia espera a que la anterior suelte el mutex de instancia única y borra el `.old`.
   Si mover el nuevo falla, se restaura el original.

Solo se conecta si el usuario pulsa *Buscar actualizaciones* o activa el aviso al iniciar (como mucho una vez al día).
`IvaroVolt.exe --self-update` instala la última versión sin interfaz.

## 7. Datos y registro

En `%LOCALAPPDATA%\IvaroVolt`:

| Archivo | Contenido |
|---|---|
| `settings.json` | Intervalo, umbral del aviso, registro detallado y posiciones de los iconos. |
| `IvaroVolt.log` | Registro de eventos. Al pasar de 1 MB se renombra a `.old`. |

Con *Registro detallado*, cada consulta guarda los bytes enviados y recibidos (por ejemplo
`MCHOSE 600A <- 55 65 46 02 …`). El **diagnóstico** activa ese detalle solo durante su consulta de prueba y lo incluye
en el informe, junto con la lista completa de colecciones HID y nodos Bluetooth. Los VID conocidos se marcan con `*`.

## 8. Añadir un dispositivo nuevo

1. Pide un diagnóstico con el dispositivo conectado para ver su VID, PID y colecciones.
2. Crea `src/Devices/MiMarcaProvider.cs` que implemente `IBatteryProvider`:
   - filtra `hid` por VID, PID y página de uso;
   - abre la colección con `HidChannel.Open`;
   - envía la petición y traduce la respuesta a `BatteryReading`;
   - devuelve una lectura `NoResponse` si el receptor está pero el dispositivo no contesta.
3. Añádelo a `BatteryMonitor.DefaultProviders()`.
4. Registra los bytes con `Log.Debug(...)` para que el diagnóstico sirva para depurarlo.

## 9. Compilar y probar

Requiere el SDK de .NET 10.

```powershell
dotnet publish IvaroVolt.csproj -c Release -o dist      # genera dist\IvaroVolt.exe (~49 MB)
dotnet run --project tests -c Release                  # pruebas sin hardware
powershell -ExecutionPolicy Bypass -File tools\make-icon.ps1   # regenera el icono desde assets\ivaro-logo.png
```

Las pruebas cubren el filtro de lecturas, los avisos de batería baja, el dibujo de los iconos y del panel
(guardan imágenes en `%TEMP%` para revisarlas a ojo). Los protocolos HID solo se pueden comprobar con el
dispositivo real: para eso está el diagnóstico.

## Créditos

Formatos de los mensajes según la ingeniería inversa publicada por la comunidad:
[mouse-battery-tray](https://github.com/TristanSibug/mouse-battery-tray) y
[Wedgu](https://github.com/unioneon/Wedgu/pull/1) (WLMOUSE),
[MCHOSE_Battery_Tray](https://github.com/BlastOff313/MCHOSE_Battery_Tray) y
[mchose-v9](https://github.com/NicolasBonnefont/mchose-v9) (MCHOSE).
