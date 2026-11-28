using IvaroVolt.Native;

namespace IvaroVolt.Devices;

/// <summary>
/// Mandos GameSir (VID 3537) con receptor 2.4 GHz o cable. Para Windows son un «Xbox 360 Controller» con cable, así que
/// XInput no da su batería. Su segunda colección HID (FFF0:0040, la que usa GameSir Connect) sí:
///
///   petición (informe de salida):  0F 0B …   «leer perfil actual», de solo lectura
///   respuesta (informe de entrada): 12 … [35]=1 cargando · [36]=batería %
///
/// El mando no envía el informe 0x12 por su cuenta: contesta en milisegundos a cualquier petición en esa colección.
/// Protocolo documentado por HaloBattery (MIT) a partir de GameSir Connect 1.11.9; confirmado allí en G7 Pro 8K y
/// Cyclone 2. Para otros modelos con la misma colección se intenta igual, solo con esa petición de lectura.
/// </summary>
public sealed class GameSirProvider : IBatteryProvider
{
    const ushort Vid = 0x3537;
    const byte StateReport = 0x12;
    const int ChargeByte = 35;
    const int LevelByte = 36;
    static readonly byte[] StatusRequest = [0x0F, 0x0B];

    static readonly Dictionary<ushort, string> Models = new()
    {
        [0x100B] = "GameSir Cyclone 2", [0x0575] = "GameSir Cyclone 2",
        [0x10B7] = "GameSir G7 Pro", [0x10B9] = "GameSir G7 Pro", [0x10CB] = "GameSir G7 Pro", [0x10CC] = "GameSir G7 Pro",
        [0x10CD] = "GameSir G7 Pro", [0x10CE] = "GameSir G7 Pro",
        [0x10C5] = "GameSir G7 Pro Aimlabs", [0x10C6] = "GameSir G7 Pro Aimlabs",
        [0x10C7] = "GameSir G7 Pro Nioh 3", [0x10C8] = "GameSir G7 Pro Nioh 3",
        [0x10C9] = "GameSir G7 Pro NBA 2K", [0x10CA] = "GameSir G7 Pro NBA 2K",
        [0x10FD] = "GameSir G7 Pro Golden Apple", [0x10FE] = "GameSir G7 Pro Golden Apple",
    };

    readonly Dictionary<ushort, int> _silent = new();
    long _pollCount;

    public string Name => "GameSir";

    public bool Claims(HidInfo hid) => hid.Vid == Vid;

    public IEnumerable<BatteryReading> Poll(IReadOnlyList<HidInfo> hid)
    {
        _pollCount++;
        // Dos familias: la colección FFF0:0040 (G7 Pro, Cyclone 2…) y la FFA0 de los mandos que GameSir Connect maneja con
        // su DLL «SAPJoyUni» (Nova Pro, Tarantula Pro…).
        var collections = hid.Where(h => h.Vid == Vid && (h.UsagePage == 0xFFF0 && h.Usage == 0x0040 && h.OutputLength >= 2
                                                          || h.UsagePage == 0xFFA0 && h.OutputLength >= 4 && h.InputLength >= 15)).ToList();
        var results = new Dictionary<string, BatteryReading>();
        foreach (var info in collections)
        {
            string name = Models.TryGetValue(info.Pid, out var n) ? n : SapJoyModels.TryGetValue(info.Pid, out var s) ? s : "Mando GameSir";
            string id = $"gamesir:{name.ToLowerInvariant().Replace(' ', '-')}";
            int silent = _silent.GetValueOrDefault(info.Pid);

            BatteryReading reading;
            if (silent >= 3 && _pollCount % 5 != 0)
                reading = new BatteryReading(id, name, DeviceKind.Controller, null, ChargeState.Unknown, LinkState.Asleep, Name);
            else
            {
                reading = Query(info, name) with { Id = id };
                _silent[info.Pid] = reading.Link == LinkState.Online ? 0 : silent + 1;
            }

            if (!results.TryGetValue(id, out var existing) || existing.Link != LinkState.Online)
                results[id] = reading;
        }
        return results.Values;
    }

    // Identificadores de GameSir Connect (modelos «HandleByDll»): el receptor 103E lo comparten Nova Pro y Tarantula Pro.
    static readonly Dictionary<ushort, string> SapJoyModels = new()
    {
        [0x103E] = "Mando GameSir",          // receptor 2.4 GHz (Nova Pro / Tarantula Pro)
        [0x100E] = "GameSir Nova Pro",       // por cable
        [0x1050] = "GameSir Tarantula Pro",  // por cable
    };

