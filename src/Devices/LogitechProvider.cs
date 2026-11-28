using System.Text;
using IvaroVolt.Native;

namespace IvaroVolt.Devices;

/// <summary>
/// Logitech (VID 046D) mediante HID++ 2.0, el protocolo que usan los receptores LIGHTSPEED, Unifying y Bolt,
/// los ratones y teclados por cable con HID++, y los audífonos G de la serie G533/G733/G935/PRO X. Solo lectura.
///
/// Petición (informe largo 0x11, 20 bytes):  11 [ranura] [índice de función] [función<<4 | swid] [parámetros…]
///   · Ranura: 1–6 en un receptor (un dispositivo emparejado por ranura), FF en un dispositivo por cable o un audífono.
///   · La función raíz (índice 0), función 0, devuelve el índice de una característica (0 = no la tiene).
/// Respuesta: misma cabecera y los parámetros a partir del byte 4.
/// Error:     10 [ranura] 8F … [código] (HID++ 1.0)  ·  11 [ranura] FF … [código] (HID++ 2.0)
///   código 08 = ranura vacía · 09/04 = emparejado pero apagado o fuera de alcance · 01 = dispositivo HID++ 1.0
/// Un dispositivo dormido no contesta nada.
///
/// Batería (la primera característica que tenga el dispositivo):
///   0x1004 batería unificada, función 1: [%] [nivel aprox.] [estado: 0 descarga, 1–4 en el cargador]
///   0x1000 estado de batería, función 0: [%] [siguiente nivel] [estado]
///   0x1001 voltaje, función 0: [mV alto] [mV bajo] [banderas: bit 7 = cargando, bits 0–1 = 1 cargado]
///   0x1F20 medición ADC (audífonos), función 0: [mV alto] [mV bajo] [bit 0 conectado, bit 1 cargando]
/// Nombre y tipo: 0x0005 (función 0 longitud, 1 caracteres, 2 tipo de dispositivo).
///
/// Protocolo documentado por Solaar y HeadsetControl; detalles de colecciones y modelos según HaloBattery (MIT).
/// </summary>
public sealed class LogitechProvider : IBatteryProvider
{
    const ushort Vid = 0x046D;

    const ushort FeatureName = 0x0005;
    const ushort FeatureUnified = 0x1004;
    const ushort FeatureStatus = 0x1000;
    const ushort FeatureVoltage = 0x1001;
    const ushort FeatureAdc = 0x1F20;
    static readonly ushort[] BatteryFeatures = [FeatureUnified, FeatureStatus, FeatureVoltage, FeatureAdc];

    const byte ErrEmptySlot = 0x08;
    const byte ErrUnreachable = 0x09;
    const byte ErrConnectFail = 0x04;

    const int FirstContactMs = 1500; // una radio que dormita tarda en contestar la primera vez
    const int ReplyMs = 600;

    static readonly byte[] SoftwareIds = [0x0A, 0x0B, 0x0C, 0x0D, 0x0E, 0x0F];

    // Receptores (Solaar): Bolt, Unifying, Nano, LIGHTSPEED.
    static readonly HashSet<ushort> Receivers =
    [
        0xC548,
        0xC52B, 0xC532,
        0xC52F, 0xC518, 0xC51A, 0xC51B, 0xC521, 0xC525, 0xC526, 0xC52E, 0xC531, 0xC534, 0xC535, 0xC537,
        0xC539, 0xC53A, 0xC53D, 0xC53F, 0xC541, 0xC545, 0xC547, 0xC54D, 0xC54F,
    ];

    // Audífonos con batería por la característica 0x1F20 (lista de HeadsetControl).
    static readonly Dictionary<ushort, string> Headsets = new()
    {
        [0x0A66] = "Logitech G533", [0x0A5C] = "Logitech G633", [0x0A89] = "Logitech G635",
        [0x0A5B] = "Logitech G933", [0x0A87] = "Logitech G935", [0x0AB5] = "Logitech G733",
        [0x0AFE] = "Logitech G733", [0x0B1F] = "Logitech G733", [0x0AA7] = "Logitech G PRO",
        [0x0AAA] = "Logitech G PRO X", [0x0ABA] = "Logitech G PRO X", [0x0AFB] = "Logitech G PRO X 2",
        [0x0AFC] = "Logitech G PRO X 2",
    };

