using System.Diagnostics;
using IvaroVolt.Core;
using IvaroVolt.Devices;
using Microsoft.Win32;

namespace IvaroVolt.UI;

public sealed class TrayApp : ApplicationContext
{
    readonly SynchronizationContext _ui;
    readonly Settings _settings;
    readonly BatteryMonitor _monitor;
    readonly ContextMenuStrip _menu;
    readonly NotifyIcon _appIcon;
    readonly SortedDictionary<int, NotifyIcon> _slotIcons = new();
    readonly Dictionary<NotifyIcon, IntPtr> _iconHandles = new();
    readonly Dictionary<NotifyIcon, string> _iconKeys = new();
    readonly DevicePanel _panel;
    readonly DeviceWatcher _watcher;
    SettingsForm? _settingsForm;
    bool _updating;
    Updater.Release? _pendingRelease;
    IReadOnlyList<DeviceState> _devices = [];
    DateTime _lastPoll;
    bool _darkTaskbar = IconRenderer.TaskbarIsDark();

    public TrayApp()
    {
        _ui = SynchronizationContext.Current ?? new WindowsFormsSynchronizationContext();
        _settings = Settings.Load();
        Log.Verbose = _settings.VerboseLog;

        _menu = BuildMenu();
        _panel = new DevicePanel();
        _monitor = new BatteryMonitor(_settings, BatteryMonitor.DefaultProviders());

        // Orden de creación fijo (app primero, luego cada posición): Windows identifica los iconos por ese orden
        // y así recuerda cuáles elegiste mostrar en la barra.
        _appIcon = CreateNotifyIcon();
        _appIcon.Icon = LoadAppIcon();
        _appIcon.Text = "IvaroVolt — buscando dispositivos…";
        _appIcon.Visible = true;
        foreach (int slot in _settings.Slots.Values.Distinct().Order()) EnsureSlotIcon(slot);

        _panel.RefreshRequested += () => _monitor.RefreshNow();
        _panel.SettingsRequested += ShowSettings;
        _monitor.Updated += (devices, time) => _ui.Post(_ => OnUpdated(devices, time), null);
        _monitor.LowBattery += device => _ui.Post(_ => ShowLowBattery(device), null);
        _watcher = new DeviceWatcher(() => _monitor.RefreshNow(devicesChanged: true));
        SystemEvents.PowerModeChanged += OnPowerModeChanged;
        SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;

        _monitor.Start();

        // Aviso de versión nueva al arrancar: solo si el usuario lo activó, y como mucho una vez al día.
        if (_settings.CheckUpdatesOnStart && DateTime.Now - _settings.LastUpdateCheck > TimeSpan.FromDays(1))
        {
            var timer = new System.Windows.Forms.Timer { Interval = 30_000 };
            timer.Tick += (_, _) =>
            {
                timer.Stop();
                timer.Dispose();
                CheckForUpdates(interactive: false);
            };
            timer.Start();
        }
    }

    /// <summary>
    /// Tamaño de icono de la bandeja según la escala del monitor donde está la barra de tareas (16 px al 100 %, 20 al
    /// 125 %, 24 al 150 %…). Dibujar justo a ese tamaño evita que Windows lo reescale y quede borroso.
    /// </summary>
    static int IconSize
    {
        get
        {
            try
            {
                IntPtr tray = IvaroVolt.Native.Win32.FindWindow("Shell_TrayWnd", null);
                uint dpi = tray != IntPtr.Zero ? IvaroVolt.Native.Win32.GetDpiForWindow(tray) : 0;
                int size = dpi > 0 ? IvaroVolt.Native.Win32.GetSystemMetricsForDpi(IvaroVolt.Native.Win32.SM_CXSMICON, dpi) : 0;
                if (size >= 16) return size;
            }
            catch
            {
                // Windows antiguo: se usa el tamaño del sistema.
            }
            return SystemInformation.SmallIconSize.Width;
        }
    }

