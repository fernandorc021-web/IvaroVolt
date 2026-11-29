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
        [0x100A] = "GameSir G7 Pro",   // edición Xbox («G7 Pro XBox» en GameSir Nexus); no contesta a 0F 0B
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

        // Modo Xbox (GIP), p. ej. con GameSir Nexus abierto: Windows puede dar la batería real del mando. Se usa para los
        // que no contestaron por HID y para los que en ese modo ya no muestran su colección HID.
        foreach (var (pid, wgiName, percent, charge) in GamingInput.GameSir())
        {
            string name = Models.TryGetValue(pid, out var n) ? n : SapJoyModels.TryGetValue(pid, out var s) ? s
                        : string.IsNullOrEmpty(wgiName) ? "Mando GameSir" : wgiName;
            string id = $"gamesir:{name.ToLowerInvariant().Replace(' ', '-')}";
            if (results.TryGetValue(id, out var existing) && existing.Link == LinkState.Online) continue;
            results[id] = new BatteryReading(id, name, DeviceKind.Controller, percent, charge, LinkState.Online, Name);
            _silent[pid] = 0;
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

    /// <summary>
    /// Pide el informe 0x12. Algunos modelos (p. ej. el G7 Pro edición Xbox, 3537:100A) no usan ID de informe en esa
    /// colección: Windows rechaza un primer byte 0F y hay que mandar 00 0F 0B. Se prueban las formas en orden y se deja
    /// constancia de cada intento en el registro detallado para el diagnóstico.
    /// </summary>
    BatteryReading QueryState(HidInfo info, string name)
    {
        using var channel = HidChannel.Open(info);
        if (channel is not null)
        {
            using var reader = new HidMultiReader(channel);
            reader.Drain(8);
            int length = Math.Max(channel.Info.OutputLength, StatusRequest.Length + 1);
            var withId = new byte[length];
            StatusRequest.CopyTo(withId, 0);
            var withoutId = new byte[length];
            StatusRequest.CopyTo(withoutId, 1);

            var attempts = new (string Label, Func<bool> Send)[]
            {
                ("0F 0B", () => channel.Write(withId, 300)),
                ("00 0F 0B", () => channel.Write(withoutId, 300)),
                ("0F 0B por control", () => channel.SetOutputReport(withId)),
                ("00 0F 0B por control", () => channel.SetOutputReport(withoutId)),
            };
            foreach (var (label, send) in attempts)
            {
                if (!send())
                {
                    Log.Debug($"GameSir {info.Pid:X4} -> {label}: no se pudo enviar (error {channel.LastWriteError})");
                    continue;
                }
                Log.Debug($"GameSir {info.Pid:X4} -> {label}: enviado");
                if (WaitState(reader, info, name, 1000) is { } reading) return reading;
            }
        }
        return new BatteryReading("", name, DeviceKind.Controller, null, ChargeState.Unknown, LinkState.NoResponse, Name);
    }

    BatteryReading? WaitState(HidMultiReader reader, HidInfo info, string name, int timeoutMs)
    {
        long deadline = Environment.TickCount64 + timeoutMs;
        int frames = 0;
        for (int i = 0; i < 40; i++)
        {
            int remaining = (int)(deadline - Environment.TickCount64);
            if (remaining <= 0) break;
            var frame = reader.Next(remaining);
            if (frame is null) break;
            frames++;
            if (i < 3) Log.Debug($"GameSir {info.Pid:X4} <- {Log.Hex(frame, 40)}");
            if (ParseState(frame) is { } p)
            {
                var charge = p.Charging ? (p.Percent >= 100 ? ChargeState.Full : ChargeState.Charging) : ChargeState.Discharging;
                return new BatteryReading("", name, DeviceKind.Controller, p.Percent, charge, LinkState.Online, Name);
            }
        }
        if (frames == 0) Log.Debug($"GameSir {info.Pid:X4}: sin respuesta en {timeoutMs} ms");
        return null;
    }

    /// <summary>
    /// Informe 0x12: [35] estado de carga (1 = cargando) y [36] batería en %. Un informe todo a cero se ignora.
    /// En colecciones sin ID de informe Windows antepone un 00, así que todo va un byte más adelante.
    /// </summary>
    internal static (int Percent, bool Charging)? ParseState(byte[] frame)
    {
        int shift = frame.Length > 1 && frame[0] == 0x00 && frame[1] == StateReport ? 1 : 0;
        if (frame.Length <= LevelByte + shift || frame[shift] != StateReport) return null;
        byte level = frame[LevelByte + shift], charging = frame[ChargeByte + shift];
        if (level > 100) return null;
        if (charging == 0 && level == 0) return null; // se envía antes del real al cargar
        return (level, charging == 1);
    }
}