    // PRO X3 SUPERSTRIKE: HID++ en las colecciones FF43:0301/0302 en lugar de FF00.
    static readonly HashSet<ushort> AltCollectionPids = [0xC54F, 0xC0A9];

    // Curva Li-ion de Solaar (mV → %).
    static readonly (int Mv, int Percent)[] VoltageCurve =
    [
        (4186, 100), (4067, 90), (3989, 80), (3922, 70), (3859, 60), (3811, 50),
        (3778, 40), (3751, 30), (3717, 20), (3671, 10), (3646, 5), (3579, 2), (3500, 0),
    ];

    sealed class Slot
    {
        public string Name = "";
        public DeviceKind Kind = DeviceKind.Mouse;
        public ushort Feature;      // característica de batería; 0 = el dispositivo no tiene
        public byte FeatureIndex;
        public int Silent;
        public long CheckedAtPoll;  // para dispositivos sin batería: cuándo se comprobó
    }

    readonly Dictionary<string, Slot> _slots = new();   // "grupo/ranura" → lo aprendido de ese dispositivo
    readonly HashSet<string> _noHidpp = new();          // grupos (cables) sin HID++ con batería: no se vuelven a preguntar
    long _pollCount;
    int _swid;

    public string Name => "Logitech";

    public bool Claims(HidInfo hid) =>
        hid.Vid == Vid && (Receivers.Contains(hid.Pid) || Headsets.ContainsKey(hid.Pid) || AltCollectionPids.Contains(hid.Pid)
                           || hid.UsagePage is 0xFF00 && hid.Usage is 1 or 2);

    public IEnumerable<BatteryReading> Poll(IReadOnlyList<HidInfo> hid)
    {
        _pollCount++;
        var groups = hid.Where(h => h.Vid == Vid).GroupBy(h => $"{h.Pid:x4}|{InstanceKey(h.Path)}")
            .Where(g => g.Any(c => c.UsagePage is 0xFF00 or 0xFF43 && c.InputLength >= 20))
            .ToList();
        // Solo si hay dos receptores del mismo modelo hace falta distinguirlos por su instancia.
        bool multiple = groups.GroupBy(g => g.First().Pid).Any(g => g.Count() > 1);
        var results = new List<BatteryReading>();

        foreach (var group in groups)
        {
            var collections = group.ToList();
            ushort pid = collections[0].Pid;
            bool headset = Headsets.ContainsKey(pid);
            bool alt = AltCollectionPids.Contains(pid);

            var longInfo = headset
                ? collections.FirstOrDefault(c => c.UsagePage == 0xFF43 && c.Usage == 0x0202)
                : collections.FirstOrDefault(c => c.UsagePage == 0xFF00 && c.Usage == 0x0002 && c.OutputLength >= 20)
                  ?? (alt ? collections.FirstOrDefault(c => c.UsagePage == 0xFF43 && c.Usage == 0x0302) : null);
            if (longInfo is null) continue;
            var shortInfo = headset ? null
                : collections.FirstOrDefault(c => c.UsagePage == 0xFF00 && c.Usage == 0x0001)
                  ?? (alt ? collections.FirstOrDefault(c => c.UsagePage == 0xFF43 && c.Usage == 0x0301) : null);

            bool receiver = Receivers.Contains(pid) || collections.Any(c => c.Product.Contains("Receiver", StringComparison.OrdinalIgnoreCase));
            string groupKey = group.Key;
            if (!receiver && _noHidpp.Contains(groupKey)) continue;

            using var longChannel = HidChannel.Open(longInfo);
            if (longChannel is null) continue;
            using var shortChannel = shortInfo is null ? null : HidChannel.Open(shortInfo);
            using var reader = shortChannel is null ? new HidMultiReader(longChannel) : new HidMultiReader(longChannel, shortChannel);
            reader.Drain();

            string prefix = multiple ? $"{InstanceKey(longInfo.Path)}:" : "";
            var slotNumbers = receiver ? new byte[] { 1, 2, 3, 4, 5, 6 } : new byte[] { 0xFF };
            bool anyBattery = false;

            foreach (byte index in slotNumbers)
            {
                string slotKey = $"{groupKey}/{index}";
                string id = $"logitech:{prefix}{pid:x4}:{index:x2}";
                var reading = ReadSlot(longChannel, reader, pid, index, slotKey, headset);
                if (reading is null) continue;
                anyBattery = true;
                results.Add(reading with { Id = id });
            }

            // Un ratón o teclado por cable sin batería no se vuelve a consultar.
            if (!receiver && !headset && !anyBattery && !_slots.ContainsKey($"{groupKey}/{0xFF}"))
                _noHidpp.Add(groupKey);
        }
        return results;
    }

