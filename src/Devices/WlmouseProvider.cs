using IvaroVolt.Native;

namespace IvaroVolt.Devices;

/// <summary>
/// Ratones WLMOUSE (VID 36A7). Solo lectura.
///
/// 1. Pregunta de estado 0x83 por informe de función (feature report) en la colección de fabricante FFFF:0000.
///    Petición:  00 00 00 02 02 00 83 00 … (ID de informe 0 + datos, longitud de la colección)
///    Respuesta: … [A0|A1|A2] 00 02 02 00 83 [cargando] [batería %] …
///    Se prueba además el mismo mensaje desplazado un byte, porque no todos los receptores lo colocan igual,
///    y la respuesta se busca en cualquier posición del informe.
/// 2. Si no contesta, se escucha el "latido" que el ratón envía solo: 03 00 [batería %] [cargando].
///
/// Un receptor que no contesta varias veces seguidas solo se vuelve a consultar cada 5 ciclos,
/// para no gastar tiempo cuando el ratón está apagado.
/// </summary>
public sealed class WlmouseProvider : IBatteryProvider
{
    const ushort Vid = 0x36A7;

    sealed record Model(string Name, bool Receiver, string Group);

    static readonly Dictionary<ushort, Model> Models = new()
    {
        [0xA870] = new("WLMOUSE Beast X Pro", true, "beastxpro"),
        [0xA871] = new("WLMOUSE Beast X Pro", false, "beastxpro"),
        [0xA882] = new("WLMOUSE Beast X", true, "beastx8k"),
        [0xA883] = new("WLMOUSE Beast X 8K", true, "beastx8k"),
        [0xA884] = new("WLMOUSE Beast X 8K", false, "beastx8k"),
        [0xA868] = new("WLMOUSE Beast X Mini Pro", true, "beastxminipro"),
        [0xA869] = new("WLMOUSE Beast X Mini Pro", false, "beastxminipro"),
        [0xA885] = new("WLMOUSE Beast X Mini", true, "beastxmini"),
        [0xA880] = new("WLMOUSE Beast X Max", true, "beastxmax"),
        [0xA881] = new("WLMOUSE Beast X Max", false, "beastxmax"),
        [0xA878] = new("WLMOUSE Sword X 8K", true, "swordx"),
        [0xA874] = new("WLMOUSE YING", true, "ying"),
        [0xA866] = new("WLMOUSE Miao 8K", true, "miao"),
        [0xA867] = new("WLMOUSE Miao", false, "miao"),
    };

    // El Beast X 4K usa otro protocolo: no le enviamos nada.
    static readonly HashSet<ushort> Excluded = [0xA887, 0xA888];

    // Mismo mensaje en las dos posiciones conocidas (índice 0 = ID de informe).
    static readonly byte[][] Requests =
    [
        [0x00, 0x00, 0x00, 0x02, 0x02, 0x00, 0x83],
        [0x00, 0x00, 0x00, 0x00, 0x02, 0x02, 0x00, 0x83],
    ];

    const int RepliesPerRequest = 15;
    const int ReplyIntervalMs = 40;
    const int HeartbeatListenMs = 1500;
    const int MaxHeartbeatFrames = 400;

    readonly Dictionary<string, int> _silentPolls = new();
    long _pollCount;

    public string Name => "WLMOUSE";

    public bool Claims(HidInfo hid) => hid.Vid == Vid;

    public IEnumerable<BatteryReading> Poll(IReadOnlyList<HidInfo> hid)
    {
        _pollCount++;
        var byPid = hid.Where(h => h.Vid == Vid && !Excluded.Contains(h.Pid)).GroupBy(h => h.Pid);

        // Un mismo ratón puede aparecer por el receptor y por el cable a la vez: se agrupan.
        var groups = new Dictionary<string, List<(Model Model, ushort Pid, List<HidInfo> Collections)>>();
        foreach (var pidGroup in byPid)
        {
            var model = Models.TryGetValue(pidGroup.Key, out var m)
                ? m
                : new Model($"WLMOUSE (PID {pidGroup.Key:X4})", true, $"pid{pidGroup.Key:x4}");
            if (!groups.TryGetValue(model.Group, out var list)) groups[model.Group] = list = [];
            list.Add((model, pidGroup.Key, pidGroup.ToList()));
        }

        foreach (var (group, sources) in groups)
        {
            string id = $"wlmouse:{group}";
            string name = sources[0].Model.Name;

            int silent = _silentPolls.GetValueOrDefault(group);
            if (silent >= 3 && _pollCount % 5 != 0)
            {
                Log.Debug($"WLMOUSE {group}: sin respuesta {silent} veces, se reintenta cada 5 ciclos");
                yield return new BatteryReading(id, name, DeviceKind.Mouse, null, ChargeState.Unknown, LinkState.NoResponse, Name);
                continue;
            }

            BatteryReading? best = null;
            // El cable primero: si está enchufado, ahí el estado de carga es fiable.
            foreach (var (model, pid, collections) in sources.OrderBy(s => s.Model.Receiver ? 1 : 0))
            {
                var reading = Query(model, pid, collections);
                if (reading is { Link: LinkState.Online })
                {
                    best = reading;
                    break;
                }
                best ??= reading;
            }

            _silentPolls[group] = best is { Link: LinkState.Online } ? 0 : silent + 1;
            yield return best is not null
                ? best with { Id = id, Name = name }
                : new BatteryReading(id, name, DeviceKind.Mouse, null, ChargeState.Unknown, LinkState.NoResponse, Name);
        }
    }

