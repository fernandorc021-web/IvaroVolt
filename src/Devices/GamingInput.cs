using Windows.Gaming.Input;
using Windows.System.Power;

namespace IvaroVolt.Devices;

/// <summary>
/// Batería de mandos con Windows.Gaming.Input (la API de mandos moderna de Windows): mandos de Xbox por USB, por el
/// adaptador inalámbrico de Xbox o por Bluetooth, y compatibles. Da la capacidad restante y total en mWh y el estado de
/// carga, así que el porcentaje es exacto (XInput solo da cuatro niveles).
/// </summary>
internal static class GamingInput
{
    const ushort GameSirVid = 0x3537;   // da un 1000/1000 fijo: lo lee GameSirProvider
    const ushort SonyVid = 0x054C;      // lo lee PlayStationProvider
    const ushort MicrosoftVid = 0x045E;

    static bool _started;
    static bool _unavailable;

    /// <summary>Lecturas de los mandos que informan batería. Lista vacía si no hay o si la API no está disponible.</summary>
    public static List<BatteryReading> Poll(string source)
    {
        var results = new List<BatteryReading>();
        if (_unavailable) return results;
        try
        {
            if (!_started)
            {
                // La lista se rellena en segundo plano tras suscribirse; la primera consulta puede llegar vacía.
                RawGameController.RawGameControllerAdded += (_, _) => { };
                _started = true;
            }

            foreach (var controller in RawGameController.RawGameControllers)
            {
                ushort vid = controller.HardwareVendorId;
                if (vid is GameSirVid or SonyVid) continue;

                var report = controller.TryGetBatteryReport();
                if (report is null || report.Status == BatteryStatus.NotPresent) continue;
                if (report.FullChargeCapacityInMilliwattHours is not int full || full <= 0) continue;
                if (report.RemainingCapacityInMilliwattHours is not int remaining || remaining < 0 || remaining > full) continue;
                // Valor de relleno de algunos receptores de otras marcas: siempre «lleno» aunque no lo esté.
                if (vid != MicrosoftVid && full == 1000 && remaining == 1000 && report.Status == BatteryStatus.Discharging) continue;

                int percent = (int)Math.Round(remaining * 100.0 / full);
                var charge = report.Status switch
                {
                    BatteryStatus.Charging => percent >= 100 ? ChargeState.Full : ChargeState.Charging,
                    BatteryStatus.Discharging => ChargeState.Discharging,
                    BatteryStatus.Idle => percent >= 100 ? ChargeState.Full : ChargeState.Unknown,
                    _ => ChargeState.Unknown,
                };
                string name = string.IsNullOrWhiteSpace(controller.DisplayName) ? "Mando de Xbox" : controller.DisplayName.Trim();
                string id = $"wgi:{vid:x4}:{controller.HardwareProductId:x4}:{StableKey(controller.NonRoamableId)}";
                Log.Debug($"Windows.Gaming.Input '{name}' {vid:X4}:{controller.HardwareProductId:X4}: {remaining}/{full} mWh {report.Status} → {percent}%");
                results.Add(new BatteryReading(id, name, DeviceKind.Controller, percent, charge, LinkState.Online, source));
            }
        }
        catch (Exception e)
        {
            _unavailable = true;
            Log.Error("Windows.Gaming.Input no está disponible; se usa XInput", e);
        }
        return results;
    }

    static string StableKey(string? text)
    {
        uint hash = 2166136261;
        foreach (char c in (text ?? "").ToLowerInvariant()) hash = (hash ^ c) * 16777619;
        return hash.ToString("x8");
    }
}
