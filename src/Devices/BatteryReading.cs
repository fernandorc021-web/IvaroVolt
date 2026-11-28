using IvaroVolt.Native;

namespace IvaroVolt.Devices;

public enum DeviceKind { Mouse, Headset, Keyboard, Controller, Other }

public enum ChargeState { Unknown, Discharging, Charging, Full }

public enum LinkState
{
    /// <summary>El dispositivo respondió con un nivel de batería.</summary>
    Online,
    /// <summary>El receptor dice que el dispositivo está dormido o apagado.</summary>
    Asleep,
    /// <summary>El receptor está conectado pero el dispositivo no contestó.</summary>
    NoResponse,
}

/// <summary>Una lectura puntual, sin filtrar.</summary>
public sealed record BatteryReading(
    string Id,
    string Name,
    DeviceKind Kind,
    int? Percent,
    ChargeState Charge,
    LinkState Link,
    string Source,
    bool Approximate = false);

public interface IBatteryProvider
{
    string Name { get; }

    /// <summary>Devuelve una lectura por cada dispositivo compatible presente (aunque no responda).</summary>
    IEnumerable<BatteryReading> Poll(IReadOnlyList<HidInfo> hid);

    /// <summary>True si esta colección HID pertenece a un dispositivo que este proveedor ya atiende.</summary>
    bool Claims(HidInfo hid);
}
