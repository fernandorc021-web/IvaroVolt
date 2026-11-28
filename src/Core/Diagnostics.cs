using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using IvaroVolt.Devices;
using IvaroVolt.Native;

namespace IvaroVolt.Core;

/// <summary>
/// Genera un informe de texto con todo lo necesario para depurar un dispositivo a distancia:
/// colecciones HID, nodos Bluetooth y una consulta de prueba con los bytes enviados y recibidos.
/// </summary>
public static class Diagnostics
{
    static readonly HashSet<ushort> InterestingVids = [0x36A7, 0x3837, 0x291D, 0x046D, 0x1532, 0x0B05, 0x03F0, 0x0951];

    public static string Generate(BatteryMonitor monitor, string? outputPath = null)
    {
        var sb = new StringBuilder();
        var version = Assembly.GetExecutingAssembly().GetName().Version;
        sb.AppendLine($"IvaroVolt {version} — diagnóstico");
        sb.AppendLine($"Fecha: {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
        sb.AppendLine($"Sistema: {RuntimeInformation.OSDescription} ({RuntimeInformation.OSArchitecture})");
        sb.AppendLine();

        var hid = Hid.Enumerate();
        sb.AppendLine($"== Colecciones HID ({hid.Count}) ==");
        foreach (var h in hid.OrderBy(h => h.Vid).ThenBy(h => h.Pid).ThenBy(h => h.UsagePage).ThenBy(h => h.Usage))
            sb.AppendLine((InterestingVids.Contains(h.Vid) ? "* " : "  ") + h);
        sb.AppendLine();

        sb.AppendLine("== Bluetooth ==");
        foreach (var n in BluetoothProvider.Scan().Where(n => n.IsDeviceNode || n.Battery is not null))
            sb.AppendLine($"  {n.Name ?? "(sin nombre)"} | dirección {n.Address} | batería {n.Battery?.ToString() ?? "-"} | conectado {n.Connected?.ToString() ?? "-"} | {n.InstanceId}");
        sb.AppendLine();

        // Programas que suelen hablar con los mismos receptores y pueden pisar las respuestas.
        sb.AppendLine("== Programas que podrían interferir ==");
        var suspects = System.Diagnostics.Process.GetProcesses()
            .Select(p => p.ProcessName)
            .Where(n => !n.Equals("IvaroVolt", StringComparison.OrdinalIgnoreCase))
            .Where(n => System.Text.RegularExpressions.Regex.IsMatch(n,
                "wlmouse|wl ?hub|mchose|m ?hub|hub|ghub|synapse|armoury|ngenuity|icue|steelseries|razer|logi|gamesir|nexus",
                System.Text.RegularExpressions.RegexOptions.IgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Order()
            .ToList();
        sb.AppendLine(suspects.Count == 0 ? "  Ninguno" : "  " + string.Join(", ", suspects));
        sb.AppendLine();

        sb.AppendLine("== Rendimiento ==");
        sb.AppendLine($"  Última consulta: {monitor.LastPollDuration.TotalMilliseconds:N0} ms · en pausa por pantalla completa: {(monitor.Paused ? "sí" : "no")}");
        sb.AppendLine();

        sb.AppendLine("== Consulta de prueba ==");
        List<BatteryReading> readings = [];
        // Proveedores nuevos: sin esperas acumuladas de consultas anteriores (p. ej. un ratón que no respondía).
        var probe = new BatteryMonitor(new Settings(), BatteryMonitor.DefaultProviders());
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var lines = Log.Capture(() => readings = probe.CollectReadings(hid));
        watch.Stop();
        sb.AppendLine($"  Duración: {watch.ElapsedMilliseconds} ms");
        if (readings.Count == 0) sb.AppendLine("  Ningún dispositivo compatible encontrado.");
        foreach (var r in readings)
            sb.AppendLine($"  {r.Name}: {r.Percent?.ToString() ?? "-"} % | carga {r.Charge} | enlace {r.Link} | fuente {r.Source} | id {r.Id}");
        sb.AppendLine();
        sb.AppendLine("== Registro detallado de la consulta ==");
        foreach (var line in lines) sb.AppendLine(line);

        outputPath ??= Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
            $"IvaroVolt-diagnostico-{DateTime.Now:yyyyMMdd-HHmmss}.txt");
        File.WriteAllText(outputPath, sb.ToString(), new UTF8Encoding(true));
        Log.Info($"Diagnóstico guardado en {outputPath}");
        return outputPath;
    }
}