    BatteryReading? Query(Model model, ushort pid, List<HidInfo> collections)
    {
        BatteryReading? asleep = null;
        foreach (var collection in collections.Where(c => c.UsagePage == 0xFFFF && c.Usage == 0 && c.FeatureLength >= 9))
        {
            var reading = QueryFeature(collection, model, pid);
            if (reading is { Link: LinkState.Online }) return reading;
            asleep ??= reading;
        }

        var heartbeat = ListenHeartbeat(collections, model, pid);
        return heartbeat ?? asleep;
    }

    static BatteryReading? QueryFeature(HidInfo info, Model model, ushort pid)
    {
        using var channel = HidChannel.Open(info);
        if (channel is null) return null;

        byte[]? lastLogged = null;
        foreach (var template in Requests)
        {
            var request = new byte[info.FeatureLength];
            template.CopyTo(request, 0);
            if (!channel.SetFeature(request))
            {
                Log.Debug($"WLMOUSE {pid:X4}: SetFeature falló ({Log.Hex(template)})");
                continue;
            }
            Log.Debug($"WLMOUSE {pid:X4} -> {Log.Hex(template)}");

            for (int i = 0; i < RepliesPerRequest; i++)
            {
                Thread.Sleep(i == 0 ? 15 : ReplyIntervalMs);
                var r = channel.GetFeature(0x00);
                if (r is null) continue;
                if (lastLogged is null || !r.AsSpan().SequenceEqual(lastLogged))
                {
                    Log.Debug($"WLMOUSE {pid:X4} <- {Log.Hex(r, 24)}");
                    lastLogged = r;
                }

                var (percent, charging, asleep) = ParseFeature(r);
                if (asleep)
                    return new BatteryReading("", model.Name, DeviceKind.Mouse, null, ChargeState.Unknown, LinkState.Asleep, "WLMOUSE");
                if (percent is int p)
                    return Online(model, p, charging);
            }
        }
        return null;
    }

    /// <summary>Busca "estado 00 02 02 00 83 carga batería" en cualquier posición del informe.</summary>
    internal static (int? Percent, bool Charging, bool Asleep) ParseFeature(byte[] r)
    {
        for (int i = 5; i + 2 < r.Length; i++)
        {
            if (r[i] != 0x83 || r[i - 1] != 0x00 || r[i - 2] != 0x02 || r[i - 3] != 0x02) continue;
            byte status = r[i - 5];
            if (status == 0xA0) return (null, false, true);
            if (status is 0xA1 or 0xA2 && r[i + 2] <= 100) return (r[i + 2], r[i + 1] != 0, false);
        }
        return (null, false, false);
    }

    /// <summary>Latido que el ratón envía por su cuenta: 03 00 [batería] [cargando], con o sin ID de informe delante.</summary>
    internal static (int? Percent, bool Charging) ParseHeartbeat(byte[] d)
    {
        foreach (int off in new[] { 0, 1 })
            if (d.Length >= off + 4 && d[off] == 0x03 && d[off + 1] == 0x00 && d[off + 2] <= 100)
                return (d[off + 2], d[off + 3] != 0);
        return (null, false);
    }

    static BatteryReading? ListenHeartbeat(List<HidInfo> collections, Model model, ushort pid)
    {
        var listen = collections.Where(c => c.UsagePage >= 0xFF00 && c.InputLength >= 4).Take(2).ToList();
        if (listen.Count == 0) return null;

        int perCollection = HeartbeatListenMs / listen.Count;
        foreach (var info in listen)
        {
            using var channel = HidChannel.Open(info);
            if (channel is null) continue;

            long deadline = Environment.TickCount64 + perCollection;
            int frames = 0;
            while (frames < MaxHeartbeatFrames)
            {
                int remaining = (int)(deadline - Environment.TickCount64);
                if (remaining <= 0) break;
                var frame = channel.Read(remaining);
                if (frame is null) break;
                if (frames++ < 3) Log.Debug($"WLMOUSE {pid:X4} {info.UsagePage:X4}:{info.Usage:X4} latido? {Log.Hex(frame, 12)}");

                var (percent, charging) = ParseHeartbeat(frame);
                if (percent is int p)
                {
                    Log.Debug($"WLMOUSE {pid:X4}: batería por latido {p}%");
                    return Online(model, p, charging);
                }
            }
        }
        return null;
    }

    static BatteryReading Online(Model model, int percent, bool charging)
    {
        var charge = !charging ? ChargeState.Discharging
            : percent >= 100 ? ChargeState.Full
            : ChargeState.Charging;
        return new BatteryReading("", model.Name, DeviceKind.Mouse, percent, charge, LinkState.Online, "WLMOUSE");
    }
}
