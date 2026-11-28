using System.Diagnostics;
using System.Runtime.InteropServices;
using IvaroVolt.Native;

namespace IvaroVolt.Core;

/// <summary>Medidas para que IvaroVolt no compita con juegos ni otras aplicaciones.</summary>
public static class Performance
{
    /// <summary>
    /// Prioridad por debajo de lo normal y modo eficiencia de Windows 11 (EcoQoS): el sistema programa
    /// IvaroVolt en los núcleos de bajo consumo y a baja frecuencia, nunca por delante de un juego.
    /// </summary>
    public static void EnableEfficiencyMode()
    {
        try
        {
            Process.GetCurrentProcess().PriorityClass = ProcessPriorityClass.BelowNormal;
            var state = new Win32.PROCESS_POWER_THROTTLING_STATE
            {
                Version = 1,
                ControlMask = Win32.PROCESS_POWER_THROTTLING_EXECUTION_SPEED,
                StateMask = Win32.PROCESS_POWER_THROTTLING_EXECUTION_SPEED,
            };
            Win32.SetProcessInformation(Win32.GetCurrentProcess(), Win32.ProcessPowerThrottling, ref state,
                Marshal.SizeOf<Win32.PROCESS_POWER_THROTTLING_STATE>());
        }
        catch (Exception e)
        {
            Log.Error("No se pudo activar el modo eficiencia", e);
        }
    }
}

/// <summary>¿Hay un juego u otra aplicación a pantalla completa en primer plano?</summary>
public static class FullscreenDetector
{
    const int QUNS_BUSY = 2;                    // aplicación a pantalla completa
    const int QUNS_RUNNING_D3D_FULL_SCREEN = 3; // juego Direct3D en pantalla completa exclusiva
    const int QUNS_PRESENTATION_MODE = 4;
    const uint MONITOR_DEFAULTTONEAREST = 2;

    static readonly HashSet<string> ShellWindows =
        ["Progman", "WorkerW", "Shell_TrayWnd", "Shell_SecondaryTrayWnd", "Windows.UI.Core.CoreWindow"];

    public static bool IsActive()
    {
        try
        {
            if (Win32.SHQueryUserNotificationState(out int state) == 0
                && state is QUNS_BUSY or QUNS_RUNNING_D3D_FULL_SCREEN or QUNS_PRESENTATION_MODE)
                return true;

            // Juegos en "ventana sin bordes": la ventana activa cubre el monitor entero (barra de tareas incluida).
            return CoversMonitor(Win32.GetForegroundWindow());
        }
        catch
        {
            return false;
        }
    }

    /// <summary>True si la ventana cubre por completo su monitor (y no es el escritorio ni la barra de tareas).</summary>
    internal static bool CoversMonitor(IntPtr hwnd)
    {
        try
        {
            if (hwnd == IntPtr.Zero) return false;

            var name = new char[256];
            int len = Win32.GetClassName(hwnd, name, name.Length);
            if (len > 0 && ShellWindows.Contains(new string(name, 0, len))) return false;

            if (!Win32.GetWindowRect(hwnd, out var rect)) return false;
            var info = new Win32.MONITORINFO { cbSize = Marshal.SizeOf<Win32.MONITORINFO>() };
            if (!Win32.GetMonitorInfo(Win32.MonitorFromWindow(hwnd, MONITOR_DEFAULTTONEAREST), ref info)) return false;

            var m = info.rcMonitor;
            return rect.Left <= m.Left && rect.Top <= m.Top && rect.Right >= m.Right && rect.Bottom >= m.Bottom;
        }
        catch
        {
            return false;
        }
    }
}
