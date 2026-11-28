namespace IvaroVolt.UI;

/// <summary>
/// Ventana oculta que recibe WM_DEVICECHANGE: al conectar o quitar un receptor se consulta enseguida
/// en lugar de esperar al siguiente intervalo.
/// </summary>
public sealed class DeviceWatcher : NativeWindow, IDisposable
{
    const int WM_DEVICECHANGE = 0x0219;
    const int DBT_DEVNODES_CHANGED = 0x0007;
    const int DBT_DEVICEARRIVAL = 0x8000;
    const int DBT_DEVICEREMOVECOMPLETE = 0x8004;

    readonly System.Windows.Forms.Timer _debounce = new() { Interval = 2000 };

    public DeviceWatcher(Action onChanged)
    {
        _debounce.Tick += (_, _) =>
        {
            _debounce.Stop();
            onChanged();
        };
        // Ventana de nivel superior invisible (las ventanas solo-mensaje no reciben estas difusiones).
        CreateHandle(new CreateParams { Caption = "IvaroVolt.DeviceWatcher" });
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WM_DEVICECHANGE && (int)m.WParam is DBT_DEVNODES_CHANGED or DBT_DEVICEARRIVAL or DBT_DEVICEREMOVECOMPLETE)
        {
            _debounce.Stop();
            _debounce.Start();
        }
        base.WndProc(ref m);
    }

    public void Dispose()
    {
        _debounce.Dispose();
        DestroyHandle();
    }
}
