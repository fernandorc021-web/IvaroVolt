namespace IvaroVolt.Native;

/// <summary>
/// Mantiene una lectura pendiente en varias colecciones HID y devuelve el primer informe que llegue de
/// cualquiera de ellas. Hace falta cuando un dispositivo contesta por una colección distinta de la que
/// recibió la petición (p. ej. los receptores Logitech mandan los errores por la colección corta).
/// </summary>
internal sealed class HidMultiReader : IDisposable
{
    readonly HidChannel[] _channels;
    readonly PendingIo?[] _pending;

    public HidMultiReader(params HidChannel[] channels)
    {
        _channels = channels;
        _pending = new PendingIo?[channels.Length];
    }

    /// <summary>Descarta lo que ya estuviera esperando (respuestas viejas, notificaciones).</summary>
    public void Drain(int maxFrames = 32)
    {
        for (int i = 0; i < maxFrames && Next(0) is not null; i++) { }
    }

    /// <summary>Siguiente informe de cualquier colección, o null si no llega ninguno a tiempo.</summary>
    public byte[]? Next(int timeoutMs)
    {
        var handles = new List<WaitHandle>();
        var owners = new List<int>();
        for (int i = 0; i < _channels.Length; i++)
        {
            _pending[i] ??= _channels[i].BeginRead();
            if (_pending[i]!.Failed)
            {
                _pending[i]!.Dispose();
                _pending[i] = null;
                continue;
            }
            handles.Add(_pending[i]!.Handle);
            owners.Add(i);
        }
        if (handles.Count == 0) return null;

        int signaled = WaitHandle.WaitAny(handles.ToArray(), Math.Max(0, timeoutMs));
        if (signaled == WaitHandle.WaitTimeout) return null;

        int owner = owners[signaled];
        var io = _pending[owner]!;
        _pending[owner] = null;
        int n = io.Wait(0);
        var frame = n > 0 ? io.ToArray(n) : null;
        io.Dispose();
        return frame;
    }

    public void Dispose()
    {
        for (int i = 0; i < _pending.Length; i++)
        {
            _pending[i]?.Dispose();
            _pending[i] = null;
        }
    }
}
