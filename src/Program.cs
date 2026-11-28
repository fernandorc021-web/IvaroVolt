using System.Reflection;
using IvaroVolt.Core;
using IvaroVolt.UI;

namespace IvaroVolt;

static class Program
{
    [STAThread]
    static int Main(string[] args)
    {
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Log.Error("Excepción no controlada", e.ExceptionObject as Exception);

        // IvaroVolt.exe --install-update <destino> → paso con permiso de administrador del actualizador (ver Updater).
        int install = Array.FindIndex(args, a => a.Equals("--install-update", StringComparison.OrdinalIgnoreCase));
        if (install >= 0)
            return install + 1 < args.Length ? Updater.InstallUpdate(args[install + 1]) : 1;

        Migration.FromPreviousName();

        // IvaroVolt.exe --diag [ruta]  → genera el informe de diagnóstico sin abrir la bandeja.
        int diag = Array.FindIndex(args, a => a.Equals("--diag", StringComparison.OrdinalIgnoreCase));
        if (diag >= 0)
        {
            string? output = diag + 1 < args.Length ? args[diag + 1] : null;
            var path = Diagnostics.Generate(new BatteryMonitor(Settings.Load(), BatteryMonitor.DefaultProviders()), output);
            if (output is null)
                MessageBox.Show($"Diagnóstico guardado en:\n{path}", "IvaroVolt", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return 0;
        }

        // IvaroVolt.exe --self-update → instala la última versión sin interfaz (útil para scripts y pruebas).
        if (args.Any(a => a.Equals("--self-update", StringComparison.OrdinalIgnoreCase)))
        {
            var release = Updater.CheckAsync().GetAwaiter().GetResult();
            if (release is null) return 1;
            Updater.DownloadAndReplaceAsync(release, null).GetAwaiter().GetResult();
            return 0;
        }

        bool updated = args.Any(a => a.Equals("--updated", StringComparison.OrdinalIgnoreCase));
        using var mutex = new Mutex(true, @"Local\IvaroVolt-SingleInstance", out bool firstInstance);
        if (!firstInstance && updated)
        {
            // Recién actualizada: la versión anterior se está cerrando; se espera a que suelte la instancia única.
            try { firstInstance = mutex.WaitOne(TimeSpan.FromSeconds(20)); }
            catch (AbandonedMutexException) { firstInstance = true; }
        }
        if (!firstInstance)
        {
            MessageBox.Show("IvaroVolt ya se está ejecutando. Búscalo en el área de notificación, junto al reloj.",
                "IvaroVolt", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return 0;
        }
        Updater.CleanUpOldVersion();

        Application.ThreadException += (_, e) => Log.Error("Excepción en la interfaz", e.Exception);
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        ApplicationConfiguration.Initialize();
#pragma warning disable WFO5001 // modo de color del sistema (claro/oscuro) para la ventana de ajustes
        Application.SetColorMode(SystemColorMode.System);
#pragma warning restore WFO5001
        Performance.EnableEfficiencyMode();

        Log.Info($"IvaroVolt {Assembly.GetExecutingAssembly().GetName().Version} iniciado");
        Application.Run(new TrayApp());
        return 0;
    }
}
