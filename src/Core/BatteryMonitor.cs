using System.Diagnostics;
using IvaroVolt.Devices;
using IvaroVolt.Native;

namespace IvaroVolt.Core;

/// <summary>Estado mostrado de un dispositivo (ya filtrado y con la personalización del usuario aplicada).</summary>
public sealed class DeviceState
{
    public required string Id { get; init; }
    public string Name { get; set; } = "";
    public DeviceKind Kind { get; set; }
    public int? Percent { get; set; }
    public bool Approximate { get; set; }
    public ChargeState Charge { get; set; }
    public LinkState Link { get; set; }
    public string Source { get; set; } = "";
    public DateTime? LastGood { get; set; }
    public int Slot { get; set; }

    /// <summary>Nombre y tipo tal como los detectó el proveedor, antes de la personalización.</summary>
    public string DetectedName { get; set; } = "";
    public DeviceKind DetectedKind { get; set; }
    public bool HideFromTray { get; set; }

    internal int? Pending { get; set; }
    internal bool LowNotified { get; set; }

    public DeviceState Clone() => (DeviceState)MemberwiseClone();
}

public sealed class BatteryMonitor : IDisposable
{
    /// <summary>Cuánto tiempo se sigue mostrando el último valor de un dispositivo que deja de contestar.</summary>
    static readonly TimeSpan KeepLastValue = TimeSpan.FromHours(2);

    /// <summary>La lista de dispositivos USB se reutiliza entre consultas; Windows avisa cuando cambia.</summary>
    static readonly TimeSpan HidCacheLifetime = TimeSpan.FromMinutes(10);

    /// <summary>Mientras hay un juego a pantalla completa, cada cuánto se comprueba si ya terminó.</summary>
    static readonly TimeSpan PausedCheck = TimeSpan.FromSeconds(15);

    /// <summary>Un cambio mayor que esto, sin cambio de estado de carga, se confirma con una segunda lectura.</summary>
    const int SpikeThreshold = 15;

    static readonly object PollGate = new();

    readonly Settings _settings;
    readonly IReadOnlyList<IBatteryProvider> _providers;
    readonly Dictionary<string, DeviceState> _states = new();
    readonly AutoResetEvent _wake = new(false);
    volatile bool _stopping;
    volatile bool _rescan = true;
    volatile bool _forcePoll;
    Thread? _thread;
    List<HidInfo> _hid = [];
    DateTime _hidAt;

    public BatteryMonitor(Settings settings, IReadOnlyList<IBatteryProvider> providers)
    {
        _settings = settings;
        _providers = providers;
    }

    public static IReadOnlyList<IBatteryProvider> DefaultProviders() =>
        [new LogitechProvider(), new RazerProvider(), new HyperXProvider(), new HyperXCloudFlightProvider(),
         new WlmouseProvider(), new MchoseProvider(),
         new GameSirProvider(), new PlayStationProvider(), new XInputProvider(), new BluetoothProvider()];

    public IReadOnlyList<IBatteryProvider> Providers => _providers;

    /// <summary>Se lanza en el hilo del monitor tras cada consulta (o cambio de ajustes).</summary>
    public event Action<IReadOnlyList<DeviceState>, DateTime>? Updated;

    /// <summary>Se lanza en el hilo del monitor cuando un dispositivo cruza el umbral de batería baja.</summary>
    public event Action<DeviceState>? LowBattery;

    /// <summary>True mientras las consultas están en pausa por un juego a pantalla completa.</summary>
    public bool Paused { get; private set; }

    public DateTime LastPoll { get; private set; }

    /// <summary>Duración de la última consulta, para el diagnóstico.</summary>
    public TimeSpan LastPollDuration { get; private set; }

    public void Start()
    {
        _thread = new Thread(Loop) { IsBackground = true, Name = "BatteryMonitor", Priority = ThreadPriority.BelowNormal };
        _thread.Start();
    }

    /// <summary>Consulta ya. <paramref name="devicesChanged"/>: volver a enumerar los dispositivos USB.</summary>
    public void RefreshNow(bool devicesChanged = false)
    {
        if (devicesChanged) _rescan = true;
        _forcePoll = true;
        _wake.Set();
    }

    void Loop()
    {
        while (!_stopping)
        {
            bool forced = _forcePoll;
            _forcePoll = false;
            TimeSpan wait = TimeSpan.FromSeconds(Math.Max(5, _settings.PollSeconds));
            try
            {
                if (!forced && _settings.PauseInFullscreen && FullscreenDetector.IsActive())
                {
                    if (!Paused) Log.Info("Consultas en pausa: hay una aplicación a pantalla completa");
                    Paused = true;
                    wait = PausedCheck < wait ? PausedCheck : wait;
                }
                else
                {
                    if (Paused) Log.Info("Consultas reanudadas");
                    Paused = false;
                    PollOnce();
                }
            }
            catch (Exception e)
            {
                Log.Error("Fallo durante la consulta", e);
            }
            _wake.WaitOne(wait);
        }
    }

    /// <summary>Colecciones HID conocidas (de la caché).</summary>
    public IReadOnlyList<HidInfo> KnownHid
    {
        get { lock (PollGate) return _hid.ToList(); }
    }

    IReadOnlyList<HidInfo> CurrentHid()
    {
        if (_rescan || DateTime.Now - _hidAt > HidCacheLifetime)
        {
            _rescan = false;
            _hid = Hid.Enumerate();
            _hidAt = DateTime.Now;
            Log.Debug($"Dispositivos USB enumerados: {_hid.Count} colecciones HID");
        }
        return _hid;
    }