    BatteryReading? ReadSlot(HidChannel channel, HidMultiReader reader, ushort pid, byte index, string slotKey, bool headset)
    {
        _slots.TryGetValue(slotKey, out var slot);

        // Un dispositivo conocido que no contesta desde hace rato solo se reintenta cada 5 ciclos.
        if (slot is { Silent: >= 3 } && _pollCount % 5 != 0)
            return Offline(slot, LinkState.Asleep);

        // Dispositivo sin batería (p. ej. un ratón con cable): se vuelve a comprobar solo de vez en cuando.
        if (slot is { Feature: 0 } && _pollCount - slot.CheckedAtPoll < 30)
            return null;

        if (slot is null || slot.Feature == 0)
        {
            // Primer contacto: ¿hay un dispositivo y qué característica de batería tiene?
            var learned = Discover(channel, reader, pid, index, headset, out var error, out bool timedOut);
            if (learned is null)
            {
                if (slot is not null && (timedOut || error is ErrUnreachable or ErrConnectFail))
                {
                    slot.Silent++;
                    return Offline(slot, LinkState.Asleep);
                }
                if (error == ErrEmptySlot) _slots.Remove(slotKey);
                return null;
            }
            if (learned.Feature == 0)
            {
                learned.CheckedAtPoll = _pollCount;
                _slots[slotKey] = learned; // sin batería: se recuerda para no preguntar en cada ciclo
                return null;
            }
            slot = _slots[slotKey] = learned;
        }

        var p = Request(channel, reader, index, slot.FeatureIndex, slot.Feature == FeatureUnified ? (byte)1 : (byte)0, [],
            ReplyMs, out var err, out bool timeout);
        if (p is null)
        {
            slot.Silent++;
            Log.Debug($"Logitech {pid:X4} ranura {index:X2}: sin respuesta ({(timeout ? "dormido" : $"error {err:X2}")})");
            return Offline(slot, LinkState.Asleep);
        }

        slot.Silent = 0;
        var (percent, charge, approximate) = ParseBattery(slot.Feature, p);
        Log.Debug($"Logitech {pid:X4} ranura {index:X2} '{slot.Name}' {slot.Feature:X4} <- {Log.Hex(p, 6)} → {percent?.ToString() ?? "-"}% {charge}");
        if (percent is null && charge == ChargeState.Unknown) return Offline(slot, LinkState.NoResponse);
        return new BatteryReading("", slot.Name, slot.Kind, percent, charge, LinkState.Online, Name, approximate);
    }

    BatteryReading Offline(Slot slot, LinkState link) =>
        new("", slot.Name, slot.Kind, null, ChargeState.Unknown, link, Name);

