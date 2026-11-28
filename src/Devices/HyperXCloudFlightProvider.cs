using IvaroVolt.Native;

namespace IvaroVolt.Devices;

/// <summary>
/// HyperX Cloud Flight Wireless con su receptor 2.4 GHz de la época Kingston (VID 0951: 16C4 y 1723).
///
///   petición (informe de salida de 20 bytes): 21 FF 05 00 …
///   respuesta: voltaje de la batería en big-endian en los bytes 3–4 (mV). Por encima de 0x100B (4107 mV) está cargando
///   y el voltaje no indica el nivel; si no, se estima con la curva de HeadsetControl.
///
/// Intercambio de solo lectura documentado por HeadsetControl (HyperXCloudFlight) y HaloBattery (MIT).
/// </summary>
public sealed class HyperXCloudFlightProvider : IBatteryProvider
{
    const ushort Vid = 0x0951;
    const int ChargingThresholdMv = 0x100B;
    static readonly HashSet<ushort> Pids = [0x16C4, 0x1723];
    static readonly byte[] Request = [0x21, 0xFF, 0x05];

    public string Name => "HyperX";

    public bool Claims(HidInfo hid) => hid.Vid == Vid && Pids.Contains(hid.Pid);

    public IEnumerable<BatteryReading> Poll(IReadOnlyList<HidInfo> hid)
    {
        foreach (var group in hid.Where(h => h.Vid == Vid && Pids.Contains(h.Pid)).GroupBy(h => h.Pid))
        {
            const string name = "HyperX Cloud Flight Wireless";
            string id = "hyperx:cloudflight";
            var info = group.FirstOrDefault(c => c.Usage == 0x0303 && c.UsagePage is 0xFF53 or 0xFF90 && c.OutputLength >= Request.Length);
            if (info is null) continue;

            var reading = Query(info);
            yield return reading is { } r
                ? new BatteryReading(id, name, DeviceKind.Headset, r.Percent, r.Charge, LinkState.Online, Name, Approximate: r.Percent is not null)
                : new BatteryReading(id, name, DeviceKind.Headset, null, ChargeState.Unknown, LinkState.Asleep, Name);
        }
    }

    static (int? Percent, ChargeState Charge)? Query(HidInfo info)
    {
        using var channel = HidChannel.Open(info);
        if (channel is null) return null;
        using var reader = new HidMultiReader(channel);
        reader.Drain(8);

        var packet = new byte[Math.Max(channel.Info.OutputLength, 20)];
        Request.CopyTo(packet, 0);
        if (!channel.Write(packet, 300)) return null;

        long deadline = Environment.TickCount64 + 2000;
        for (int i = 0; i < 40; i++)
        {
            int remaining = (int)(deadline - Environment.TickCount64);
            if (remaining <= 0) break;
            var frame = reader.Next(remaining);
            if (frame is null) break;
            Log.Debug($"HyperX Cloud Flight {info.Pid:X4} <- {Log.Hex(frame, 8)}");
            if (Parse(frame) is { } parsed) return parsed;
        }
        return null;
    }

    /// <summary>Respuesta al 21 FF 05: voltaje en los bytes 3–4. Se ignoran otros informes (volumen, silencio…).</summary>
    internal static (int? Percent, ChargeState Charge)? Parse(byte[] r)
    {
        // 0x64 = encendido/apagado y 0x65 = silencio: avisos del receptor, no la respuesta.
        if (r.Length < 5 || r[0] is 0x64 or 0x65) return null;
        int mv = (r[3] << 8) | r[4];
        if (mv > ChargingThresholdMv && mv < 5000) return (null, ChargeState.Charging);
        if (mv is < 3000 or > ChargingThresholdMv) return null;
        return (EstimateLevel(mv), ChargeState.Discharging);
    }

    /// <summary>Curva de HeadsetControl para el Cloud Flight (mV → %).</summary>
    internal static int EstimateLevel(int mv)
    {
        if (mv <= 3648) return (int)Math.Round(0.00125 * mv);
        if (mv > 3975) return 100;
        double v = mv;
        double p = 0.00000002547505 * Math.Pow(v, 4) - 0.0003900299 * Math.Pow(v, 3) + 2.238321 * v * v - 5706.256 * v + 5452299.0;
        return (int)Math.Clamp(Math.Round(p), 0, 100);
    }
}
