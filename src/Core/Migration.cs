using Microsoft.Win32;

namespace IvaroVolt.Core;

/// <summary>La app se llamaba «IvaroHub» hasta la 0.3.1: se recuperan sus ajustes y su inicio con Windows.</summary>
public static class Migration
{
    const string OldName = "Ivaro" + "Hub"; // separado para que no lo toque un renombrado automático
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

    public static void FromPreviousName()
    {
        try
        {
            var oldDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), OldName);
            var oldSettings = Path.Combine(oldDir, "settings.json");
            var newSettings = Path.Combine(Log.DataDir, "settings.json");
            if (File.Exists(oldSettings) && !File.Exists(newSettings))
            {
                Directory.CreateDirectory(Log.DataDir);
                File.Copy(oldSettings, newSettings);
                Log.Info($"Ajustes importados de {OldName}");
            }

            using var key = Registry.CurrentUser.OpenSubKey(RunKey, writable: true);
            if (key?.GetValue(OldName) is string)
            {
                key.DeleteValue(OldName, false);
                Startup.Enabled = true;
                Log.Info($"Inicio con Windows trasladado de {OldName} a IvaroVolt");
            }
        }
        catch (Exception e)
        {
            Log.Error("No se pudieron importar los ajustes anteriores", e);
        }
    }
}
