using IvaroVolt.Native;

namespace IvaroVolt.Devices;

/// <summary>
/// HyperX (VID 03F0, HP). Cada familia usa su propio intercambio de informes; todos son de solo lectura:
///
/// · NGENUITY (Pulsefire Haste 2, Cloud Alpha 2): salida 50 02 → entrada 51 02 [batería] [carga] …
/// · Cloud II Wireless: salida 06 FF BB 02 → 06 FF BB 02 … [7]=batería · 06 FF BB 03 → [4]=1 cargando
/// · Cloud III Wireless / Cloud II Core: salida 66 89 → 66 (89|0D) … [4]=batería · 66 8A → 66 (8A|0C) [2]=1/2 cargando
///   (algunos receptores en Windows solo aceptan el paquete como informe de función)
/// · Cloud III S: salida 0C 02 03 01 00 06 → entrada 0C … [5]=06 [6]=batería · orden 48 → [6]=1 cargando
/// · Cloud Alpha Wireless: salida 21 BB 0B → 21 BB 0B [3]=batería · 21 BB 0C → [3]=1 cargando
///
/// Protocolos documentados por HeadsetControl, HyperHeadset y HaloBattery (MIT), a partir de capturas de NGENUITY.
/// </summary>
public sealed class HyperXProvider : IBatteryProvider
{
    const ushort Vid = 0x03F0;
    const int ReplyMs = 700;

    delegate int? Parser(byte[] r);
    delegate bool? ChargeParser(byte[] r);

    sealed record Family(
        string Key,
        ushort UsagePage,
        ushort? Usage,
        byte[] LevelRequest,
        Parser ParseLevel,
        byte[]? ChargeRequest,
        ChargeParser? ParseCharge,
        bool FeatureFallback = false);

    sealed record Model(string Name, DeviceKind Kind, Family Family, string Group);

    static readonly Family Ngenuity = new("ngenuity", 0xFF00, 0x0001,
        [0x50, 0x02], r => r.Length > 3 && r[0] == 0x51 && r[1] == 0x02 && r[2] <= 100 ? r[2] : null,
        null, null);

    static readonly Family Alpha2 = new("alpha2", 0xFF13, 0xFF00,
        [0x50, 0x02], r => r.Length > 6 && r[0] == 0x51 && r[1] == 0x02 && r[2] <= 100 ? r[2] : null,
        null, null);

    static readonly Family Cloud2 = new("cloud2", 0xFF90, 0x0303,
        [0x06, 0xFF, 0xBB, 0x02, 0x00], r => r.Length > 7 && r[0] == 0x06 && r[1] == 0xFF && r[2] == 0xBB && r[3] == 0x02 && r[7] <= 100 ? r[7] : null,
        [0x06, 0xFF, 0xBB, 0x03, 0x00], r => r.Length > 4 && r[0] == 0x06 && r[1] == 0xFF && r[2] == 0xBB && r[3] == 0x03 ? r[4] == 1 : null);

    static readonly Family Cloud3 = new("cloud3", 0xFF13, 0x0001,
        [0x66, 0x89], r => r.Length > 4 && r[0] == 0x66 && r[1] is 0x89 or 0x0D && (r[2] | r[3]) != 0 && r[4] <= 100 ? r[4] : null,
        [0x66, 0x8A], r => r.Length > 2 && r[0] == 0x66 && r[1] is 0x8A or 0x0C ? r[2] is 1 or 2 : null,
        FeatureFallback: true);

    static readonly Family Cloud3S = new("cloud3s", 0, null,
        [0x0C, 0x02, 0x03, 0x01, 0x00, 0x06], r => r.Length > 6 && r[0] == 0x0C && r[5] == 0x06 && r[6] <= 100 ? r[6] : null,
        [0x0C, 0x02, 0x03, 0x01, 0x00, 0x48], r => r.Length > 6 && r[0] == 0x0C && r[5] == 0x48 && r[6] != 0xFF ? r[6] == 1 : null);

    static readonly Family AlphaWireless = new("alphawireless", 0xFF43, 0x0202,
        [0x21, 0xBB, 0x0B], r => r.Length > 3 && r[0] == 0x21 && r[1] == 0xBB && r[2] == 0x0B && r[3] <= 100 ? r[3] : null,
        [0x21, 0xBB, 0x0C], r => r.Length > 3 && r[0] == 0x21 && r[1] == 0xBB && r[2] == 0x0C ? r[3] == 1 : null);

    static readonly Dictionary<ushort, Model> Models = new()
    {
        [0x0D97] = new("HyperX Pulsefire Haste 2 Wireless", DeviceKind.Mouse, Ngenuity, "haste2"),
        [0x0F98] = new("HyperX Pulsefire Haste 2 Wireless", DeviceKind.Mouse, Ngenuity, "haste2"),
        [0x08BE] = new("HyperX Cloud Alpha 2", DeviceKind.Headset, Alpha2, "alpha2"),
        [0x0696] = new("HyperX Cloud II Wireless", DeviceKind.Headset, Cloud2, "cloud2"),
        [0x018B] = new("HyperX Cloud II Wireless", DeviceKind.Headset, Cloud2, "cloud2"),
        [0x05B7] = new("HyperX Cloud III Wireless", DeviceKind.Headset, Cloud3, "cloud3"),
        [0x0FCC] = new("HyperX Cloud III Wireless", DeviceKind.Headset, Cloud3, "cloud3"),
        [0x0C9D] = new("HyperX Cloud III Wireless", DeviceKind.Headset, Cloud3, "cloud3"),
        [0x0995] = new("HyperX Cloud II Core Wireless", DeviceKind.Headset, Cloud3, "cloud2core"),
        [0x0795] = new("HyperX Cloud II Core Wireless", DeviceKind.Headset, Cloud3, "cloud2core"),
        [0x02CC] = new("HyperX Cloud III S Wireless", DeviceKind.Headset, Cloud3S, "cloud3s"),
        [0x06BE] = new("HyperX Cloud III S Wireless", DeviceKind.Headset, Cloud3S, "cloud3s"),
        [0x098D] = new("HyperX Cloud Alpha Wireless", DeviceKind.Headset, AlphaWireless, "alphawireless"),
    };