    BatteryReading Query(HidInfo info, string name) =>
        info.UsagePage == 0xFFA0 ? QuerySapJoy(info, name) : QueryState(info, name);

    /// <summary>
    /// Orden «GetDeviceInfo» (0x10A) de la DLL SAPJoyUni de GameSir Connect, como informe de salida en la colección FFA0:
    ///   07 03 0A 01 00 … → respuesta con 0A 01 en los bytes 2–3: [4] id, [5–6] firmware, [7–12] MAC, [13] batería, [14] tipo.
    /// Batería 255 = cargando (sin nivel). Es una orden de solo lectura.
    /// </summary>
    static BatteryReading QuerySapJoy(HidInfo info, string name)
    {
        using var channel = HidChannel.Open(info);
        if (channel is not null)
        {
            using var reader = new HidMultiReader(channel);
            reader.Drain(8);
            var request = new byte[Math.Max(channel.Info.OutputLength, 4)];
            request[0] = 0x07;
            request[1] = 0x03;
            request[2] = 0x0A;
            request[3] = 0x01;
            if (channel.Write(request, 300))
            {
                long deadline = Environment.TickCount64 + 600;
                for (int i = 0; i < 40; i++)
                {
                    int remaining = (int)(deadline - Environment.TickCount64);
                    if (remaining <= 0) break;
                    var frame = reader.Next(remaining);
                    if (frame is null) break;
                    if (i < 3) Log.Debug($"GameSir {info.Pid:X4} (SAPJoy) <- {Log.Hex(frame, 16)}");
                    if (ParseDeviceInfo(frame) is { } p)
                        return new BatteryReading("", name, DeviceKind.Controller, p.Percent, p.Charge, LinkState.Online, "GameSir");
                }
            }
            else
            {
                Log.Debug($"GameSir {info.Pid:X4} (SAPJoy): no se pudo escribir la petición");
            }
        }
        return new BatteryReading("", name, DeviceKind.Controller, null, ChargeState.Unknown, LinkState.NoResponse, "GameSir");
    }

    /// <summary>Respuesta a GetDeviceInfo: bytes 2–3 = 0A 01; byte 13 = batería (255 = cargando).</summary>
    internal static (int? Percent, ChargeState Charge)? ParseDeviceInfo(byte[] f)
    {
        if (f.Length < 15 || f[2] != 0x0A || f[3] != 0x01) return null;
        byte battery = f[13];
        if (battery == 255) return (null, ChargeState.Charging);
        return (Math.Min((int)battery, 100), battery >= 100 ? ChargeState.Full : ChargeState.Discharging);
    }

    BatteryReading QueryState(HidInfo info, string name)
    {
        using var channel = HidChannel.Open(info);
        if (channel is not null)
        {
            using var reader = new HidMultiReader(channel);
            reader.Drain(8);
            var request = new byte[Math.Max(channel.Info.OutputLength, StatusRequest.Length)];
            StatusRequest.CopyTo(request, 0);
            if (channel.Write(request, 300))
            {
                long deadline = Environment.TickCount64 + 1000;
                for (int i = 0; i < 40; i++)
                {
                    int remaining = (int)(deadline - Environment.TickCount64);
                    if (remaining <= 0) break;
                    var frame = reader.Next(remaining);
                    if (frame is null) break;
                    if (i < 3) Log.Debug($"GameSir {info.Pid:X4} <- {Log.Hex(frame, 8)} … [35..36] {Log.Hex(frame.Length > LevelByte ? frame[ChargeByte..(LevelByte + 1)] : null)}");
                    var parsed = ParseState(frame);
                    if (parsed is { } p)
                    {
                        var charge = p.Charging ? (p.Percent >= 100 ? ChargeState.Full : ChargeState.Charging) : ChargeState.Discharging;
                        return new BatteryReading("", name, DeviceKind.Controller, p.Percent, charge, LinkState.Online, Name);
                    }
                }
            }
        }
        return new BatteryReading("", name, DeviceKind.Controller, null, ChargeState.Unknown, LinkState.NoResponse, Name);
    }

    /// <summary>Informe 0x12: [35] estado de carga (1 = cargando) y [36] batería en %. Un informe todo a cero se ignora.</summary>
    internal static (int Percent, bool Charging)? ParseState(byte[] frame)
    {
        if (frame.Length <= LevelByte || frame[0] != StateReport) return null;
        if (frame[LevelByte] > 100) return null;
        if (frame[ChargeByte] == 0 && frame[LevelByte] == 0) return null; // se envía antes del real al cargar
        return (frame[LevelByte], frame[ChargeByte] == 1);
    }
}
