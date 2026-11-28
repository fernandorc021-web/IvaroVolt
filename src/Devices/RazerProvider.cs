using IvaroVolt.Native;

namespace IvaroVolt.Devices;

/// <summary>
/// Razer (VID 1532): ratones, teclados y audífonos con receptor HyperSpeed o cable, con el informe de función de
/// 90 bytes que usan Synapse y OpenRazer. Solo lectura.
///
///   [0] estado (00 en la petición · 02 correcto, 01 ocupado, 03 fallo, 04 sin respuesta del dispositivo, 05 no soportado)
///   [1] id de transacción (0x1F la mayoría de ratones, 0x3F audífonos, 0x9F teclados por receptor, 0xFF los antiguos)
///   [5] tamaño de datos · [6] clase de orden (07 = energía) · [7] orden (80 = batería, 84 = cargando)
///   [8…87] argumentos (arg[1] = valor) · [88] CRC = XOR de los bytes 2…87
/// En Windows el búfer lleva delante el ID de informe 0 (91 bytes).
///
/// Batería 0–255 → porcentaje. Modelos e ids de transacción según OpenRazer y HaloBattery (MIT).
/// </summary>
public sealed class RazerProvider : IBatteryProvider
{
    const ushort Vid = 0x1532;
    const int ReportLength = 91;

    const byte StatusBusy = 0x01;
    const byte StatusOk = 0x02;
    const byte StatusTimeout = 0x04;

    static readonly byte[] TransactionIds = [0x1F, 0x3F, 0xFF, 0x9F, 0x08];
    static readonly string[] WirelessWords = ["hyperspeed", "wireless", "receiver", "dongle", "dock"];

    sealed record Model(string Name, byte Tid, DeviceKind Kind = DeviceKind.Mouse);