    /// <summary>Busca la característica de batería, el nombre y el tipo. Null si no hay dispositivo.</summary>
    Slot? Discover(HidChannel channel, HidMultiReader reader, ushort pid, byte index, bool headset, out byte? error, out bool timedOut)
    {
        var slot = new Slot();
        var features = headset ? new[] { FeatureAdc } : BatteryFeatures;
        error = null;
        timedOut = false;

        bool answered = false;
        foreach (var feature in features)
        {
            byte fi = FeatureIndex(channel, reader, index, feature, answered ? ReplyMs : FirstContactMs, out error, out timedOut);
            if (error is not null || timedOut)
            {
                if (!answered) return null; // nadie en esta ranura (o apagado/dormido)
                continue;
            }
            answered = true;
            if (fi != 0)
            {
                slot.Feature = feature;
                slot.FeatureIndex = fi;
                break;
            }
        }
        if (!answered) return null;

        if (headset)
        {
            slot.Name = Headsets[pid];
            slot.Kind = DeviceKind.Headset;
        }
        ReadIdentity(channel, reader, index, slot);
        if (slot.Name.Length == 0) slot.Name = headset ? Headsets[pid] : "Dispositivo Logitech";
        Log.Info($"Logitech {pid:X4} ranura {index:X2}: '{slot.Name}' ({slot.Kind}), batería por {(slot.Feature == 0 ? "ninguna" : slot.Feature.ToString("X4"))}");
        error = null;
        return slot;
    }

    void ReadIdentity(HidChannel channel, HidMultiReader reader, byte index, Slot slot)
    {
        byte fi = FeatureIndex(channel, reader, index, FeatureName, ReplyMs, out _, out _);
        if (fi == 0) return;

        var length = Request(channel, reader, index, fi, 0, [], ReplyMs, out _, out _);
        if (length is { Length: > 0 } && length[0] is > 0 and <= 64)
        {
            var name = new List<byte>();
            while (name.Count < length[0])
            {
                var chunk = Request(channel, reader, index, fi, 1, [(byte)name.Count], ReplyMs, out _, out _);
                if (chunk is null || chunk.Length == 0) break;
                name.AddRange(chunk.Take(Math.Min(chunk.Length, length[0] - name.Count)));
            }
            var text = Encoding.UTF8.GetString(name.ToArray()).Trim('\0', ' ');
            if (text.Length > 0) slot.Name = text.StartsWith("Logitech", StringComparison.OrdinalIgnoreCase) ? text : $"Logitech {text}";
        }

        var type = Request(channel, reader, index, fi, 2, [], ReplyMs, out _, out _);
        if (type is { Length: > 0 } && slot.Kind != DeviceKind.Headset)
        {
            slot.Kind = type[0] switch
            {
                0 or 2 => DeviceKind.Keyboard,
                3 or 4 or 5 => DeviceKind.Mouse,
                8 => DeviceKind.Headset,
                11 or 12 => DeviceKind.Controller,
                _ => DeviceKind.Other,
            };
        }
    }

    byte FeatureIndex(HidChannel channel, HidMultiReader reader, byte index, ushort feature, int timeoutMs,
        out byte? error, out bool timedOut)
    {
        var p = Request(channel, reader, index, 0, 0, [(byte)(feature >> 8), (byte)feature], timeoutMs, out error, out timedOut);
        return p is { Length: > 0 } ? p[0] : (byte)0;
    }

    /// <summary>Envía una petición HID++ larga y espera su respuesta. Devuelve los parámetros o null (error o tiempo agotado).</summary>
    byte[]? Request(HidChannel channel, HidMultiReader reader, byte index, byte featureIndex, byte function, byte[] parameters,
        int timeoutMs, out byte? error, out bool timedOut)
    {
        error = null;
        timedOut = false;
        _swid = (_swid + 1) % SoftwareIds.Length;
        byte fn = (byte)((function << 4) | SoftwareIds[_swid]);

        var request = new byte[Math.Max(channel.Info.OutputLength, 20)];
        request[0] = 0x11;
        request[1] = index;
        request[2] = featureIndex;
        request[3] = fn;
        parameters.CopyTo(request, 4);
        if (!channel.Write(request, 300))
        {
            Log.Debug($"Logitech: no se pudo escribir en {channel.Info.Pid:X4}");
            timedOut = true;
            return null;
        }

        long deadline = Environment.TickCount64 + timeoutMs;
        while (true)
        {
            int remaining = (int)(deadline - Environment.TickCount64);
            if (remaining <= 0) break;
            var r = reader.Next(remaining);
            if (r is null) break;
            if (r.Length < 5 || r[0] is not (0x10 or 0x11) || r[1] != index) continue;

            // Error: debe nombrar nuestra petición (G HUB puede estar usando el mismo receptor).
            if (r[2] is 0x8F or 0xFF && r.Length >= 6 && r[3] == featureIndex && r[4] == fn)
            {
                error = r[5];
                return null;
            }
            if (r[2] == featureIndex && r[3] == fn)
                return r[4..];
        }
        timedOut = true;
        return null;
    }

