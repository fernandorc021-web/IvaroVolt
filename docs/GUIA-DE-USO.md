# Guía de uso de IvaroVolt

IvaroVolt muestra la batería de tu ratón, tus audífonos, tu teclado y tus mandos inalámbricos junto al reloj de Windows.
No hay que instalar nada: es un solo archivo, `IvaroVolt.exe`.

---

## 1. Primer arranque

1. Copia `IvaroVolt.exe` a una carpeta donde vaya a quedarse, por ejemplo `Documentos\IvaroVolt`.
   No lo dejes en *Descargas* si vas a activar *Iniciar con Windows*: si luego lo mueves o lo borras, deja de arrancar.
2. Haz doble clic en `IvaroVolt.exe`.
3. La primera vez, Windows puede mostrar **"Windows protegió su PC"** porque el programa no está firmado
   con un certificado de pago. Pulsa **Más información → Ejecutar de todas formas**. Solo pasa la primera vez.
4. No se abre ninguna ventana: IvaroVolt vive en el **área de notificación**, junto al reloj.

## 2. Preparar los dispositivos

| Dispositivo | Qué hacer |
|---|---|
| **Logitech** (ratones y teclados con receptor LIGHTSPEED, Unifying o Bolt; audífonos G) | Conecta el receptor. Se detectan todos los dispositivos emparejados a él. Puede convivir con G HUB. |
| **Razer** (HyperSpeed y por cable) | Conecta el receptor o el cable. Si tienes Synapse o un programa de luces RGB abierto, puede retrasar la lectura. |
| **HyperX** (Pulsefire Haste 2, Cloud II/III/III S/Alpha inalámbricos) | Conecta el receptor y enciende el dispositivo. |
| **WLMOUSE Beast X Pro** | Conecta su receptor 2.4 GHz o el cable USB. Funciona con cualquiera de los dos. |
| **MCHOSE V9 Turbo+** | Conecta su receptor USB y pon el audífono en **modo 2.4 GHz** (no Bluetooth). |
| **Mandos de Xbox** (inalámbricos) | Conéctalos como siempre: USB, adaptador inalámbrico de Xbox o Bluetooth. Se muestra el porcentaje exacto. |
| **Mandos de PlayStation** (DualSense, DualSense Edge, DualShock 4) | Por USB funciona siempre. Por Bluetooth solo se ve la batería mientras un juego o Steam usan el mando en modo completo. |
| **Mandos GameSir** (G7 Pro, Cyclone 2, Nova Pro…) | Conecta el receptor 2.4 GHz. Cierra GameSir Connect si lo tienes abierto. |
| **Audífonos o ratones Bluetooth** | Emparéjalos en *Configuración → Bluetooth y dispositivos*. Si Windows muestra su batería ahí, IvaroVolt también. |

Los dispositivos aparecen solos en unos segundos. No hay que añadirlos a mano.

> **WLMOUSE:** cierra el software oficial de WLMOUSE (WL Hub) mientras usas IvaroVolt. Los dos hablan con el mismo
> receptor y el software oficial puede pisar las respuestas de batería.

## 3. Ver los iconos siempre

Windows 11 esconde los iconos nuevos detrás de la flecha **^** de la barra de tareas. Para tenerlos a la vista:

- **Opción rápida:** haz clic en la flecha **^** y arrastra el icono de IvaroVolt a la barra.
- **Desde Configuración:** *Configuración → Personalización → Barra de tareas → Otros iconos de la bandeja del sistema*
  → activa **IvaroVolt**. Si tienes varios dispositivos, verás una entrada por cada uno.

Windows recuerda esta elección: no tendrás que repetirla.

## 4. Qué significa cada icono

Cada dispositivo tiene su propio icono. Por defecto (estilo **minimalista**) muestra arriba un dibujo del tipo de
dispositivo y debajo el porcentaje, sobre fondo transparente:

| Dibujo | Dispositivo |
|---|---|
| 🖱️ Cápsula con una línea | Ratón |
| 🎧 Arco con dos almohadillas | Audífono |
| ⌨️ Rectángulo con teclas | Teclado |
| 🎮 Mando con cruceta | Mando de juego |
| 🔋 Batería | Otro dispositivo |

El tipo se detecta solo: por el modelo (WLMOUSE → ratón, MCHOSE → audífono) o por la clase Bluetooth que anuncia
el dispositivo. El número se ve en blanco o negro según si la barra de tareas es oscura o clara, y cambia solo si
cambias el tema de Windows.

El **color del dibujo** indica el nivel (el número también se pone rojo con batería baja):