    static readonly Dictionary<ushort, Model> Models = new()
    {
        // Audífonos con el protocolo estándar.
        [0x0528] = new("Razer BlackShark V2 Pro", 0x3F, DeviceKind.Headset),
        [0x0555] = new("Razer BlackShark V2 Pro", 0x3F, DeviceKind.Headset),
        [0x0556] = new("Razer BlackShark V2 Pro", 0x3F, DeviceKind.Headset),
        [0x0557] = new("Razer BlackShark V2 Pro", 0x3F, DeviceKind.Headset),
        [0x00A4] = new("Razer Mouse Dock Pro", 0x1F),
        // Teclados (receptor 0x9F · cable 0x1F/0x3F).
        [0x0290] = new("Razer DeathStalker V2 Pro", 0x9F, DeviceKind.Keyboard),
        [0x0292] = new("Razer DeathStalker V2 Pro", 0x1F, DeviceKind.Keyboard),
        [0x0296] = new("Razer DeathStalker V2 Pro TKL", 0x9F, DeviceKind.Keyboard),
        [0x0298] = new("Razer DeathStalker V2 Pro TKL", 0x1F, DeviceKind.Keyboard),
        [0x0271] = new("Razer BlackWidow V3 Mini HyperSpeed", 0x9F, DeviceKind.Keyboard),
        [0x0258] = new("Razer BlackWidow V3 Mini HyperSpeed", 0x1F, DeviceKind.Keyboard),
        [0x02BA] = new("Razer BlackWidow V4 Mini HyperSpeed", 0x9F, DeviceKind.Keyboard),
        [0x02B9] = new("Razer BlackWidow V4 Mini HyperSpeed", 0x1F, DeviceKind.Keyboard),
        [0x02D5] = new("Razer BlackWidow V4 Tenkeyless HyperSpeed", 0x9F, DeviceKind.Keyboard),
        [0x02D7] = new("Razer BlackWidow V4 Tenkeyless HyperSpeed", 0x1F, DeviceKind.Keyboard),
        [0x025A] = new("Razer BlackWidow V3 Pro", 0x3F, DeviceKind.Keyboard),
        [0x025C] = new("Razer BlackWidow V3 Pro", 0x9F, DeviceKind.Keyboard),
        [0x027B] = new("Razer Pro Type Ultra", 0x9F, DeviceKind.Keyboard),
        // Ratones (receptor y cable de un mismo ratón comparten nombre).
        [0x001F] = new("Razer Naga Epic", 0xFF), [0x0024] = new("Razer Mamba (2012)", 0xFF),
        [0x0025] = new("Razer Mamba (2012)", 0xFF), [0x0032] = new("Razer Ouroboros", 0xFF),
        [0x003E] = new("Razer Naga Epic Chroma", 0xFF), [0x003F] = new("Razer Naga Epic Chroma", 0xFF),
        [0x0044] = new("Razer Mamba", 0xFF), [0x0045] = new("Razer Mamba", 0xFF),
        [0x0059] = new("Razer Lancehead", 0x3F), [0x005A] = new("Razer Lancehead", 0x3F),
        [0x0062] = new("Razer Atheris", 0x1F),
        [0x006F] = new("Razer Lancehead Wireless", 0x1F), [0x0070] = new("Razer Lancehead Wireless", 0x1F),
        [0x0072] = new("Razer Mamba Wireless", 0x3F), [0x0073] = new("Razer Mamba Wireless", 0x3F),
        [0x0077] = new("Razer Pro Click", 0x1F), [0x0080] = new("Razer Pro Click", 0x1F),
        [0x007A] = new("Razer Viper Ultimate", 0xFF), [0x007B] = new("Razer Viper Ultimate", 0xFF),
        [0x007C] = new("Razer DeathAdder V2 Pro", 0x3F), [0x007D] = new("Razer DeathAdder V2 Pro", 0x3F),
        [0x0083] = new("Razer Basilisk X HyperSpeed", 0xFF),
        [0x0086] = new("Razer Basilisk Ultimate", 0x1F), [0x0088] = new("Razer Basilisk Ultimate", 0x1F),
        [0x008F] = new("Razer Naga Pro", 0x1F), [0x0090] = new("Razer Naga Pro", 0x1F),
        [0x0094] = new("Razer Orochi V2", 0x1F), [0x009A] = new("Razer Pro Click Mini", 0x1F),
        [0x009C] = new("Razer DeathAdder V2 X HyperSpeed", 0x1F),
        [0x009E] = new("Razer Viper Mini SE", 0x1F), [0x009F] = new("Razer Viper Mini SE", 0x1F),
        [0x00A5] = new("Razer Viper V2 Pro", 0x1F), [0x00A6] = new("Razer Viper V2 Pro", 0x1F),
        [0x00A7] = new("Razer Naga V2 Pro", 0x1F), [0x00A8] = new("Razer Naga V2 Pro", 0x1F),
        [0x00AA] = new("Razer Basilisk V3 Pro", 0x1F), [0x00AB] = new("Razer Basilisk V3 Pro", 0x1F),
        [0x00AF] = new("Razer Cobra Pro", 0x1F), [0x00B0] = new("Razer Cobra Pro", 0x1F),
        [0x00B3] = new("Razer HyperPolling Dongle", 0x1F), [0x00B4] = new("Razer Naga V2 HyperSpeed", 0x1F),
        [0x00B6] = new("Razer DeathAdder V3 Pro", 0x1F), [0x00B7] = new("Razer DeathAdder V3 Pro", 0x1F),
        [0x00B8] = new("Razer Viper V3 HyperSpeed", 0x1F), [0x00B9] = new("Razer Basilisk V3 X HyperSpeed", 0x1F),
        [0x00BE] = new("Razer DeathAdder V4 Pro", 0x1F), [0x00BF] = new("Razer DeathAdder V4 Pro", 0x1F),
        [0x00C0] = new("Razer Viper V3 Pro", 0x1F), [0x00C1] = new("Razer Viper V3 Pro", 0x1F),
        [0x00C2] = new("Razer DeathAdder V3 Pro", 0x1F), [0x00C3] = new("Razer DeathAdder V3 Pro", 0x1F),
        [0x00C4] = new("Razer DeathAdder V3 HyperSpeed", 0x1F), [0x00C5] = new("Razer DeathAdder V3 HyperSpeed", 0x1F),
        [0x00C7] = new("Razer Pro Click V2 Vertical Edition", 0x1F), [0x00C8] = new("Razer Pro Click V2 Vertical Edition", 0x1F),
        [0x00CC] = new("Razer Basilisk V3 Pro 35K", 0x1F), [0x00CD] = new("Razer Basilisk V3 Pro 35K", 0x1F),
        [0x00D0] = new("Razer Pro Click V2", 0x1F), [0x00D1] = new("Razer Pro Click V2", 0x1F),
        [0x00D3] = new("Razer Basilisk Mobile", 0x1F), [0x00D4] = new("Razer Basilisk Mobile", 0x1F),
        [0x00D6] = new("Razer Basilisk V3 Pro 35K Phantom Green", 0x1F), [0x00D7] = new("Razer Basilisk V3 Pro 35K Phantom Green", 0x1F),
        [0x00DE] = new("Razer Viper V3 Pro SE", 0x1F), [0x00DF] = new("Razer Viper V3 Pro SE", 0x1F),
        [0x00E2] = new("Razer Basilisk V4 Pro", 0x1F), [0x00E3] = new("Razer Basilisk V4 Pro", 0x1F),
        [0x00E5] = new("Razer Viper V4 Pro", 0x1F), [0x00E6] = new("Razer Viper V4 Pro", 0x1F),
    };

