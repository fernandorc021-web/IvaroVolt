using IvaroVolt.Native;

namespace IvaroVolt.Devices;

/// <summary>
/// Audífonos MCHOSE con receptor 2.4 GHz (VID 3837), colección de fabricante FF90:0001. Solo lectura.
///
/// Petición (informe de salida):  55 65 01 00 … (longitud de salida de la colección)
/// Respuesta (informe de entrada): 55 65 [batería %] [estado]
///   estado 02 = descargando, 03 = cargando, 04 = cargado, 00 = conectado a corriente, 1A = dormido/apagado
/// Notificación del receptor:     00 1A … = audífono desconectado
///
/// El receptor también envía informes de teclas multimedia y telefonía por la misma colección: se ignoran.
/// Mientras carga, el V9 Turbo+ a veces no contesta: el monitor conserva el último valor.
/// </summary>
public sealed class MchoseProvider : IBatteryProvider
{
    const ushort Vid = 0x3837;
    const int ReplyTimeoutMs = 1500;

    static readonly Dictionary<ushort, string> Models = new()
    {
        [0x600A] = "MCHOSE V9 Turbo+",
        [0x600D] = "MCHOSE V9 Turbo",
        [0x6009] = "MCHOSE V9 Turbo",
        [0x6045] = "MCHOSE X9",
    };

    public string Name => "MCHOSE";

    // 3837:6008 ("V9 Turbo", wch.cn) es el puente de configuración del mismo audífono: sin batería propia.
    public bool Claims(HidInfo hid) => hid.Vid == Vid && (Models.ContainsKey(hid.Pid) || hid.Pid == 0x6008);

    public IEnumerable<BatteryReading> Poll(IReadOnlyList<HidInfo> hid)
    {
        foreach (var pidGroup in hid.Where(h => h.Vid == Vid && Models.ContainsKey(h.Pid)).GroupBy(h => h.Pid))
        {
            var name = Models[pidGroup.Key];
            var id = $"mchose:{pidGroup.Key:x4}";
            var collection = pidGroup.FirstOrDefault(h =>
                h.UsagePage == 0xFF90 && h.Usage == 0x0001 && h.OutputLength >= 3 && h.InputLength >= 4);

            if (collection is null)
            {
                Log.Debug($"MCHOSE {pidGroup.Key:X4}: no se encontró la colección FF90:0001");
                continue;
            }

            var reading = Query(collection, name)
                ?? new BatteryReading("", name, DeviceKind.Headset, null, ChargeState.Unknown, LinkState.NoResponse, Name);
            yield return reading with { Id = id, Name = name };
        }
    }

    static BatteryReading? Query(HidInfo info, string name)
    {
        using var channel = HidChannel.Open(info);
        if (channel is null) return null;

        for (int attempt = 0; attempt < 2; attempt++)
        {
            // La lectura se deja pendiente ANTES de escribir: así no se pierde una respuesta rápida
            // y no dependemos de que la escritura termine (en algunos receptores se queda colgada).
            var pending = channel.BeginRead();
            var request = new byte[info.OutputLength];
            request[0] = 0x55;
            request[1] = 0x65;
            request[2] = 0x01;
            bool written = channel.Write(request, 500);
            Log.Debug($"MCHOSE {info.Pid:X4} -> 55 65 01 (escrito: {written})");

            var deadline = Environment.TickCount64 + ReplyTimeoutMs;
            while (true)
            {
                int remaining = (int)(deadline - Environment.TickCount64);
                var frame = HidChannel.EndRead(pending, Math.Max(remaining, 0));
                if (frame is null) break;
                Log.Debug($"MCHOSE {info.Pid:X4} <- {Log.Hex(frame)}");

                if (frame.Length >= 4 && frame[0] == 0x55 && frame[1] == 0x65)
                    return Parse(frame[2], frame[3], name);

                if (frame.Length >= 2 && frame[0] == 0x00 && frame[1] == 0x1A)
                    return new BatteryReading("", name, DeviceKind.Headset, null, ChargeState.Unknown, LinkState.Asleep, "MCHOSE");

                if (Environment.TickCount64 >= deadline) break;
                pending = channel.BeginRead(); // informe ajeno (multimedia, etc.): seguir esperando
            }
        }
        return null;
    }

    static BatteryReading Parse(byte level, byte state, string name)
    {
        int? percent = level <= 100 ? level : null;
        switch (state)
        {
            case 0x02:
                return new BatteryReading("", name, DeviceKind.Headset, percent, ChargeState.Discharging, LinkState.Online, "MCHOSE");
            case 0x03:
            case 0x00:
                return new BatteryReading("", name, DeviceKind.Headset, percent, ChargeState.Charging, LinkState.Online, "MCHOSE");
            case 0x04:
                return new BatteryReading("", name, DeviceKind.Headset, percent ?? 100, ChargeState.Full, LinkState.Online, "MCHOSE");
            case 0x1A:
                return new BatteryReading("", name, DeviceKind.Headset, null, ChargeState.Unknown, LinkState.Asleep, "MCHOSE");
            default:
                Log.Info($"MCHOSE: estado desconocido 0x{state:X2} con nivel {level}");
                return new BatteryReading("", name, DeviceKind.Headset, percent, ChargeState.Unknown, LinkState.Online, "MCHOSE");
        }
    }
}