    NotifyIcon CreateNotifyIcon()
    {
        var icon = new NotifyIcon { ContextMenuStrip = _menu };
        icon.MouseClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Left) _panel.Toggle();
        };
        return icon;
    }

    NotifyIcon EnsureSlotIcon(int slot)
    {
        if (!_slotIcons.TryGetValue(slot, out var icon))
        {
            icon = CreateNotifyIcon();
            SetIcon(icon, null, ChargeState.Unknown, LinkState.NoResponse, DeviceKind.Other);
            _slotIcons[slot] = icon;
        }
        return icon;
    }

    IconStyle Style => Enum.TryParse<IconStyle>(_settings.IconStyle, out var style) ? style : IconStyle.BigNumber;

    /// <summary>Dibuja el icono solo si algo cambió desde la última vez.</summary>
    void SetIcon(NotifyIcon target, int? percent, ChargeState charge, LinkState link, DeviceKind kind)
    {
        string key = $"{percent}|{charge}|{link}|{kind}|{Style}|{_darkTaskbar}|{IconSize}";
        if (_iconKeys.TryGetValue(target, out var current) && current == key) return;

        var (icon, handle) = IconRenderer.Render(percent, charge, link, kind, Style, _darkTaskbar, IconSize);
        target.Icon = icon;
        if (_iconHandles.TryGetValue(target, out var old)) IconRenderer.Free(old);
        _iconHandles[target] = handle;
        _iconKeys[target] = key;
    }

    void OnUpdated(IReadOnlyList<DeviceState> devices, DateTime time)
    {
        _devices = devices;
        _lastPoll = time;
        var visible = new HashSet<int>();
        foreach (var d in devices.Where(d => !d.HideFromTray))
        {
            var icon = EnsureSlotIcon(d.Slot);
            SetIcon(icon, d.Percent, d.Charge, d.Link, d.Kind);
            var tooltip = Texts.Tooltip(d);
            if (icon.Text != tooltip) icon.Text = tooltip;
            if (!icon.Visible) icon.Visible = true;
            visible.Add(d.Slot);
        }
        foreach (var (slot, icon) in _slotIcons)
            if (!visible.Contains(slot) && icon.Visible) icon.Visible = false;

        // Si no queda ningún icono de dispositivo a la vista, el logo de IvaroVolt da acceso al panel y al menú.
        _appIcon.Text = devices.Count == 0
            ? "IvaroVolt — ningún dispositivo con batería detectado"
            : "IvaroVolt — todos los dispositivos están ocultos de la barra";
        _appIcon.Visible = visible.Count == 0;
        _panel.SetDevices(devices, time);
        _settingsForm?.DevicesUpdated(devices);
    }

    void ShowLowBattery(DeviceState d)
    {
        var icon = _slotIcons.TryGetValue(d.Slot, out var i) && i.Visible ? i : _appIcon;
        icon.ShowBalloonTip(8000, "Batería baja", $"{d.Name}: {d.Percent} %. Conviene cargarlo.", ToolTipIcon.Warning);
    }

    /// <summary>Redibuja los iconos con el estilo y el tema actuales (sin consultar los dispositivos).</summary>
    void Redraw()
    {
        _darkTaskbar = IconRenderer.TaskbarIsDark();
        OnUpdated(_devices, _lastPoll);
    }

    void OnUserPreferenceChanged(object? sender, UserPreferenceChangedEventArgs e)
    {
        // Cambio de tema claro/oscuro de Windows.
        if (e.Category is UserPreferenceCategory.General or UserPreferenceCategory.Color or UserPreferenceCategory.VisualStyle)
            _ui.Post(_ => Redraw(), null);
    }

    void OnPowerModeChanged(object? sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode == PowerModes.Resume)
            Task.Delay(5000).ContinueWith(_ => _monitor.RefreshNow(devicesChanged: true));
    }

    ContextMenuStrip BuildMenu()
    {
        var menu = new ContextMenuStrip();
        var refresh = new ToolStripMenuItem("Actualizar ahora", null, (_, _) => _monitor.RefreshNow());
        var settings = new ToolStripMenuItem("Ajustes…", null, (_, _) => ShowSettings()) { Font = new Font(menu.Font, FontStyle.Bold) };
        var diagnostics = new ToolStripMenuItem("Generar diagnóstico…", null, (_, _) => RunDiagnostics());
        var update = new ToolStripMenuItem("Buscar actualizaciones…", null, (_, _) => CheckForUpdates(interactive: true));
        var about = new ToolStripMenuItem("Acerca de IvaroVolt", null, (_, _) => ShowAbout());
        var exit = new ToolStripMenuItem("Salir", null, (_, _) => ExitThread());
        menu.Items.AddRange([settings, refresh, new ToolStripSeparator(), diagnostics, update, about, new ToolStripSeparator(), exit]);
        return menu;
    }

    void ShowSettings()
    {
        if (_settingsForm is { IsDisposed: false })
        {
            if (_settingsForm.WindowState == FormWindowState.Minimized) _settingsForm.WindowState = FormWindowState.Normal;
            _settingsForm.Activate();
            return;
        }

        _settingsForm = new SettingsForm(_settings, _monitor, RunDiagnostics);
        _settingsForm.AppearanceChanged += Redraw;
        _settingsForm.DevicesChanged += () => _monitor.SettingsChanged();
        _settingsForm.PollingChanged += () => _monitor.RefreshNow();
        _settingsForm.UpdateRequested += () => CheckForUpdates(interactive: true);
        _settingsForm.FormClosed += (_, _) => _settingsForm = null;
        _settingsForm.Show();
        _settingsForm.Activate();
    }

    /// <summary>
    /// Busca una versión nueva. Interactivo: pregunta y avisa del resultado. Automático (al arrancar): si hay versión
    /// nueva solo muestra una notificación; al hacer clic en ella se pregunta.
    /// </summary>
    async void CheckForUpdates(bool interactive)
    {
        if (_updating) return;
        _updating = true;
        try
        {
            var release = await Updater.CheckAsync();
            _settings.LastUpdateCheck = DateTime.Now;
            _settings.Save();

            if (release is null)
            {
                if (interactive)
                    MessageBox.Show($"Ya tienes la última versión ({Updater.CurrentVersion}).", "IvaroVolt",
                        MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            if (!interactive)
            {
                _pendingRelease = release;
                var icon = _slotIcons.Values.FirstOrDefault(i => i.Visible) ?? _appIcon;
                icon.BalloonTipClicked -= OnUpdateBalloonClicked;
                icon.BalloonTipClicked += OnUpdateBalloonClicked;
                icon.ShowBalloonTip(10000, "Hay una versión nueva de IvaroVolt",
                    $"Versión {release.Version}. Haz clic aquí para instalarla.", ToolTipIcon.Info);
                return;
            }

            var answer = MessageBox.Show(
                $"Hay una versión nueva: {release.Version} (tienes la {Updater.CurrentVersion}).\n\n" +
                "¿Descargarla e instalarla ahora? IvaroVolt se reiniciará solo y conservará tus ajustes.",
                "Actualización disponible", MessageBoxButtons.YesNo, MessageBoxIcon.Information);
            if (answer != DialogResult.Yes) return;

            _appIcon.Text = "IvaroVolt — descargando la actualización…";
            var exe = await Updater.DownloadAndReplaceAsync(release, null);
            Updater.Restart(exe);
            ExitThread();
        }
        catch (Exception e)
        {
            Log.Error("No se pudo buscar o instalar la actualización", e);
            if (interactive)
                MessageBox.Show($"No se pudo actualizar:\n{e.Message}\n\nPuedes descargar la última versión desde GitHub.",
                    "IvaroVolt", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        finally
        {
            _updating = false;
        }
    }

    void OnUpdateBalloonClicked(object? sender, EventArgs e)
    {
        if (sender is NotifyIcon icon) icon.BalloonTipClicked -= OnUpdateBalloonClicked;
        if (_pendingRelease is not null) CheckForUpdates(interactive: true);
    }

    static Icon LoadAppIcon()
    {
        try
        {
            if (Environment.ProcessPath is string exe && Icon.ExtractAssociatedIcon(exe) is Icon icon) return icon;
        }
        catch (Exception e)
        {
            Log.Error("No se pudo cargar el icono de la aplicación", e);
        }
        return SystemIcons.Application;
    }

    static void ShowAbout()
    {
        var assembly = System.Reflection.Assembly.GetExecutingAssembly();
        var version = assembly.GetName().Version?.ToString(3) ?? "";
        var copyright = assembly.GetCustomAttributes(typeof(System.Reflection.AssemblyCopyrightAttribute), false)
            .OfType<System.Reflection.AssemblyCopyrightAttribute>().FirstOrDefault()?.Copyright ?? "";
        MessageBox.Show(
            $"IvaroVolt {version}\n\nBatería de ratones, audífonos y mandos inalámbricos en la bandeja de Windows.\n\nCreado por Fernando\n{copyright}",
            "Acerca de IvaroVolt", MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    void RunDiagnostics()
    {
        Task.Run(() =>
        {
            try
            {
                var path = Diagnostics.Generate(_monitor);
                Process.Start("explorer.exe", $"/select,\"{path}\"");
            }
            catch (Exception ex)
            {
                Log.Error("No se pudo generar el diagnóstico", ex);
                _ui.Post(_ => MessageBox.Show($"No se pudo generar el diagnóstico:\n{ex.Message}", "IvaroVolt",
                    MessageBoxButtons.OK, MessageBoxIcon.Error), null);
            }
        });
    }

    protected override void ExitThreadCore()
    {
        SystemEvents.PowerModeChanged -= OnPowerModeChanged;
        SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
        _settingsForm?.Close();
        _monitor.Dispose();
        _watcher.Dispose();
        foreach (var icon in _slotIcons.Values.Append(_appIcon))
        {
            icon.Visible = false;
            icon.Dispose();
        }
        foreach (var handle in _iconHandles.Values) IconRenderer.Free(handle);
        _panel.Dispose();
        _menu.Dispose();
        Log.Info("IvaroVolt cerrado");
        base.ExitThreadCore();
    }
}