    readonly Dictionary<string, int> _silent = new();
    long _pollCount;

    public string Name => "HyperX";

    public bool Claims(HidInfo hid) => hid.Vid == Vid && Models.ContainsKey(hid.Pid);

    public IEnumerable<BatteryReading> Poll(IReadOnlyList<HidInfo> hid)
    {
        _pollCount++;
        var readings = new Dictionary<string, BatteryReading>();
        foreach (var group in hid.Where(h => h.Vid == Vid && Models.ContainsKey(h.Pid)).GroupBy(h => h.Pid))
        {
            var model = Models[group.Key];
            string id = $"hyperx:{model.Group}";
            int silent = _silent.GetValueOrDefault(model.Group);

            BatteryReading reading;
            if (silent >= 3 && _pollCount % 5 != 0)
            {
                reading = new BatteryReading(id, model.Name, model.Kind, null, ChargeState.Unknown, LinkState.Asleep, Name);
            }
            else
            {
                reading = Read(group.Key, model, group.ToList()) with { Id = id };
                _silent[model.Group] = reading.Link == LinkState.Online ? 0 : silent + 1;
            }

            // Algunos receptores aparecen con dos identificadores a la vez: gana la lectura válida, y si carga, mejor.
            if (!readings.TryGetValue(id, out var existing)
                || existing.Link != LinkState.Online && reading.Link == LinkState.Online
                || reading.Link == LinkState.Online && reading.Charge is ChargeState.Charging or ChargeState.Full)
                readings[id] = reading;
        }
        return readings.Values;
    }

    BatteryReading Read(ushort pid, Model model, List<HidInfo> collections)
    {
        var family = model.Family;
        var targets = family.Usage is ushort usage
            ? collections.Where(c => c.UsagePage == family.UsagePage && c.Usage == usage)
            : collections.Where(c => c.UsagePage >= 0xFF00 && c.OutputLength >= family.LevelRequest.Length);

        foreach (var info in targets.Take(3))
        {
            using var channel = HidChannel.Open(info);
            if (channel is null) continue;
            using var reader = new HidMultiReader(channel);
            reader.Drain();

            var level = Ask(channel, reader, family, family.LevelRequest, r => family.ParseLevel(r));
            if (level is not int percent)
            {
                Log.Debug($"HyperX {pid:X4} {info.UsagePage:X4}:{info.Usage:X4}: sin respuesta de batería");
                continue;
            }

            bool? charging = family.ChargeRequest is { } chargeRequest && family.ParseCharge is { } parseCharge
                ? Ask(channel, reader, family, chargeRequest, r => parseCharge(r))
                : null;
            var charge = charging switch
            {
                true => percent >= 100 ? ChargeState.Full : ChargeState.Charging,
                false => ChargeState.Discharging,
                _ => ChargeState.Unknown,
            };
            Log.Debug($"HyperX {pid:X4}: {percent}% {charge}");
            return new BatteryReading("", model.Name, model.Kind, percent, charge, LinkState.Online, Name);
        }

        // El receptor está pero el audífono/ratón no contesta: apagado o dormido.
        return new BatteryReading("", model.Name, model.Kind, null, ChargeState.Unknown, LinkState.Asleep, Name);
    }

    /// <summary>Envía la petición (informe de salida o, si hace falta, de función) y espera una respuesta que la parser acepte.</summary>
    static T? Ask<T>(HidChannel channel, HidMultiReader reader, Family family, byte[] request, Func<byte[], T?> parse)
        where T : struct
    {
        var packet = new byte[Math.Max(channel.Info.OutputLength, request.Length)];
        request.CopyTo(packet, 0);
        bool sent = channel.Write(packet, 300);
        if (!sent && family.FeatureFallback && channel.Info.FeatureLength >= request.Length)
        {
            var feature = new byte[channel.Info.FeatureLength];
            request.CopyTo(feature, 0);
            sent = channel.SetFeature(feature);
            Log.Debug($"HyperX {channel.Info.Pid:X4}: enviado como informe de función ({sent})");
        }
        if (!sent) return null;

        long deadline = Environment.TickCount64 + ReplyMs;
        int frames = 0;
        while (frames++ < 200)
        {
            int remaining = (int)(deadline - Environment.TickCount64);
            if (remaining <= 0) break;
            var r = reader.Next(remaining);
            if (r is null) break;
            if (frames <= 4) Log.Debug($"HyperX {channel.Info.Pid:X4} <- {Log.Hex(r, 10)}");
            if (parse(r) is T value) return value;
        }
        return null;
    }
}