    // Teclados que atienden en una interfaz USB concreta (OpenRazer): se prueba primero.
    static readonly Dictionary<ushort, int> PreferredInterface = new()
    {
        [0x0290] = 2, [0x0296] = 2, [0x02D5] = 2,
        [0x0292] = 3, [0x0298] = 3, [0x02D7] = 3, [0x0271] = 3, [0x0258] = 3, [0x02BA] = 3, [0x02B9] = 3,
    };

    // Con su propio protocolo (no el estándar): no se les envía nada.
    static readonly HashSet<ushort> Excluded = [0x057A, 0x0577, 0x057D, 0x057C, 0x0536, 0x0550, 0x0552];

    readonly Dictionary<ushort, (string Path, byte Tid)> _working = new();
    readonly Dictionary<ushort, int> _silent = new();
    long _pollCount;

    public string Name => "Razer";

    public bool Claims(HidInfo hid) => hid.Vid == Vid && IsCandidate(hid.Pid, hid.Product);

    static bool IsCandidate(ushort pid, string product) =>
        !Excluded.Contains(pid) && (Models.ContainsKey(pid)
                                    || WirelessWords.Any(w => product.Contains(w, StringComparison.OrdinalIgnoreCase)));

    public IEnumerable<BatteryReading> Poll(IReadOnlyList<HidInfo> hid)
    {
        _pollCount++;
        var byPid = hid.Where(h => h.Vid == Vid && IsCandidate(h.Pid, h.Product)).GroupBy(h => h.Pid);

        // Receptor y cable de un mismo dispositivo se agrupan por nombre; gana la lectura que esté cargando (el cable).
        var readings = new Dictionary<string, BatteryReading>();
        foreach (var group in byPid)
        {
            ushort pid = group.Key;
            var model = Models.TryGetValue(pid, out var m)
                ? m
                : new Model(CleanName(group.First().Product), 0x1F, GuessKind(group.First().Product));
            string id = $"razer:{model.Name.ToLowerInvariant().Replace(' ', '-')}";

            var reading = Read(pid, model, group.ToList());
            if (reading is null) continue;
            reading = reading with { Id = id };

            if (!readings.TryGetValue(id, out var existing)
                || existing.Link != LinkState.Online && reading.Link == LinkState.Online
                || reading.Charge is ChargeState.Charging or ChargeState.Full && reading.Link == LinkState.Online)
                readings[id] = reading;
        }
        return readings.Values;
    }

    BatteryReading? Read(ushort pid, Model model, List<HidInfo> collections)
    {
        int silent = _silent.GetValueOrDefault(pid);
        if (silent >= 3 && _pollCount % 5 != 0)
            return new BatteryReading("", model.Name, model.Kind, null, ChargeState.Unknown, LinkState.Asleep, Name);

        var candidates = collections.Where(c => c.FeatureLength >= ReportLength).ToList();
        if (candidates.Count == 0) return null;

        // Primero lo que funcionó antes; si no, interfaz preferida y luego el resto.
        var attempts = new List<(HidInfo Info, byte Tid)>();
        if (_working.TryGetValue(pid, out var known) && candidates.FirstOrDefault(c => c.Path == known.Path) is { } knownInfo)
            attempts.Add((knownInfo, known.Tid));
        var ordered = candidates.OrderBy(c => PreferredInterface.TryGetValue(pid, out int mi)
            && c.Path.Contains($"&mi_{mi:00}", StringComparison.OrdinalIgnoreCase) ? 0 : 1);
        foreach (var c in ordered)
            foreach (var tid in TransactionIds.OrderBy(t => t == model.Tid ? 0 : 1))
                if (!attempts.Contains((c, tid))) attempts.Add((c, tid));

        bool asleep = false;
        foreach (var (info, tid) in attempts.Take(10))
        {
            using var channel = HidChannel.Open(info);
            if (channel is null) continue;

            var (status, raw) = Query(channel, tid, 0x07, 0x80);
            if (status == StatusOk && raw is byte value)
            {
                _working[pid] = (info.Path, tid);
                _silent[pid] = 0;
                int percent = (int)Math.Round(value * 100 / 255.0);
                var (chargeStatus, chargeRaw) = Query(channel, tid, 0x07, 0x84);
                var charge = chargeStatus == StatusOk && chargeRaw is byte c
                    ? (c == 1 ? (percent >= 100 ? ChargeState.Full : ChargeState.Charging) : ChargeState.Discharging)
                    : ChargeState.Unknown;
                Log.Debug($"Razer {pid:X4} tid {tid:X2}: {value} → {percent}% {charge}");
                return new BatteryReading("", model.Name, model.Kind, percent, charge, LinkState.Online, Name);
            }
            if (status == StatusTimeout && _working.TryGetValue(pid, out var w) && w.Path == info.Path && w.Tid == tid)
            {
                // El receptor responde pero el dispositivo no: dormido o apagado.
                asleep = true;
                break;
            }
        }

        _silent[pid] = silent + 1;
        if (asleep || _working.ContainsKey(pid))
            return new BatteryReading("", model.Name, model.Kind, null, ChargeState.Unknown, LinkState.Asleep, Name);
        return null; // nunca respondió: probablemente no tiene batería
    }