    /// <summary>(porcentaje, estado de carga, aproximado) según la característica de batería.</summary>
    internal static (int? Percent, ChargeState Charge, bool Approximate) ParseBattery(ushort feature, byte[] p)
    {
        if (p.Length < 3) return (null, ChargeState.Unknown, false);
        switch (feature)
        {
            case FeatureUnified:
            case FeatureStatus:
            {
                byte status = p[2];
                var charge = status switch
                {
                    0 => ChargeState.Discharging,
                    1 or 2 or 4 => ChargeState.Charging,
                    3 => ChargeState.Full,
                    _ => ChargeState.Unknown,
                };
                if (p[0] is > 0 and <= 100) return (p[0], charge, false);
                // 0x1004 sin porcentaje: solo un nivel aproximado (lleno, bueno, bajo, crítico).
                if (feature == FeatureUnified && p[0] == 0)
                {
                    int? approx = p[1] switch { 8 => 90, 4 => 50, 2 => 20, 1 => 5, _ => null };
                    if (approx is not null) return (approx, charge, true);
                }
                return (null, charge, false);
            }
            case FeatureVoltage:
            case FeatureAdc:
            {
                if (feature == FeatureAdc && (p[2] & 0x01) == 0) return (null, ChargeState.Unknown, false); // audífono apagado
                int mv = (p[0] << 8) | p[1];
                if (mv is < 2500 or > 5000) return (null, ChargeState.Unknown, false);
                bool charging = feature == FeatureVoltage ? (p[2] & 0x80) != 0 : (p[2] & 0x02) != 0;
                bool full = feature == FeatureVoltage && charging && (p[2] & 0x03) == 1;
                if (full) return (100, ChargeState.Full, false);
                // Con el cargador puesto el voltaje sube a ~4,2 V sea cual sea la carga: no da un nivel útil.
                if (charging) return (null, ChargeState.Charging, false);
                return (VoltageToPercent(mv), ChargeState.Discharging, false);
            }
        }
        return (null, ChargeState.Unknown, false);
    }

    internal static int VoltageToPercent(int mv)
    {
        if (mv >= VoltageCurve[0].Mv) return 100;
        for (int i = 1; i < VoltageCurve.Length; i++)
        {
            var (hiMv, hiP) = VoltageCurve[i - 1];
            var (loMv, loP) = VoltageCurve[i];
            if (mv >= loMv) return (int)Math.Round(loP + (mv - loMv) * (double)(hiP - loP) / (hiMv - loMv));
        }
        return 0;
    }

    /// <summary>
    /// Identifica la interfaz USB a partir de la ruta HID, sin el número de colección:
    /// <c>\\?\hid#vid_046d&amp;pid_c547&amp;mi_02&amp;col01#7&amp;1234abcd&amp;0&amp;0000#{…}</c> → <c>7&amp;1234abcd&amp;0</c>.
    /// Así las colecciones corta y larga de un mismo receptor quedan juntas, y dos receptores iguales separados.
    /// </summary>
    internal static string InstanceKey(string path)
    {
        var parts = path.Split('#');
        if (parts.Length < 3) return path.ToLowerInvariant();
        var instance = parts[2].ToLowerInvariant();
        int cut = instance.LastIndexOf('&');
        var iface = parts[1].ToLowerInvariant();
        int mi = iface.IndexOf("&mi_", StringComparison.Ordinal);
        string miPart = mi >= 0 ? iface.Substring(mi + 1, 5) : "";
        return (cut > 0 ? instance[..cut] : instance) + (miPart.Length > 0 ? "|" + miPart : "");
    }
}