| Color | Significado |
|---|---|
| 🟩 Verde | Más del 50 % |
| 🟧 Ámbar | Entre 21 % y 50 % |
| 🟥 Rojo | 20 % o menos: toca cargar |
| 🟦 Azul | Cargando o cargado |
| ⬜ Gris | El dispositivo no responde (apagado, dormido o fuera de alcance) |

Junto al dibujo puede aparecer una **marca de estado**:

| Marca | Significado |
|---|---|
| ⚡ Rayo | **Cargando** (o cargado y aún en el cargador). |
| «z» | **En reposo**: el receptor dice que el dispositivo está dormido o apagado. Se muestra el último valor en gris. |
| (ninguna, en gris) | **Sin respuesta**: el receptor está conectado pero el dispositivo no contesta. |

**¿Se puede saber si está apagado?** No: ningún receptor distingue «apagado» de «dormido», para él los dos son
«no lo oigo». «Cargando» sí se muestra cuando el dispositivo lo informa:

| Dispositivo | ¿Cuándo sabe IvaroVolt que carga? |
|---|---|
| MCHOSE V9 Turbo+ | Cuando el audífono responde con su estado de carga. Algunos dejan de responder mientras cargan: entonces sale «Sin respuesta (¿cargando o apagado?)» con el último valor. |
| WLMOUSE | Cuando lo cargas **por cable**: se lee por el cable, que informa la carga. |
| Mandos de Xbox | Cuando enchufas el cable a un mando inalámbrico: pasa a «cargando» con el último nivel conocido. |
| Bluetooth | Nunca: Windows no informa la carga de los dispositivos Bluetooth. |

- **Pasa el ratón por encima** para ver el nombre del dispositivo y su estado.
- Cuando no hay ningún dispositivo compatible, se muestra solo el logo de IvaroVolt.

## 5. El panel

**Clic izquierdo** en cualquier icono abre un panel con todos los dispositivos:
nombre, porcentaje, estado (cargando, en reposo…) y una barra de nivel.

- **Ajustes** y **Actualizar** (arriba a la derecha): abrir los ajustes o consultar todo al instante.
- Abajo se ve la hora de la última consulta.
- Se cierra al hacer clic fuera o con **Esc**.

## 6. El menú

**Clic derecho** en cualquier icono:

| Opción | Para qué sirve |
|---|---|
| **Ajustes…** | Abre la ventana de ajustes (ver abajo). |
| **Actualizar ahora** | Consulta la batería en este momento. |
| **Generar diagnóstico…** | Crea un informe para enviar cuando algo falla (ver más abajo). |
| **Buscar actualizaciones…** | Comprueba si hay una versión nueva y, si quieres, la instala (ver «Actualizar»). |
| **Acerca de IvaroVolt** | Versión y autor. |
| **Salir** | Cierra IvaroVolt. |

## 7. Ajustes

### Pestaña «Dispositivos»

Una tabla con cada dispositivo con batería. Los cambios se aplican al momento:

| Columna | Qué hace |
|---|---|
| **En la barra** | Desmárcala para ocultar ese icono de la barra de tareas (sigue apareciendo en el panel). |
| **Nombre** | Haz clic y escribe otro nombre, por ejemplo «Ratón del trabajo». Déjalo vacío para volver al original. |
| **Tipo** | Cambia el dibujo del icono: Ratón, Audífono, Teclado, Mando u Otro. «Automático» usa el detectado. |
| **Batería** y **Conexión** | Solo informativas. |

**Restablecer el dispositivo seleccionado** deshace los cambios de esa fila.

Debajo aparece la lista de **otros dispositivos conectados que todavía no son compatibles** (o que no informan su
batería). Si alguno es inalámbrico y quieres que IvaroVolt lo muestre, pulsa **Generar diagnóstico…** y envía el archivo:
con él se puede añadir soporte.

### Pestaña «General»

| Opción | Para qué sirve |
|---|---|
| **Consultar la batería cada** | 15 s, 30 s, 1 min (recomendado), 2 min o 5 min. Un intervalo corto gasta un poco más la batería de los dispositivos. |
| **Aviso de batería baja** | Notificación al bajar del 10, 15, 20 o 30 %. Avisa una sola vez; vuelve a avisar después de cargarlo. |
| **Estilo del icono** | **Número grande** (por defecto: solo el número, en el color del nivel; el más legible), **Minimalista** (dibujo del dispositivo + número, mejor con la pantalla al 125 % o más) o **Clásico** (cuadro de color con el número). |
| **Iniciar IvaroVolt con Windows** | Abre IvaroVolt automáticamente al encender el PC. |
| **Pausar las consultas mientras juegas…** | Activado por defecto. Con un juego o una app a pantalla completa, IvaroVolt no consulta nada (ver «Rendimiento»). |
| **Registro detallado** | Guarda también los datos técnicos de cada consulta. Solo hace falta para investigar un problema. |
| **Avisarme al iniciar si hay una versión nueva** | Desactivado por defecto. Si lo activas, IvaroVolt consulta GitHub como mucho una vez al día y te avisa con una notificación. |
| **Buscar actualizaciones** | Lo mismo que la opción del menú. |
| **Abrir carpeta de datos** | Abre la carpeta con los ajustes y el registro. |

