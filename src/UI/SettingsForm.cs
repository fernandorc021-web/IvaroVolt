using System.Diagnostics;
using IvaroVolt.Core;
using IvaroVolt.Devices;
using IvaroVolt.Native;

namespace IvaroVolt.UI;

/// <summary>Ventana de ajustes: personalizar los dispositivos y las opciones generales. Los cambios se aplican al momento.</summary>
public sealed class SettingsForm : Form
{
    static readonly (int Seconds, string Label)[] Intervals =
        [(15, "15 segundos"), (30, "30 segundos"), (60, "1 minuto (recomendado)"), (120, "2 minutos"), (300, "5 minutos")];

    static readonly (int Percent, string Label)[] Thresholds =
        [(0, "Desactivado"), (10, "Al 10 %"), (15, "Al 15 %"), (20, "Al 20 %"), (30, "Al 30 %")];

    static readonly (DeviceKind? Kind, string Label)[] Kinds =
    [
        (null, "Automático"), (DeviceKind.Mouse, "Ratón"), (DeviceKind.Headset, "Audífono"),
        (DeviceKind.Keyboard, "Teclado"), (DeviceKind.Controller, "Mando"), (DeviceKind.Other, "Otro"),
    ];

    public const string SupportUrl = "https://github.com/fernandorc021-web/IvaroVolt/issues/new/choose";

    readonly Settings _settings;
    readonly BatteryMonitor _monitor;
    readonly Action _runDiagnostics;
    readonly DataGridView _grid = new();
    readonly ListBox _others = new();
    bool _loading;

    /// <summary>Cambió el estilo del icono: hay que redibujar.</summary>
    public event Action? AppearanceChanged;

    /// <summary>Cambió el nombre, tipo o visibilidad de algún dispositivo.</summary>
    public event Action? DevicesChanged;

    /// <summary>Cambió el intervalo de consulta.</summary>
    public event Action? PollingChanged;

    /// <summary>El usuario pidió buscar actualizaciones.</summary>
    public event Action? UpdateRequested;

    public SettingsForm(Settings settings, BatteryMonitor monitor, Action runDiagnostics)
    {
        _settings = settings;
        _monitor = monitor;
        _runDiagnostics = runDiagnostics;

        Text = "Ajustes de IvaroVolt";
        Font = new Font("Segoe UI", 9f);
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoScaleDimensions = new SizeF(96f, 96f);
        ClientSize = new Size(720, 540);
        MinimumSize = new Size(600, 480);
        StartPosition = FormStartPosition.CenterScreen;
        ShowInTaskbar = true;
        try
        {
            if (Environment.ProcessPath is string exe) Icon = Icon.ExtractAssociatedIcon(exe);
        }
        catch
        {
            // sin icono
        }

        var tabs = new TabControl { Dock = DockStyle.Fill, Padding = new Point(14, 6) };
        tabs.TabPages.Add(BuildDevicesTab());
        tabs.TabPages.Add(BuildGeneralTab());

        var close = new Button { Text = "Cerrar", AutoSize = true, Anchor = AnchorStyles.Right, Padding = new Padding(10, 2, 10, 2) };
        close.Click += (_, _) => Close();
        var bottom = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom,
            FlowDirection = FlowDirection.RightToLeft,
            AutoSize = true,
            Padding = new Padding(8),
        };
        bottom.Controls.Add(close);
        CancelButton = close;

        Controls.Add(tabs);
        Controls.Add(bottom);

