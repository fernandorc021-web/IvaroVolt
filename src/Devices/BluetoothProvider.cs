using System.Runtime.InteropServices;
using System.Text;
using IvaroVolt.Native;

namespace IvaroVolt.Devices;

/// <summary>
/// Cualquier dispositivo Bluetooth emparejado y conectado cuyo nivel de batería conozca Windows
/// (el mismo valor que se ve en Configuración → Bluetooth y dispositivos).
/// </summary>
public sealed class BluetoothProvider : IBatteryProvider
{
    static readonly Win32.DEVPROPKEY BatteryKey = new("104EA319-6EE2-4701-BD47-8DDBF425BBE5", 2);
    static readonly Win32.DEVPROPKEY FriendlyNameKey = new("a45c254e-df1c-4efd-8020-67d146a850e0", 14);
    static readonly Win32.DEVPROPKEY AddressKey = new("2BD67D8B-8BEB-48D5-87E0-6CDA3428040A", 1);
    static readonly Win32.DEVPROPKEY ClassOfDeviceKey = new("2BD67D8B-8BEB-48D5-87E0-6CDA3428040A", 10);
    static readonly Win32.DEVPROPKEY ConnectedKey = new("83DA6326-97A6-4088-9453-A1923F573B29", 15);

    public sealed record Node(string InstanceId, string? Name, string? Address, int? Battery, bool? Connected, uint? ClassOfDevice)
    {
        public bool IsDeviceNode => InstanceId.Contains(@"\DEV_", StringComparison.OrdinalIgnoreCase);
    }

    public string Name => "Bluetooth";

    public bool Claims(HidInfo hid) => false;

    public IEnumerable<BatteryReading> Poll(IReadOnlyList<HidInfo> hid)
    {
        var nodes = Scan();
        var devices = nodes
            .Where(n => n.IsDeviceNode && n.Address is not null)
            .GroupBy(n => n.Address!.ToUpperInvariant())
            .ToDictionary(g => g.Key, g => g.First());

        foreach (var group in nodes.Where(n => n.Battery is >= 0 and <= 100 && n.Address is not null)
                     .GroupBy(n => n.Address!.ToUpperInvariant()))
        {
            devices.TryGetValue(group.Key, out var device);
            bool connected = device?.Connected ?? true;
            Log.Debug($"Bluetooth {group.Key}: {group.First().Battery}% conectado={connected} ({device?.Name ?? group.First().Name})");
            if (!connected) continue;

            var name = device?.Name ?? CleanName(group.First().Name) ?? $"Bluetooth {group.Key}";
            var cod = device?.ClassOfDevice ?? group.FirstOrDefault(n => n.ClassOfDevice is not null)?.ClassOfDevice;
            yield return new BatteryReading($"bt:{group.Key}", name, KindFromClass(cod), group.First().Battery,
                ChargeState.Unknown, LinkState.Online, Name);
        }
    }

    static DeviceKind KindFromClass(uint? cod)
    {
        if (cod is not uint c) return DeviceKind.Other;
        uint major = (c >> 8) & 0x1F;
        uint minor = (c >> 2) & 0x3F;
        return major switch
        {
            0x04 => DeviceKind.Headset,
            0x05 when (minor & 0x10) != 0 => DeviceKind.Keyboard,
            0x05 when (minor & 0x20) != 0 => DeviceKind.Mouse,
            0x05 when (minor & 0x0F) is 1 or 2 => DeviceKind.Controller,
            _ => DeviceKind.Other,
        };
    }

    static string? CleanName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;
        foreach (var suffix in new[] { " Hands-Free AG", " Hands-Free", " Stereo", " Avrcp Transport" })
            if (name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)) return name[..^suffix.Length];
        return name;
    }

    public static List<Node> Scan()
    {
        var nodes = new List<Node>();
        foreach (var enumerator in new[] { "BTHENUM", "BTHLE", "BTHLEDEVICE" })
        {
            IntPtr set = Win32.SetupDiGetClassDevsAll(IntPtr.Zero, enumerator, IntPtr.Zero, Win32.DIGCF_ALLCLASSES | Win32.DIGCF_PRESENT);
            if (set == Win32.INVALID_HANDLE_VALUE) continue;
            try
            {
                var info = new Win32.SP_DEVINFO_DATA { cbSize = Marshal.SizeOf<Win32.SP_DEVINFO_DATA>() };
                for (int i = 0; Win32.SetupDiEnumDeviceInfo(set, i, ref info); i++)
                {
                    var id = InstanceId(set, ref info);
                    if (id is null) continue;
                    bool deviceNode = id.Contains(@"\DEV_", StringComparison.OrdinalIgnoreCase);

                    // Solo se leen las propiedades que sirven: la mayoría de nodos son servicios sin batería.
                    var battery = SmallProperty(set, ref info, BatteryKey);
                    if (!deviceNode && battery is null) continue;

                    var connected = deviceNode ? SmallProperty(set, ref info, ConnectedKey) : null;
                    var cod = deviceNode ? SmallProperty(set, ref info, ClassOfDeviceKey) : null;
                    nodes.Add(new Node(
                        id,
                        AsString(Property(set, ref info, FriendlyNameKey)),
                        AsString(Property(set, ref info, AddressKey)),
                        battery is { Length: >= 1 } ? battery[0] : null,
                        connected is { Length: >= 1 } ? connected[0] != 0 : null,
                        cod is { Length: >= 4 } ? BitConverter.ToUInt32(cod) : null));
                }
            }
            finally
            {
                Win32.SetupDiDestroyDeviceInfoList(set);
            }
        }
        return nodes;
    }

    static string? InstanceId(IntPtr set, ref Win32.SP_DEVINFO_DATA info)
    {
        var buffer = new char[512];
        return Win32.SetupDiGetDeviceInstanceId(set, ref info, buffer, buffer.Length, out int required)
            ? new string(buffer, 0, Math.Max(0, required - 1))
            : null;
    }

    /// <summary>Propiedad pequeña (byte, booleano, entero) leída en una sola llamada.</summary>
    static byte[]? SmallProperty(IntPtr set, ref Win32.SP_DEVINFO_DATA info, Win32.DEVPROPKEY key)
    {
        var buffer = new byte[8];
        return Win32.SetupDiGetDeviceProperty(set, ref info, ref key, out _, buffer, buffer.Length, out int required, 0)
            ? buffer[..Math.Min(required, buffer.Length)]
            : null;
    }

    static byte[]? Property(IntPtr set, ref Win32.SP_DEVINFO_DATA info, Win32.DEVPROPKEY key)
    {
        Win32.SetupDiGetDeviceProperty(set, ref info, ref key, out _, null, 0, out int required, 0);
        if (required <= 0) return null;
        var buffer = new byte[required];
        return Win32.SetupDiGetDeviceProperty(set, ref info, ref key, out _, buffer, buffer.Length, out _, 0) ? buffer : null;
    }

    static string? AsString(byte[]? data)
    {
        if (data is null) return null;
        var text = Encoding.Unicode.GetString(data).TrimEnd('\0').Trim();
        return text.Length == 0 ? null : text;
    }
}
