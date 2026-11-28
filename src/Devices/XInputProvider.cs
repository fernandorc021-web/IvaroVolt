using IvaroVolt.Native;

namespace IvaroVolt.Devices;

/// <summary>
/// Mandos de Xbox y compatibles (incluidos receptores de otras marcas que se presentan como mando de Xbox),
/// mediante XInput, la API de Windows para mandos. XInput solo da cuatro niveles de batería, no un porcentaje:
/// se muestran como valores aproximados (≈).
/// </summary>
public sealed class XInputProvider : IBatteryProvider
{
    const byte BATTERY_DEVTYPE_GAMEPAD = 0;
    const byte BATTERY_TYPE_DISCONNECTED = 0;
    const byte BATTERY_TYPE_WIRED = 1;
    const byte BATTERY_TYPE_UNKNOWN = 0xFF;

    // Vacío, bajo, medio, lleno → porcentaje representativo.
    static readonly int[] LevelPercent = [5, 25, 60, 100];

    bool _unavailable;

    // Posiciones en las que se vio un mando con batería: si luego aparece «con cable», es que se está cargando.
    readonly HashSet<int> _hadBattery = [];

    public string Name => "XInput";

    // Las colecciones HID de un mando XInput llevan "&ig_" en la ruta.
    public bool Claims(HidInfo hid) => hid.Path.Contains("&ig_", StringComparison.OrdinalIgnoreCase);

    public IEnumerable<BatteryReading> Poll(IReadOnlyList<HidInfo> hid)
    {
        // Primero Windows.Gaming.Input: porcentaje exacto y estado de carga. Si da algún mando, XInput no hace falta
        // (no hay forma fiable de emparejar sus posiciones con los mandos de WGI, y saldrían duplicados).
        var precise = GamingInput.Poll(Name);
        if (precise.Count > 0)
        {
            foreach (var reading in precise) yield return reading;
            yield break;
        }

        if (_unavailable) yield break;

        for (int user = 0; user < 4; user++)
        {
            if (!TryRead(user, out var info) || info.BatteryType == BATTERY_TYPE_DISCONNECTED)
            {
                _hadBattery.Remove(user); // no hay mando en esta posición
                continue;
            }
            Log.Debug($"XInput {user}: tipo {info.BatteryType}, nivel {info.BatteryLevel}");
            string id = $"xinput:{user}";
            string name = user == 0 ? "Mando de Xbox" : $"Mando de Xbox {user + 1}";

            if (info.BatteryType == BATTERY_TYPE_WIRED)
            {
                // Un mando inalámbrico enchufado por cable se está cargando: se mantiene con el último nivel conocido.
                // Un mando que siempre fue con cable no tiene batería: no se muestra.
                if (_hadBattery.Contains(user))
                    yield return new BatteryReading(id, name, DeviceKind.Controller, null,
                        ChargeState.Charging, LinkState.Online, Name, Approximate: true);
                continue;
            }
            if (info.BatteryType == BATTERY_TYPE_UNKNOWN) continue;

            _hadBattery.Add(user);
            int percent = LevelPercent[Math.Min(info.BatteryLevel, (byte)3)];
            yield return new BatteryReading(id, name, DeviceKind.Controller, percent,
                ChargeState.Discharging, LinkState.Online, Name, Approximate: true);
        }
    }

    bool TryRead(int user, out Win32.XINPUT_BATTERY_INFORMATION info)
    {
        info = default;
        if (_unavailable) return false;
        try
        {
            return Win32.XInputGetBatteryInformation(user, BATTERY_DEVTYPE_GAMEPAD, out info) == 0;
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException)
        {
            _unavailable = true;
            return false;
        }
    }
}
