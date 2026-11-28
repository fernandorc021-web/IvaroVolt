using System.Text.Json;
using Microsoft.Win32;

namespace IvaroVolt.Core;

public sealed class Settings
{
    public int PollSeconds { get; set; } = 60;

    /// <summary>Porcentaje para el aviso de batería baja. 0 = desactivado.</summary>
    public int LowBatteryThreshold { get; set; } = 20;

    public bool VerboseLog { get; set; }

    /// <summary>"Minimal" (dispositivo arriba + número, por defecto), "BigNumber" (solo el número) o "Classic" (cuadro de color).</summary>
    public string IconStyle { get; set; } = "Minimal";

    /// <summary>
    /// El estilo se guarda aunque el usuario no lo elija, así que cada cambio de estilo por defecto pasa a todos al nuevo
    /// una sola vez: 1 = «número grande» (0.5.1), 2 = apilado con silueta (0.5.3). Se puede volver a cambiar en Ajustes.
    /// </summary>
    public int IconDefaultsVersion { get; set; }

    /// <summary>Al arrancar, comprobar si hay una versión nueva en GitHub (como mucho una vez al día). Desactivado por defecto.</summary>
    public bool CheckUpdatesOnStart { get; set; }

    public DateTime LastUpdateCheck { get; set; }

    /// <summary>No consultar los dispositivos mientras hay un juego o una app a pantalla completa en primer plano.</summary>
    public bool PauseInFullscreen { get; set; } = true;

    /// <summary>Posición fija de cada dispositivo en la bandeja, para que Windows recuerde qué iconos mostrar.</summary>
    public Dictionary<string, int> Slots { get; set; } = new();

    /// <summary>Personalización de cada dispositivo (nombre, tipo, visibilidad), por su identificador.</summary>
    public Dictionary<string, DeviceOverride> Devices { get; set; } = new();

    static string FilePath => Path.Combine(Log.DataDir, "settings.json");
    static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() },
    };
    readonly object _gate = new();

    public DeviceOverride? OverrideFor(string id)
    {
        lock (_gate) return Devices.TryGetValue(id, out var o) ? o : null;
    }

    /// <summary>Modifica (o crea) la personalización de un dispositivo; si queda vacía se elimina.</summary>
    public void UpdateOverride(string id, Action<DeviceOverride> change)
    {
        lock (_gate)
        {
            if (!Devices.TryGetValue(id, out var o)) o = new DeviceOverride();
            change(o);
            if (o.IsEmpty) Devices.Remove(id);
            else Devices[id] = o;
        }
        Save();
    }

    public static Settings Load()
    {
        try
        {
            if (File.Exists(FilePath))
            {
                var loaded = JsonSerializer.Deserialize<Settings>(File.ReadAllText(FilePath), JsonOptions) ?? new Settings();
                if (loaded.IconDefaultsVersion < 2)
                {
                    if (loaded.IconStyle == "BigNumber") loaded.IconStyle = "Minimal";
                    loaded.IconDefaultsVersion = 2;
                    loaded.Save();
                }
                return loaded;
            }
        }
        catch (Exception e)
        {
            Log.Error("No se pudieron leer los ajustes; se usan los predeterminados", e);
        }
        return new Settings();
    }

    /// <summary>False en las pruebas: los cambios no se escriben en disco.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool Persist { get; set; } = true;

    public void Save()
    {
        if (!Persist) return;
        lock (_gate)
        {
            try
            {
                Directory.CreateDirectory(Log.DataDir);
                File.WriteAllText(FilePath, JsonSerializer.Serialize(this, JsonOptions));
            }
            catch (Exception e)
            {
                Log.Error("No se pudieron guardar los ajustes", e);
            }
        }
    }

    public int SlotFor(string deviceId)
    {
        lock (_gate)
        {
            if (Slots.TryGetValue(deviceId, out int slot)) return slot;
            slot = Slots.Count == 0 ? 0 : Slots.Values.Max() + 1;
            Slots[deviceId] = slot;
        }
        Save();
        return Slots[deviceId];
    }
}

public sealed class DeviceOverride
{
    /// <summary>Nombre elegido por el usuario; null = el detectado.</summary>
    public string? Name { get; set; }

    /// <summary>Tipo elegido por el usuario; null = automático.</summary>
    public Devices.DeviceKind? Kind { get; set; }

    public bool HideFromTray { get; set; }

    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsEmpty => Name is null && Kind is null && !HideFromTray;
}

public static class Startup
{
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    const string ValueName = "IvaroVolt";

    static string Command => $"\"{Environment.ProcessPath}\"";

    public static bool Enabled
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey);
            return key?.GetValue(ValueName) is string value
                && string.Equals(value, Command, StringComparison.OrdinalIgnoreCase);
        }
        set
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKey);
            if (value) key.SetValue(ValueName, Command);
            else key.DeleteValue(ValueName, false);
        }
    }
}