    /// <summary>Envía una orden y espera su respuesta. (estado, arg[1]) — arg null si la respuesta no es de esta orden.</summary>
    static (byte? Status, byte? Value) Query(HidChannel channel, byte tid, byte commandClass, byte commandId)
    {
        var request = BuildRequest(tid, commandClass, commandId, channel.Info.FeatureLength);
        if (!channel.SetFeature(request))
        {
            Log.Debug($"Razer {channel.Info.Pid:X4}: SetFeature falló (tid {tid:X2})");
            return (null, null);
        }

        long deadline = Environment.TickCount64 + 1000;
        int sends = 1, foreign = 0;
        Thread.Sleep(60);
        while (true)
        {
            var r = channel.GetFeature(0x00);
            if (r is null || r.Length < ReportLength) return (null, null);
            var (status, value) = ParseReply(r, commandClass, commandId);
            bool isForeign = status == StatusOk && value is null; // respuesta a otra app (Synapse, RGB…)
            if (Environment.TickCount64 < deadline && (status == StatusBusy || isForeign))
            {
                if (isForeign && ++foreign % 4 == 0 && sends < 3)
                {
                    channel.SetFeature(request);
                    sends++;
                }
                Thread.Sleep(80);
                continue;
            }
            Log.Debug($"Razer {channel.Info.Pid:X4} tid {tid:X2} {commandClass:X2}:{commandId:X2} <- estado {status:X2} {Log.Hex(r[1..], 12)}");
            return (status, value);
        }
    }

    internal static byte[] BuildRequest(byte tid, byte commandClass, byte commandId, int length = ReportLength)
    {
        var buffer = new byte[Math.Max(length, ReportLength)];
        // buffer[0] = ID de informe 0; el mensaje de 90 bytes empieza en buffer[1].
        buffer[1 + 1] = tid;
        buffer[1 + 5] = 0x02;
        buffer[1 + 6] = commandClass;
        buffer[1 + 7] = commandId;
        byte crc = 0;
        for (int i = 2; i < 88; i++) crc ^= buffer[1 + i];
        buffer[1 + 88] = crc;
        return buffer;
    }

    /// <summary>Respuesta con el ID de informe delante: [1] estado, [7] clase, [8] orden, [10] valor.</summary>
    internal static (byte Status, byte? Value) ParseReply(byte[] r, byte commandClass, byte commandId)
    {
        byte status = r[1];
        if (r[1 + 6] != commandClass || r[1 + 7] != commandId) return (status, null);
        return (status, r[1 + 9]);
    }

    static string CleanName(string product)
    {
        var name = product.Trim();
        if (name.Length == 0) return "Dispositivo Razer";
        return name.StartsWith("Razer", StringComparison.OrdinalIgnoreCase) ? name : $"Razer {name}";
    }

    static DeviceKind GuessKind(string product)
    {
        var p = product.ToLowerInvariant();
        if (p.Contains("blackshark") || p.Contains("barracuda") || p.Contains("kraken") || p.Contains("nari")) return DeviceKind.Headset;
        if (p.Contains("widow") || p.Contains("huntsman") || p.Contains("deathstalker") || p.Contains("ornata") || p.Contains("type")) return DeviceKind.Keyboard;
        return DeviceKind.Mouse;
    }
}