        LoadDevices(_monitor.Snapshot());
        LoadOthers();
    }

    // ------------------------------------------------------------------ Dispositivos

    TabPage BuildDevicesTab()
    {
        var page = new TabPage("Dispositivos") { Padding = new Padding(12) };
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 5 };
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 55));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 45));

        layout.Controls.Add(new Label
        {
            Text = "Dispositivos con batería. Cambia el nombre o el tipo con un clic, y elige cuáles se ven en la barra de tareas.",
            AutoSize = true,
            MaximumSize = new Size(680, 0),
            Margin = new Padding(0, 0, 0, 8),
        });

        _grid.Dock = DockStyle.Fill;
        _grid.AllowUserToAddRows = false;
        _grid.AllowUserToDeleteRows = false;
        _grid.AllowUserToResizeRows = false;
        _grid.RowHeadersVisible = false;
        _grid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
        _grid.MultiSelect = false;
        _grid.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
        _grid.EditMode = DataGridViewEditMode.EditOnEnter;
        _grid.BorderStyle = BorderStyle.FixedSingle;
        _grid.BackgroundColor = SystemColors.Window;

        _grid.Columns.Add(new DataGridViewCheckBoxColumn { Name = "bar", HeaderText = "En la barra", FillWeight = 16 });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "name", HeaderText = "Nombre", FillWeight = 40 });
        var kind = new DataGridViewComboBoxColumn
        {
            Name = "kind",
            HeaderText = "Tipo",
            FillWeight = 22,
            DisplayStyle = DataGridViewComboBoxDisplayStyle.DropDownButton,
            FlatStyle = FlatStyle.Flat,
        };
        kind.Items.AddRange(Kinds.Select(k => (object)k.Label).ToArray());
        _grid.Columns.Add(kind);
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "battery", HeaderText = "Batería", ReadOnly = true, FillWeight = 26 });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "source", HeaderText = "Conexión", ReadOnly = true, FillWeight = 18 });

        _grid.CurrentCellDirtyStateChanged += (_, _) =>
        {
            // Casillas y listas se guardan al momento, sin esperar a salir de la celda.
            if (_grid.IsCurrentCellDirty && _grid.CurrentCell is DataGridViewCheckBoxCell or DataGridViewComboBoxCell)
                _grid.CommitEdit(DataGridViewDataErrorContexts.Commit);
        };
        _grid.CellValueChanged += OnCellChanged;
        _grid.DataError += (_, e) => e.ThrowException = false;
        layout.Controls.Add(_grid);

        var reset = new Button { Text = "Restablecer el dispositivo seleccionado", AutoSize = true, Margin = new Padding(0, 6, 0, 12) };
        reset.Click += (_, _) => ResetSelected();
        layout.Controls.Add(reset);

        layout.Controls.Add(new Label
        {
            Text = "Otros dispositivos conectados (solo informativo). Todavía no son compatibles o no informan su batería, " +
                   "por eso no se pueden añadir a la lista de arriba. Si alguno es inalámbrico, genera un diagnóstico y " +
                   "compártelo en GitHub para que se le pueda añadir soporte.",
            AutoSize = true,
            MaximumSize = new Size(680, 0),
            Margin = new Padding(0, 0, 0, 6),
        });

        var othersPanel = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1 };
        othersPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        othersPanel.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        _others.Dock = DockStyle.Fill;
        _others.IntegralHeight = false;
        _others.SelectionMode = SelectionMode.None;
        othersPanel.Controls.Add(_others, 0, 0);

        var buttons = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true, Margin = new Padding(8, 0, 0, 0) };
        var diag = new Button { Text = "Generar diagnóstico…", AutoSize = true };
        diag.Click += (_, _) => _runDiagnostics();
        var refresh = new Button { Text = "Actualizar lista", AutoSize = true };
        refresh.Click += (_, _) =>
        {
            _monitor.RefreshNow(devicesChanged: true);
            LoadOthers();
        };
        // Solo abre la página en el navegador: el usuario decide qué adjunta.
        var support = new Button { Text = "Pedir soporte en GitHub", AutoSize = true };
        support.Click += (_, _) =>
        {
            try { Process.Start(new ProcessStartInfo(SupportUrl) { UseShellExecute = true }); }
            catch (Exception ex) { Log.Error("No se pudo abrir el navegador", ex); }
        };
        buttons.Controls.Add(diag);
        buttons.Controls.Add(support);
        buttons.Controls.Add(refresh);
        othersPanel.Controls.Add(buttons, 1, 0);
        layout.Controls.Add(othersPanel);

        page.Controls.Add(layout);
        return page;
    }

    void LoadDevices(IReadOnlyList<DeviceState> devices)
    {
        _loading = true;
        try
        {
            _grid.Rows.Clear();
            foreach (var d in devices) AddOrUpdateRow(d);

            // Dispositivos personalizados que ahora no están conectados.
            foreach (var (id, o) in _settings.Devices.ToList())
            {
                if (devices.Any(d => d.Id == id)) continue;
                int row = _grid.Rows.Add(!o.HideFromTray, o.Name ?? id, KindLabel(o.Kind), "Desconectado", "");
                _grid.Rows[row].Tag = id;
            }
        }
        finally
        {
            _loading = false;
        }
    }

    void AddOrUpdateRow(DeviceState d)
    {
        var row = _grid.Rows.Cast<DataGridViewRow>().FirstOrDefault(r => (string?)r.Tag == d.Id);
        var o = _settings.OverrideFor(d.Id);
        string battery = Texts.Status(d);
        if (row is null)
        {
            int index = _grid.Rows.Add(!d.HideFromTray, d.Name, KindLabel(o?.Kind), battery, d.Source);
            row = _grid.Rows[index];
            row.Tag = d.Id;
            row.Cells["kind"].ToolTipText = $"Detectado: {KindLabel(d.DetectedKind)}";
            row.Cells["name"].ToolTipText = $"Nombre detectado: {d.DetectedName}";
            return;
        }

        // Al refrescar no se pisa la celda que el usuario está editando.
        row.Cells["battery"].Value = battery;
        row.Cells["source"].Value = d.Source;
    }

    /// <summary>Llamado en cada consulta: actualiza la batería mostrada.</summary>
    public void DevicesUpdated(IReadOnlyList<DeviceState> devices)
    {
        if (IsDisposed) return;
        _loading = true;
        try
        {
            foreach (var d in devices) AddOrUpdateRow(d);
        }
        finally
        {
            _loading = false;
        }
    }

    void OnCellChanged(object? sender, DataGridViewCellEventArgs e)
    {
        if (_loading || e.RowIndex < 0) return;
        var row = _grid.Rows[e.RowIndex];
        if (row.Tag is not string id) return;
        var detected = _monitor.Snapshot().FirstOrDefault(d => d.Id == id);

        switch (_grid.Columns[e.ColumnIndex].Name)
        {
            case "bar":
                bool show = row.Cells["bar"].Value is true;
                _settings.UpdateOverride(id, o => o.HideFromTray = !show);
                break;
            case "name":
                string name = (row.Cells["name"].Value as string ?? "").Trim();
                _settings.UpdateOverride(id, o =>
                    o.Name = name.Length == 0 || (detected is not null && name == detected.DetectedName) ? null : name);
                if (name.Length == 0 && detected is not null)
                {
                    _loading = true;
                    row.Cells["name"].Value = detected.DetectedName;
                    _loading = false;
                }
                break;
            case "kind":
                var label = row.Cells["kind"].Value as string;
                var kind = Kinds.FirstOrDefault(k => k.Label == label).Kind;
                _settings.UpdateOverride(id, o => o.Kind = kind);
                break;
            default:
                return;
        }
        DevicesChanged?.Invoke();
    }

    void ResetSelected()
    {
        if (_grid.CurrentRow?.Tag is not string id) return;
        _settings.UpdateOverride(id, o =>
        {
            o.Name = null;
            o.Kind = null;
            o.HideFromTray = false;
        });
        DevicesChanged?.Invoke();
        LoadDevices(_monitor.Snapshot());
    }

    static string KindLabel(DeviceKind? kind) => Kinds.First(k => k.Kind == kind).Label;

    void LoadOthers()
    {
        _others.Items.Clear();
        var providers = _monitor.Providers;
        var hid = _monitor.KnownHid
            .Where(h => h.Vid != 0 && h.Product.Length > 0 && !providers.Any(p => p.Claims(h)))
            .Where(h => !h.Product.Contains("VHF", StringComparison.OrdinalIgnoreCase))
            .GroupBy(h => (h.Vid, h.Pid))
            .Select(g => $"{g.First().Product}   ·   USB {g.Key.Vid:X4}:{g.Key.Pid:X4}");

        IEnumerable<string> bluetooth = [];
        try
        {
            var nodes = BluetoothProvider.Scan();
            var withBattery = nodes.Where(n => n.Battery is not null && n.Address is not null)
                .Select(n => n.Address!.ToUpperInvariant()).ToHashSet();
            bluetooth = nodes
                .Where(n => n.IsDeviceNode && n.Connected == true && n.Address is not null
                            && !withBattery.Contains(n.Address.ToUpperInvariant()))
                .Select(n => $"{n.Name ?? n.Address}   ·   Bluetooth (Windows no informa su batería)");
        }
        catch (Exception e)
        {
            Log.Error("No se pudo listar los dispositivos Bluetooth", e);
        }

        foreach (var line in hid.Concat(bluetooth).Distinct().Order()) _others.Items.Add(line);
        if (_others.Items.Count == 0) _others.Items.Add("(ninguno)");
    }

    // ------------------------------------------------------------------ General

    TabPage BuildGeneralTab()
    {
        var page = new TabPage("General") { Padding = new Padding(16) };
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, AutoSize = true };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

        var interval = Combo(Intervals.Select(i => i.Label), Array.FindIndex(Intervals, i => i.Seconds == _settings.PollSeconds));
        interval.SelectedIndexChanged += (_, _) =>
        {
            _settings.PollSeconds = Intervals[interval.SelectedIndex].Seconds;
            _settings.Save();
            PollingChanged?.Invoke();
        };
        AddRow(layout, "Consultar la batería cada:", interval);

        var low = Combo(Thresholds.Select(t => t.Label), Array.FindIndex(Thresholds, t => t.Percent == _settings.LowBatteryThreshold));
        low.SelectedIndexChanged += (_, _) =>
        {
            _settings.LowBatteryThreshold = Thresholds[low.SelectedIndex].Percent;
            _settings.Save();
        };
        AddRow(layout, "Aviso de batería baja:", low);

        string[] styleNames = [nameof(IconStyle.BigNumber), nameof(IconStyle.Minimal), nameof(IconStyle.Classic)];
        var style = Combo(["Número grande (el más legible, recomendado)", "Minimalista (dibujo del dispositivo + número)", "Clásico (cuadro de color)"],
            Math.Max(0, Array.IndexOf(styleNames, _settings.IconStyle)));
        style.SelectedIndexChanged += (_, _) =>
        {
            _settings.IconStyle = styleNames[style.SelectedIndex];
            _settings.Save();
            AppearanceChanged?.Invoke();
        };
        AddRow(layout, "Estilo del icono:", style);

        bool startupEnabled;
        try { startupEnabled = Startup.Enabled; }
        catch { startupEnabled = false; }
        var startup = Check("Iniciar IvaroVolt con Windows", startupEnabled);
        startup.CheckedChanged += (_, _) =>
        {
            try { Startup.Enabled = startup.Checked; }
            catch (Exception ex) { Log.Error("No se pudo cambiar el inicio automático", ex); }
        };
        AddFull(layout, startup);

        var pause = Check("Pausar las consultas mientras juegas o usas una aplicación a pantalla completa (recomendado)",
            _settings.PauseInFullscreen);
        pause.CheckedChanged += (_, _) =>
        {
            _settings.PauseInFullscreen = pause.Checked;
            _settings.Save();
        };
        AddFull(layout, pause);

        var verbose = Check("Registro detallado (solo para investigar problemas)", _settings.VerboseLog);
        verbose.CheckedChanged += (_, _) =>
        {
            _settings.VerboseLog = verbose.Checked;
            Log.Verbose = verbose.Checked;
            _settings.Save();
        };
        AddFull(layout, verbose);

        var autoUpdate = Check("Avisarme al iniciar si hay una versión nueva (se conecta a GitHub como mucho una vez al día)",
            _settings.CheckUpdatesOnStart);
        autoUpdate.CheckedChanged += (_, _) =>
        {
            _settings.CheckUpdatesOnStart = autoUpdate.Checked;
            _settings.Save();
        };
        AddFull(layout, autoUpdate);

        var update = new Button { Text = "Buscar actualizaciones", AutoSize = true, Margin = new Padding(0, 14, 0, 0) };
        update.Click += (_, _) => UpdateRequested?.Invoke();
        AddFull(layout, update);

        var folder = new Button { Text = "Abrir carpeta de datos", AutoSize = true, Margin = new Padding(0, 14, 0, 0) };
        folder.Click += (_, _) =>
        {
            Directory.CreateDirectory(Log.DataDir);
            Process.Start("explorer.exe", $"\"{Log.DataDir}\"");
        };
        AddFull(layout, folder);

        var version = System.Reflection.Assembly.GetExecutingAssembly().GetName().Version?.ToString(3);
        AddFull(layout, new Label
        {
            Text = $"IvaroVolt {version} · Creado por Fernando",
            AutoSize = true,
            ForeColor = SystemColors.GrayText,
            Margin = new Padding(0, 18, 0, 0),
        });

        page.Controls.Add(layout);
        return page;
    }

    static ComboBox Combo(IEnumerable<string> items, int selected)
    {
        var combo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 330 };
        combo.Items.AddRange(items.Cast<object>().ToArray());
        combo.SelectedIndex = Math.Max(0, selected);
        return combo;
    }

    static CheckBox Check(string text, bool value) =>
        new() { Text = text, Checked = value, AutoSize = true, Margin = new Padding(0, 8, 0, 0) };

    static void AddRow(TableLayoutPanel layout, string label, Control control)
    {
        int row = layout.RowCount++;
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.Controls.Add(new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 8, 12, 8) }, 0, row);
        control.Margin = new Padding(0, 4, 0, 4);
        layout.Controls.Add(control, 1, row);
    }

    static void AddFull(TableLayoutPanel layout, Control control)
    {
        int row = layout.RowCount++;
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.Controls.Add(control, 0, row);
        layout.SetColumnSpan(control, 2);
    }
}
