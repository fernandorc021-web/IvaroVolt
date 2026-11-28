using IvaroVolt.Native;

namespace IvaroVolt.Devices;

/// <summary>
/// Mandos de PlayStation (VID 054C): DualSense (PS5), DualSense Edge y DualShock 4 (PS4). La batería viaja en el informe
/// de entrada normal del mando, así que solo se escucha; no se envía nada. Valores según el driver hid-playstation de Linux.
///
///   DualSense por USB: informe 0x01, byte 53 · por Bluetooth: informe completo 0x31, byte 54
///     nibble bajo = nivel 0–10 (×10 + 5 %) · nibble alto = 0 descargando, 1 cargando, 2 cargado, A/B/F error
///   DualShock 4 por USB: informe 0x01, byte 30 · por Bluetooth: informe completo 0x11, byte 32
///     nibble bajo = nivel · bit 4 = cable conectado (con cable: &lt;10 cargando, 10 u 11 cargado)
///
/// Por Bluetooth el mando solo manda el informe completo si un juego o Steam lo activó; si no, no hay dato de batería y
/// el mando no se muestra. IvaroVolt no cambia el modo del mando (hacerlo puede dejar sin controles a algunos juegos).
/// </summary>
public sealed class PlayStationProvider : IBatteryProvider
{
    const ushort Vid = 0x054C;
    const int ListenMs = 250;

    enum Family { DualSense, DualShock4 }

    static readonly Dictionary<ushort, (string Name, Family Family)> Models = new()
    {
        [0x0CE6] = ("DualSense (PS5)", Family.DualSense),
        [0x0DF2] = ("DualSense Edge (PS5)", Family.DualSense),
        [0x05C4] = ("DualShock 4 (PS4)", Family.DualShock4),
        [0x09CC] = ("DualShock 4 (PS4)", Family.DualShock4),
    };

    public string Name => "PlayStation";

    public bool Claims(HidInfo hid) => hid.Vid == Vid && Models.ContainsKey(hid.Pid);

    public IEnumerable<BatteryReading> Poll(IReadOnlyList<HidInfo> hid)
    {
        var results = new List<BatteryReading>();
        foreach (var info in hid.Where(h => h.Vid == Vid && Models.ContainsKey(h.Pid) && h.UsagePage == 0x0001 && h.Usage == 0x0005))
        {
            var (name, family) = Models[info.Pid];
            using var channel = HidChannel.Open(info);
            if (channel is null) continue;

            BatteryReading? reading = null;
            long deadline = Environment.TickCount64 + ListenMs;
            for (int frames = 0; frames < 30 && reading is null; frames++)
            {
                int remaining = (int)(deadline - Environment.TickCount64);
                if (remaining <= 0) break;
                var frame = channel.Read(remaining);
                if (frame is null) break;
                var parsed = family == Family.DualSense ? ParseDualSense(frame) : ParseDualShock4(frame);
                if (parsed is not { } p) continue;

                Log.Debug($"PlayStation {info.Pid:X4}: {Log.Hex(frame, 4)} → {p.Percent}% {p.Charge}");
                reading = new BatteryReading($"playstation:{info.Pid:x4}:{StableKey(info.Path)}", $"Mando {name}",
                    DeviceKind.Controller, p.Percent, p.Charge, LinkState.Online, Name, Approximate: p.Charge != ChargeState.Full);
            }
            if (reading is not null) results.Add(reading);
            else Log.Debug($"PlayStation {info.Pid:X4}: sin informe con batería (por Bluetooth hace falta que un juego o Steam active el modo completo)");
        }
        return results;
    }

    /// <summary>Clave estable (FNV-1a) de la instancia del dispositivo: la misma en cada arranque.</summary>
    internal static string StableKey(string path)
    {
        var parts = path.Split('#');
        var text = (parts.Length > 2 ? parts[2] : path).ToLowerInvariant();
        uint hash = 2166136261;
        foreach (char c in text) hash = (hash ^ c) * 16777619;
        return hash.ToString("x8");
    }

    internal static (int Percent, ChargeState Charge)? ParseDualSense(byte[] r)
    {
        int at = r.Length >= 64 && r[0] == 0x01 ? 53
               : r.Length >= 78 && r[0] == 0x31 ? 54
               : -1;
        if (at < 0) return null;
        int level = r[at] & 0x0F;
        int status = r[at] >> 4;
        return status switch
        {
            0x0 => (Math.Min(level * 10 + 5, 100), ChargeState.Discharging),
            0x1 => (Math.Min(level * 10 + 5, 100), ChargeState.Charging),
            0x2 => (100, ChargeState.Full),
            _ => null, // errores de temperatura o voltaje: sin dato fiable
        };
    }

    internal static (int Percent, ChargeState Charge)? ParseDualShock4(byte[] r)
    {
        int at = r.Length >= 64 && r[0] == 0x01 ? 30
               : r.Length >= 78 && r[0] == 0x11 ? 32
               : -1;
        if (at < 0) return null;
        int level = r[at] & 0x0F;
        bool cable = (r[at] & 0x10) != 0;
        if (cable)
        {
            if (level < 10) return (level * 10 + 5, ChargeState.Charging);
            if (level is 10 or 11) return (100, ChargeState.Full);
            return null;
        }
        if (level < 10) return (level * 10 + 5, ChargeState.Discharging);
        if (level == 10) return (100, ChargeState.Discharging);
        return null;
    }
}
