# Cómo colaborar

¡Gracias por querer ayudar! Hay tres formas, de más fácil a más técnica.

## 1. Pedir soporte para tu dispositivo (sin programar)

1. Con el dispositivo encendido y conectado: clic derecho en el icono de IvaroVolt → **Generar diagnóstico…**
2. Abre una [solicitud de soporte](https://github.com/fernandorc021-web/IvaroVolt/issues/new/choose) → *Pedir soporte para
   un dispositivo*, indica marca y modelo exactos y adjunta el `.txt` del Escritorio.

Si puedes, genera **dos** diagnósticos: uno usando el dispositivo y otro mientras carga (en la base o por cable).
Comparándolos se ve qué informa en cada estado.

## 2. Probar un dispositivo «implementado, sin probar»

Si tienes uno de los modelos marcados con 🧪 en el README, cuéntanos en una solicitud si muestra bien la batería, y adjunta
un diagnóstico. Con eso pasa a ✅.

## 3. Añadir un protocolo (código)

1. Lee [docs/COMO-FUNCIONA.md](docs/COMO-FUNCIONA.md), sobre todo «Añadir un dispositivo nuevo».
2. Crea un proveedor en `src/Devices/` que implemente `IBatteryProvider`. Reglas:
   - **Solo lectura**: nunca envíes órdenes que cambien ajustes del dispositivo.
   - Devuelve una lectura `NoResponse` cuando el receptor está pero el dispositivo no contesta.
   - Registra los bytes con `Log.Debug(...)` para que el diagnóstico sirva.
   - Implementa `Claims(...)` para que tus colecciones no salgan como «no compatibles».
3. Añade pruebas en `tests/Program.cs` con respuestas reales (capturadas del diagnóstico).
4. Comprueba que todo pasa:

   ```powershell
   dotnet run --project tests -c Release
   ```

5. Abre un *pull request* explicando de dónde sale el protocolo (captura propia o fuente pública) y en qué hardware lo probaste.

Escribe el código y los comentarios en español, como el resto del proyecto.

## Licencia

IvaroVolt se publica bajo la licencia [PolyForm Noncommercial 1.0.0](LICENSE), y su autor (Fernando) se reserva el
derecho de comercializarlo o de concederle licencias comerciales.

Por eso, al enviar una contribución (código, documentación, imágenes o capturas de protocolo), aceptas que:

1. Es obra tuya o tienes derecho a aportarla.
2. Se publique bajo la licencia del proyecto.
3. Concedes a Fernando una licencia perpetua, mundial, gratuita e irrevocable para usar, modificar, sublicenciar y
   distribuir tu contribución bajo cualquier licencia, **incluidas licencias comerciales**.

Sigues siendo el autor de tu contribución y apareces en el historial del proyecto.