    /// <summary>Lecturas en bruto de todos los proveedores. Nunca se ejecutan dos consultas a la vez.</summary>
    public List<BatteryReading> CollectReadings(IReadOnlyList<HidInfo>? hid = null)
    {
        lock (PollGate)
        {
            hid ??= CurrentHid();
            var readings = new List<BatteryReading>();
            foreach (var provider in _providers)
            {
                try
                {
                    readings.AddRange(provider.Poll(hid));
                }
                catch (Exception e)
                {
                    Log.Error($"El proveedor {provider.Name} falló", e);
                }
            }
            return readings;
        }
    }

    void PollOnce()
    {
        var watch = Stopwatch.StartNew();
        var readings = CollectReadings();
        watch.Stop();
        LastPollDuration = watch.Elapsed;
        Log.Debug($"Consulta completada en {watch.ElapsedMilliseconds} ms ({readings.Count} dispositivos)");

        var now = DateTime.Now;
        var low = new List<DeviceState>();
        List<DeviceState> snapshot;

        lock (_states)
        {
            var seen = new HashSet<string>();
            foreach (var reading in readings)
            {
                if (!seen.Add(reading.Id)) continue;
                if (!_states.TryGetValue(reading.Id, out var state))
                {
                    state = new DeviceState { Id = reading.Id, Slot = _settings.SlotFor(reading.Id) };
                    _states[reading.Id] = state;
                    Log.Info($"Dispositivo detectado: {reading.Name} ({reading.Source})");
                }
                Apply(state, reading, now);
                ApplyOverride(state);
                if (CheckLow(state)) low.Add(state.Clone());
            }

            foreach (var id in _states.Keys.Where(k => !seen.Contains(k)).ToList())
            {
                Log.Info($"Dispositivo retirado: {_states[id].Name}");
                _states.Remove(id);
            }

            snapshot = SnapshotLocked();
        }

        LastPoll = now;
        Updated?.Invoke(snapshot, now);
        foreach (var state in low) LowBattery?.Invoke(state);
    }

    List<DeviceState> SnapshotLocked() => _states.Values.OrderBy(s => s.Slot).Select(s => s.Clone()).ToList();

    public IReadOnlyList<DeviceState> Snapshot()
    {
        lock (_states) return SnapshotLocked();
    }

    /// <summary>Vuelve a aplicar la personalización del usuario y notifica, sin consultar los dispositivos.</summary>
    public void SettingsChanged()
    {
        List<DeviceState> snapshot;
        lock (_states)
        {
            foreach (var s in _states.Values) ApplyOverride(s);
            snapshot = SnapshotLocked();
        }
        Updated?.Invoke(snapshot, LastPoll);
    }

    void ApplyOverride(DeviceState s)
    {
        var o = _settings.OverrideFor(s.Id);
        s.Name = string.IsNullOrWhiteSpace(o?.Name) ? s.DetectedName : o!.Name!;
        s.Kind = o?.Kind ?? s.DetectedKind;
        s.HideFromTray = o?.HideFromTray ?? false;
    }

    internal static void Apply(DeviceState s, BatteryReading r, DateTime now)
    {
        s.Name = s.DetectedName = r.Name;
        s.Kind = s.DetectedKind = r.Kind;
        s.Source = r.Source;

        if (r.Percent is not int incoming)
        {
            if (s.Link != r.Link) Log.Info($"{s.Name}: {Texts.Link(r.Link)}");
            s.Link = r.Link;
            s.Pending = null;
            if (r.Charge != ChargeState.Unknown) s.Charge = r.Charge;
            if (s.LastGood is not DateTime last || now - last > KeepLastValue) s.Percent = null;
            return;
        }

        bool chargeChanged = r.Charge != s.Charge;
        // Los niveles aproximados (mandos) van por escalones: no se filtran.
        if (!r.Approximate && s.Percent is int shown && s.Link == LinkState.Online && !chargeChanged
            && s.LastGood is DateTime lastGood && now - lastGood < TimeSpan.FromMinutes(10))
        {
            int diff = incoming - shown;

            // Salto brusco: no se muestra hasta que una segunda lectura lo confirme.
            if (Math.Abs(diff) >= SpikeThreshold)
            {
                if (s.Pending is int pending && Math.Abs(pending - incoming) <= 5)
                {
                    Log.Info($"{s.Name}: cambio confirmado {shown}% → {incoming}%");
                }
                else
                {
                    Log.Info($"{s.Name}: lectura descartada ({incoming}%, se mantiene {shown}%) a la espera de confirmación");
                    s.Pending = incoming;
                    s.LastGood = now;
                    return;
                }
            }
            // Mientras descarga, la batería no sube: se ignoran rebotes pequeños hacia arriba.
            else if (r.Charge == ChargeState.Discharging && diff is > 0 and <= 3)
            {
                s.Pending = null;
                s.LastGood = now;
                return;
            }
        }

        s.Pending = null;
        s.Percent = incoming;
        s.Approximate = r.Approximate;
        s.Charge = r.Charge;
        s.Link = LinkState.Online;
        s.LastGood = now;
    }

    internal bool CheckLow(DeviceState s)
    {
        int threshold = _settings.LowBatteryThreshold;
        if (s.Percent is not int percent || threshold <= 0) return false;

        if (s.Charge is ChargeState.Charging or ChargeState.Full || percent > threshold + 5)
        {
            s.LowNotified = false;
            return false;
        }

        if (percent <= threshold && s.Link == LinkState.Online && !s.LowNotified)
        {
            s.LowNotified = true;
            return true;
        }
        return false;
    }

    public void Dispose()
    {
        _stopping = true;
        _wake.Set();
        _thread?.Join(3000);
        _wake.Dispose();
    }
}