### Actualizar

Clic derecho → **Buscar actualizaciones…**. Si hay una versión nueva, IvaroVolt te pregunta, la descarga desde GitHub,
comprueba que el archivo es exactamente el publicado (SHA-256) y se reinicia solo con la versión nueva. Tus ajustes se
conservan. Si algo falla, no se toca nada y puedes descargarla a mano desde
[la página de versiones](https://github.com/fernandorc021-web/IvaroVolt/releases/latest).

## 8. Rendimiento y juegos

IvaroVolt está pensado para no notarse:

- **En pausa durante los juegos.** Si hay un juego o una app a pantalla completa en primer plano (incluidos los juegos en
  «ventana sin bordes»), no se hace ninguna consulta. Los iconos conservan el último valor y todo se reanuda solo al
  salir del juego.
- **Prioridad baja y modo eficiencia.** Windows siempre atiende antes al juego, y en procesadores con núcleos de
  eficiencia IvaroVolt se ejecuta en esos núcleos.
- **Consultas ligeras.** Cada consulta usa unos 16 ms de CPU; con el intervalo de 1 minuto eso es menos del 0,03 % de un
  núcleo de media (un 0,1 % aunque se consulte cada 15 s). La lista de dispositivos USB se reutiliza y solo se vuelve a leer cuando conectas o
  quitas algo.
- **Memoria:** unos 50 MB.

## 9. Situaciones normales

| Lo que ves | Por qué pasa | Qué hacer |
|---|---|---|
| "En reposo o apagado · último valor 70 %" | El ratón se durmió para ahorrar batería; el receptor sigue conectado. | Nada: al mover el ratón se actualiza. |
| "Sin respuesta (¿cargando o apagado?)" en el MCHOSE | Mientras carga, el V9 Turbo+ a veces deja de contestar. | Nada: se muestra el último valor conocido. |
| El icono desaparece | Desconectaste el receptor, o apagaste o alejaste el dispositivo Bluetooth. | Vuelve a aparecer solo al reconectarlo. |
| El porcentaje tarda un ciclo en cambiar mucho | Un salto brusco se confirma con una segunda lectura antes de mostrarse, para evitar valores raros. | Nada: es intencionado. |

## 10. Si algo no funciona

1. Comprueba que el receptor esté conectado y el dispositivo encendido (el MCHOSE, en modo 2.4 GHz).
2. Pulsa **Actualizar ahora**.
3. Si sigue sin aparecer o marca mal: clic derecho → **Generar diagnóstico…**
4. Se crea en el **Escritorio** un archivo `IvaroVolt-diagnostico-AAAAMMDD-HHMMSS.txt` y se abre su carpeta.
5. **Compártelo** abriendo una solicitud en [GitHub](https://github.com/fernandorc021-web/IvaroVolt/issues/new/choose) (elige «Pedir soporte para un dispositivo» o «Informar de un problema») y adjunta el archivo. Contiene la lista de dispositivos USB/Bluetooth detectados y los datos
   intercambiados con ellos. No contiene contraseñas, archivos personales ni nada fuera de eso.

Si IvaroVolt ni siquiera arranca, el diagnóstico también se puede generar así: en la carpeta donde está `IvaroVolt.exe`,
clic derecho en un espacio vacío → *Abrir en Terminal*, y escribe:

```powershell
.\IvaroVolt.exe --diag
```

## 11. Desinstalar

1. Clic derecho en el icono → **Ajustes…** → pestaña General → desmarca **Iniciar IvaroVolt con Windows** (si lo activaste). Luego clic derecho → **Salir**.
2. Borra `IvaroVolt.exe`.
3. Opcional: borra la carpeta `%LOCALAPPDATA%\IvaroVolt` (ajustes y registro).

IvaroVolt no instala controladores, servicios ni nada más en el sistema.

## 12. Privacidad

IvaroVolt **solo se conecta a internet para buscar actualizaciones**, y únicamente cuando lo pides o si activaste el
aviso al iniciar. Esa consulta es pública (la lista de versiones de GitHub) y no envía ningún dato tuyo. No hay anuncios
ni telemetría: todo lo demás se queda en tu PC.
