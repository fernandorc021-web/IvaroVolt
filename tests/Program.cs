using System.Drawing.Imaging;
using IvaroVolt.Core;
using IvaroVolt.Devices;
using IvaroVolt.UI;

// Pruebas sin hardware: filtro de lecturas, avisos de batería baja y dibujo de iconos.
Application.EnableVisualStyles(); // mismo aspecto que la app real
int failures = 0;

void Check(string name, bool ok, string detail = "")
{
    Console.WriteLine($"{(ok ? "OK   " : "FALLA")} {name} {detail}");
    if (!ok) failures++;
}

BatteryReading Read(int? pct, ChargeState charge = ChargeState.Discharging, LinkState link = LinkState.Online) =>
    new("test", "Ratón de prueba", DeviceKind.Mouse, pct, charge, link, "test");

var t0 = new DateTime(2026, 1, 1, 12, 0, 0);

// 1. Salto brusco: se retiene hasta que otra lectura lo confirma.
var s = new DeviceState { Id = "test" };
BatteryMonitor.Apply(s, Read(80), t0);
BatteryMonitor.Apply(s, Read(30), t0.AddSeconds(30));
Check("salto 80→30 se retiene", s.Percent == 80, $"(muestra {s.Percent})");
BatteryMonitor.Apply(s, Read(82), t0.AddSeconds(60));
Check("lectura normal descarta el salto pendiente", s.Percent == 80, $"(muestra {s.Percent})");
BatteryMonitor.Apply(s, Read(30), t0.AddSeconds(90));
BatteryMonitor.Apply(s, Read(31), t0.AddSeconds(120));
Check("salto confirmado se acepta", s.Percent == 31, $"(muestra {s.Percent})");

// 2. Rebote pequeño hacia arriba mientras descarga.
s = new DeviceState { Id = "test" };
BatteryMonitor.Apply(s, Read(70), t0);
BatteryMonitor.Apply(s, Read(72), t0.AddSeconds(30));
Check("rebote 70→72 descargando se ignora", s.Percent == 70, $"(muestra {s.Percent})");
BatteryMonitor.Apply(s, Read(69), t0.AddSeconds(60));
Check("bajada normal se acepta", s.Percent == 69, $"(muestra {s.Percent})");

// 3. Cambio de estado de carga: se acepta aunque el salto sea grande.
BatteryMonitor.Apply(s, Read(95, ChargeState.Charging), t0.AddSeconds(90));
Check("conectar el cable acepta el nuevo valor", s.Percent == 95 && s.Charge == ChargeState.Charging, $"(muestra {s.Percent} {s.Charge})");

// 4. Sin respuesta: conserva el último valor y marca el enlace.
BatteryMonitor.Apply(s, Read(null, ChargeState.Unknown, LinkState.NoResponse), t0.AddMinutes(5));
Check("sin respuesta conserva el último valor", s.Percent == 95 && s.Link == LinkState.NoResponse, $"(muestra {s.Percent} {s.Link})");
Check("texto de estado", Texts.Status(s) == "Sin respuesta · último valor 95 %", $"(\"{Texts.Status(s)}\")");
BatteryMonitor.Apply(s, Read(null, ChargeState.Unknown, LinkState.NoResponse), t0.AddHours(3));
Check("tras 2 h sin respuesta se olvida el valor", s.Percent is null, $"(muestra {s.Percent?.ToString() ?? "nada"})");

// 5. Tras volver a responder, un valor muy distinto se acepta (no hay referencia reciente).
BatteryMonitor.Apply(s, Read(40), t0.AddHours(3).AddMinutes(1));
Check("reconexión acepta el valor", s.Percent == 40 && s.Link == LinkState.Online, $"(muestra {s.Percent} {s.Link})");

// 6. Aviso de batería baja: una sola vez por cruce.
var settings = new Settings { LowBatteryThreshold = 20, Persist = false };
using var monitor = new BatteryMonitor(settings, []);
s = new DeviceState { Id = "test", Percent = 25, Charge = ChargeState.Discharging, Link = LinkState.Online };
Check("25 % no avisa", !monitor.CheckLow(s));
s.Percent = 19;
Check("19 % avisa", monitor.CheckLow(s));
Check("19 % no repite el aviso", !monitor.CheckLow(s));
s.Charge = ChargeState.Charging;
monitor.CheckLow(s);
s.Charge = ChargeState.Discharging;
Check("tras cargar puede volver a avisar", monitor.CheckLow(s));

// 6b. WLMOUSE: respuestas reales.
byte[] Frame(string hex)
{
    var bytes = hex.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(b => Convert.ToByte(b, 16)).ToList();
    while (bytes.Count < 65) bytes.Add(0);
    return bytes.ToArray();
}
// Las de un diagnóstico real de un receptor A870 (con otro programa preguntando a la vez): respuestas a otras órdenes, no deben confundirse con batería.
foreach (var hex in new[] { "00 A2 00 02 0A 01 81 00 06", "00 A1 00 02 02 01 82 00 00", "00 A2 00 02 02 01 80 00 00" })
{
    var p = WlmouseProvider.ParseFeature(Frame(hex));
    Check($"WLMOUSE ignora {hex}", p.Percent is null && !p.Asleep);
}
var wl = WlmouseProvider.ParseFeature(Frame("00 A1 00 02 02 00 83 01 60"));
Check("WLMOUSE lee 96 % cargando (captura real Beast X Max)", wl.Percent == 96 && wl.Charging, $"({wl.Percent} {wl.Charging})");
wl = WlmouseProvider.ParseFeature(Frame("00 A2 00 02 02 00 83 00 52"));
Check("WLMOUSE lee 82 % sin cargar", wl.Percent == 82 && !wl.Charging);
wl = WlmouseProvider.ParseFeature(Frame("00 00 A1 00 02 02 00 83 00 40"));
Check("WLMOUSE encuentra la respuesta desplazada un byte", wl.Percent == 64);
wl = WlmouseProvider.ParseFeature(Frame("00 A0 00 02 02 00 83 00 00"));
Check("WLMOUSE detecta ratón dormido", wl.Asleep);
var hb = WlmouseProvider.ParseHeartbeat(Frame("03 00 4B 00"));
Check("WLMOUSE latido 03 00 4B → 75 %", hb.Percent == 75 && !hb.Charging);
hb = WlmouseProvider.ParseHeartbeat(Frame("05 03 00 30 01"));
Check("WLMOUSE latido con ID delante → 48 % cargando", hb.Percent == 48 && hb.Charging);

// 6b-bis. Logitech HID++ 2.0.
var lg = LogitechProvider.ParseBattery(0x1004, [0x52, 0x08, 0x00]);
Check("Logitech 0x1004: 82 % descargando", lg.Percent == 82 && lg.Charge == ChargeState.Discharging);
lg = LogitechProvider.ParseBattery(0x1004, [0x40, 0x04, 0x01]);
Check("Logitech 0x1004: 64 % cargando", lg.Percent == 64 && lg.Charge == ChargeState.Charging);
lg = LogitechProvider.ParseBattery(0x1004, [0x00, 0x02, 0x00]);
Check("Logitech 0x1004 sin %: nivel aproximado", lg.Percent == 20 && lg.Approximate);
lg = LogitechProvider.ParseBattery(0x1001, [0x0F, 0x3C, 0x00]); // 3900 mV
Check("Logitech 0x1001: 3900 mV ≈ 67 %", lg.Percent == 67 && lg.Charge == ChargeState.Discharging, $"({lg.Percent})");
lg = LogitechProvider.ParseBattery(0x1001, [0x10, 0x68, 0x80]); // 4200 mV, cargando
Check("Logitech 0x1001 cargando: sin nivel (el voltaje engaña)", lg.Percent is null && lg.Charge == ChargeState.Charging);
lg = LogitechProvider.ParseBattery(0x1F20, [0x0F, 0xA0, 0x00]);
Check("Logitech 0x1F20: audífono apagado", lg.Percent is null);
Check("Logitech: ruta → instancia sin colección",
    LogitechProvider.InstanceKey(@"\\?\hid#vid_046d&pid_c547&mi_02&col01#7&1234abcd&0&0000#{4d1e55b2}")
    == LogitechProvider.InstanceKey(@"\\?\hid#vid_046d&pid_c547&mi_02&col02#7&1234abcd&0&0001#{4d1e55b2}"));

// 6b-ter. Razer: petición y respuesta real de un DeathAdder V4 Pro (02 1f 00 00 00 02 07 80 00 ab = 67 %).
var rz = RazerProvider.BuildRequest(0x1F, 0x07, 0x80);
Check("Razer: petición de 91 bytes con CRC", rz.Length == 91 && rz[2] == 0x1F && rz[7] == 0x07 && rz[8] == 0x80 && rz[89] == (0x02 ^ 0x07 ^ 0x80));
var rzReply = new byte[91];
new byte[] { 0x00, 0x02, 0x1F, 0x00, 0x00, 0x00, 0x02, 0x07, 0x80, 0x00, 0xAB }.CopyTo(rzReply, 0);
var rzParsed = RazerProvider.ParseReply(rzReply, 0x07, 0x80);
Check("Razer: 0xAB → 67 %", rzParsed.Status == 0x02 && rzParsed.Value is byte rv && (int)Math.Round(rv * 100 / 255.0) == 67);
Check("Razer: respuesta de otra orden se ignora", RazerProvider.ParseReply(rzReply, 0x0F, 0x03).Value is null);

// 6b-quater. Mandos: GameSir (captura real «01 60» = cargando, 96 %) y PlayStation.
var gsFrame = new byte[64];
gsFrame[0] = 0x12; gsFrame[35] = 0x01; gsFrame[36] = 0x60;
Check("GameSir: 96 % cargando", GameSirProvider.ParseState(gsFrame) is { Percent: 96, Charging: true });
var gsZero = new byte[64]; gsZero[0] = 0x12;
Check("GameSir: informe a cero se ignora", GameSirProvider.ParseState(gsZero) is null);
var gsNoId = new byte[65];
gsNoId[1] = 0x12; gsNoId[36] = 0x00; gsNoId[37] = 0x48;
Check("GameSir sin ID de informe: 72 %", GameSirProvider.ParseState(gsNoId) is { Percent: 72, Charging: false });
var nova = new byte[64];
nova[0] = 0x07; nova[1] = 0x0E; nova[2] = 0x0A; nova[3] = 0x01; nova[13] = 73;
Check("GameSir Nova Pro (SAPJoy): 73 %", GameSirProvider.ParseDeviceInfo(nova) is { Percent: 73, Charge: ChargeState.Discharging });
nova[13] = 255;
Check("GameSir Nova Pro: 255 = cargando", GameSirProvider.ParseDeviceInfo(nova) is { Percent: null, Charge: ChargeState.Charging });
nova[3] = 0x02;
Check("GameSir Nova Pro: respuesta de otra orden se ignora", GameSirProvider.ParseDeviceInfo(nova) is null);
var dsUsb = new byte[64]; dsUsb[0] = 0x01; dsUsb[53] = 0x07;          // descargando, nivel 7
Check("DualSense USB: 75 % descargando", PlayStationProvider.ParseDualSense(dsUsb) is { Percent: 75, Charge: ChargeState.Discharging });
var dsBt = new byte[78]; dsBt[0] = 0x31; dsBt[54] = 0x14;             // cargando, nivel 4
Check("DualSense Bluetooth: 45 % cargando", PlayStationProvider.ParseDualSense(dsBt) is { Percent: 45, Charge: ChargeState.Charging });
dsUsb[53] = 0x2A;
Check("DualSense: cargado", PlayStationProvider.ParseDualSense(dsUsb) is { Percent: 100, Charge: ChargeState.Full });
var ds4 = new byte[64]; ds4[0] = 0x01; ds4[30] = 0x15;                // cable, nivel 5
Check("DualShock 4 con cable: 55 % cargando", PlayStationProvider.ParseDualShock4(ds4) is { Percent: 55, Charge: ChargeState.Charging });
ds4[30] = 0x0E;
Check("DualShock 4 sin cable, nivel inválido se ignora", PlayStationProvider.ParseDualShock4(ds4) is null);
Check("PlayStation: clave estable", PlayStationProvider.StableKey(@"\\?\hid#a#7&abc&0&0000#{x}") == PlayStationProvider.StableKey(@"\\?\HID#A#7&ABC&0&0000#{x}"));

// 6b-quinquies. HyperX Cloud Flight: voltaje en los bytes 3-4.
Check("Cloud Flight: 3900 mV ≈ nivel válido", HyperXCloudFlightProvider.Parse([0x21, 0xFF, 0x05, 0x0F, 0x3C, 0, 0, 0]) is { Percent: > 0 and <= 100, Charge: ChargeState.Discharging });
Check("Cloud Flight: >4107 mV = cargando", HyperXCloudFlightProvider.Parse([0x21, 0xFF, 0x05, 0x10, 0x20, 0, 0, 0]) is { Percent: null, Charge: ChargeState.Charging });
Check("Cloud Flight: aviso de silencio se ignora", HyperXCloudFlightProvider.Parse([0x65, 0x01, 0, 0, 0]) is null);
Check("Cloud Flight: curva monótona", HyperXCloudFlightProvider.EstimateLevel(3700) < HyperXCloudFlightProvider.EstimateLevel(3900));

// 6c. Valores aproximados (mandos): no pasan por el filtro de saltos y se muestran con ≈.
s = new DeviceState { Id = "pad" };
var pad = new BatteryReading("pad", "Mando", DeviceKind.Controller, 100, ChargeState.Unknown, LinkState.Online, "XInput", Approximate: true);
BatteryMonitor.Apply(s, pad, t0);
BatteryMonitor.Apply(s, pad with { Percent = 60 }, t0.AddSeconds(30));
Check("mando: escalón 100→60 se acepta al momento", s.Percent == 60);
Check("mando: texto aproximado", Texts.Status(s) == "≈60 %", $"(\"{Texts.Status(s)}\")");

// 6c-bis. Mando inalámbrico que se enchufa por cable: pasa a «cargando» conservando el último nivel.
s = new DeviceState { Id = "pad2" };
var wireless = new BatteryReading("pad2", "Mando", DeviceKind.Controller, 60, ChargeState.Discharging, LinkState.Online, "XInput", Approximate: true);
BatteryMonitor.Apply(s, wireless, t0);
BatteryMonitor.Apply(s, wireless with { Percent = null, Charge = ChargeState.Charging }, t0.AddSeconds(30));
Check("mando enchufado: cargando con el último nivel", s.Percent == 60 && s.Charge == ChargeState.Charging && s.Link == LinkState.Online,
    $"({s.Percent} {s.Charge} {s.Link})");
Check("mando enchufado: texto", Texts.Status(s) == "≈60 % · cargando", $"(\"{Texts.Status(s)}\")");
Check("mando enchufado: marca de carga", IconRenderer.BadgeFor(s.Charge, s.Link) == IconRenderer.StatusBadge.Charging);
BatteryMonitor.Apply(s, wireless with { Percent = 100 }, t0.AddMinutes(40));
Check("mando desenchufado: nivel nuevo al momento", s.Percent == 100 && s.Charge == ChargeState.Discharging);
var noLevel = new DeviceState { Id = "pad3", Link = LinkState.Online, Charge = ChargeState.Charging };
Check("cargando sin nivel conocido", Texts.Status(noLevel) == "Cargando", $"(\"{Texts.Status(noLevel)}\")");
Check("en reposo lleva marca «z»", IconRenderer.BadgeFor(ChargeState.Unknown, LinkState.Asleep) == IconRenderer.StatusBadge.Asleep);

// 6d. Personalización por dispositivo.
var custom = new Settings { Persist = false };
custom.UpdateOverride("test", o => { o.Name = "Mi ratón"; o.Kind = DeviceKind.Keyboard; o.HideFromTray = true; });
Check("personalización guardada", custom.OverrideFor("test") is { Name: "Mi ratón", Kind: DeviceKind.Keyboard, HideFromTray: true });
custom.UpdateOverride("test", o => { o.Name = null; o.Kind = null; o.HideFromTray = false; });
Check("personalización vacía se elimina", custom.OverrideFor("test") is null);

// 7. Iconos: se generan y se guardan para revisarlos a ojo.
var dir = args.Length > 0 ? args[0] : Path.Combine(Path.GetTempPath(), "IvaroVolt-icons");
Directory.CreateDirectory(dir);
var cases = new (DeviceKind Kind, int? Pct, ChargeState Charge, LinkState Link)[]
{
    (DeviceKind.Mouse, 82, ChargeState.Discharging, LinkState.Online),
    (DeviceKind.Headset, 37, ChargeState.Charging, LinkState.Online),
    (DeviceKind.Headset, 14, ChargeState.Discharging, LinkState.Online),
    (DeviceKind.Keyboard, 100, ChargeState.Full, LinkState.Online),
    (DeviceKind.Controller, 55, ChargeState.Discharging, LinkState.Online),
    (DeviceKind.Other, 63, ChargeState.Unknown, LinkState.Online),
    (DeviceKind.Mouse, 70, ChargeState.Unknown, LinkState.Asleep),
};
var taskbarDark = Color.FromArgb(0x1C, 0x1C, 0x1C);
var taskbarLight = Color.FromArgb(0xEE, 0xEE, 0xEE);
int[] sizes = [16, 20, 24, 32];
const int zoom = 3, cell = 32 * zoom + 10;

void DrawRow(Graphics g, int y, int size, IconStyle style, bool dark, int scale)
{
    using (var bg = new SolidBrush(dark ? taskbarDark : taskbarLight))
        g.FillRectangle(bg, 0, y, 8 + cases.Length * (scale == 1 ? 40 : cell), (scale == 1 ? 40 : cell));
    for (int i = 0; i < cases.Length; i++)
    {
        var c = cases[i];
        var (icon, handle) = IconRenderer.Render(c.Pct, c.Charge, c.Link, c.Kind, style, dark, size);
        using (var bmp = icon.ToBitmap())
            g.DrawImage(bmp, new Rectangle(8 + i * (scale == 1 ? 40 : cell), y + 5, size * scale, size * scale));
        IconRenderer.Free(handle);
    }
}

using (var sheet = new Bitmap(8 + cases.Length * cell, (sizes.Length * 2 + 3) * cell + 5 * 40 + 20))
{
    using (var g = Graphics.FromImage(sheet))
    {
        g.Clear(Color.White);
        g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.NearestNeighbor;
        g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.Half;
        int y = 0;
        foreach (bool dark in new[] { true, false })
            foreach (int size in sizes)
            {
                DrawRow(g, y, size, IconStyle.Minimal, dark, zoom);
                y += cell;
            }
        DrawRow(g, y, 24, IconStyle.Classic, true, zoom);
        y += cell;
        DrawRow(g, y, 16, IconStyle.BigNumber, true, zoom);
        y += cell;
        DrawRow(g, y, 24, IconStyle.BigNumber, true, zoom);
        y += cell + 10;
        // Tamaño real (sin ampliar), como se ve en la barra a 100 % y 150 % de escala.
        DrawRow(g, y, 16, IconStyle.Minimal, true, 1); y += 40;
        DrawRow(g, y, 16, IconStyle.BigNumber, true, 1); y += 40;
        DrawRow(g, y, 16, IconStyle.Classic, true, 1); y += 40;
        DrawRow(g, y, 24, IconStyle.Minimal, true, 1); y += 40;
        DrawRow(g, y, 24, IconStyle.Minimal, false, 1);
    }
    // Tira para la guía: iconos de 32 px sobre una barra de tareas oscura, sin ampliar.
    using (var strip = new Bitmap(16 + cases.Length * 52, 52))
    {
        using (var g = Graphics.FromImage(strip))
        {
            g.Clear(taskbarDark);
            for (int i = 0; i < cases.Length; i++)
            {
                var c = cases[i];
                var (icon, handle) = IconRenderer.Render(c.Pct, c.Charge, c.Link, c.Kind, IconStyle.Minimal, true, 32);
                using (var bmp = icon.ToBitmap()) g.DrawImage(bmp, 18 + i * 52, 10, 32, 32);
                IconRenderer.Free(handle);
            }
        }
        strip.Save(Path.Combine(dir, "iconos-barra.png"), ImageFormat.Png);
    }

    var sheetPath = Path.Combine(dir, "iconos.png");
    sheet.Save(sheetPath, ImageFormat.Png);
    Check("iconos generados", File.Exists(sheetPath), sheetPath);
}

// 8. Panel: se dibuja con dispositivos de ejemplo y se guarda como imagen.
using (var panel = new DevicePanel())
{
    var demo = new List<DeviceState>
    {
        new() { Id = "a", Name = "WLMOUSE Beast X Pro", Kind = DeviceKind.Mouse, Percent = 82, Charge = ChargeState.Discharging, Link = LinkState.Online },
        new() { Id = "b", Name = "MCHOSE V9 Turbo+", Kind = DeviceKind.Headset, Percent = 37, Charge = ChargeState.Charging, Link = LinkState.Online },
        new() { Id = "c", Name = "WH-1000XM4", Kind = DeviceKind.Headset, Percent = 14, Charge = ChargeState.Unknown, Link = LinkState.Online },
    };
    panel.SetDevices(demo, DateTime.Now);
    panel.Toggle();
    Application.DoEvents();
    using var shot = new Bitmap(panel.Width, panel.Height);
    panel.DrawToBitmap(shot, new Rectangle(0, 0, panel.Width, panel.Height));
    var panelPath = Path.Combine(dir, "panel.png");
    shot.Save(panelPath, ImageFormat.Png);
    panel.Hide();
    Check("panel dibujado", File.Exists(panelPath), panelPath);
}

// 9. Ventana de ajustes con dispositivos de ejemplo (un proveedor falso alimenta un monitor real).
{
    var formSettings = new Settings { Persist = false, PauseInFullscreen = false };
    formSettings.UpdateOverride("demo:headset", o => o.Name = "Mi audífono");
    using var demoMonitor = new BatteryMonitor(formSettings, [new FakeProvider()]);
    using var ready = new ManualResetEventSlim();
    demoMonitor.Updated += (_, _) => ready.Set();
    demoMonitor.Start();
    Check("monitor de ejemplo consultó", ready.Wait(5000));
    var shown = demoMonitor.Snapshot();
    Check("personalización aplicada al nombre", shown.Any(d => d.Name == "Mi audífono" && d.DetectedName == "MCHOSE V9 Turbo+"));

    using var form = new SettingsForm(formSettings, demoMonitor, () => { });
    form.StartPosition = FormStartPosition.Manual;
    form.Location = new Point(-3000, -3000);
    form.Show();
    Application.DoEvents();
    var tabs = form.Controls.OfType<TabControl>().First();
    for (int i = 0; i < tabs.TabPages.Count; i++)
    {
        tabs.SelectedIndex = i;
        Application.DoEvents();
        using var shot = new Bitmap(form.Width, form.Height);
        form.DrawToBitmap(shot, new Rectangle(0, 0, form.Width, form.Height));
        shot.Save(Path.Combine(dir, $"ajustes-{i}.png"), ImageFormat.Png);
    }
    form.Close();
    Check("ventana de ajustes dibujada", File.Exists(Path.Combine(dir, "ajustes-0.png")));

    // Capturas reales (con el aspecto de Windows) para la documentación: solo con --screens.
    if (args.Contains("--screens"))
    {
        // PrintWindow con PW_RENDERFULLCONTENT pide a Windows la imagen de la propia ventana (marco de Windows 11
        // incluido) sin leer la pantalla: no se cuela nada de lo que haya detrás.
        formSettings.PauseInFullscreen = true; // como viene por defecto
        using var real = new SettingsForm(formSettings, demoMonitor, () => { })
        {
            StartPosition = FormStartPosition.Manual,
            Location = new Point(-4000, 60),
            ShowInTaskbar = false,
        };
        real.Show();
        var realTabs = real.Controls.OfType<TabControl>().First();
        foreach (var (index, file) in new[] { (0, "ajustes-dispositivos.png"), (1, "ajustes-general.png") })
        {
            realTabs.SelectedIndex = index;
            for (int i = 0; i < 10; i++) { Application.DoEvents(); Thread.Sleep(30); }
            using var shot = new Bitmap(real.Width, real.Height);
            using (var g = Graphics.FromImage(shot))
            {
                IntPtr hdc = g.GetHdc();
                Native.PrintWindow(real.Handle, hdc, 2);
                g.ReleaseHdc(hdc);
            }
            shot.Save(Path.Combine(dir, file), ImageFormat.Png);
        }
        real.Close();
    }
}

// 9b. Detección de pantalla completa (simula un juego en ventana sin bordes durante medio segundo).
{
    using var window = new Form { StartPosition = FormStartPosition.Manual, Bounds = new Rectangle(100, 100, 400, 300), ShowInTaskbar = false };
    window.Show();
    Application.DoEvents();
    Check("una ventana normal no cuenta como pantalla completa", !FullscreenDetector.CoversMonitor(window.Handle));
    window.Close();
    using var game = new Form
    {
        FormBorderStyle = FormBorderStyle.None,
        StartPosition = FormStartPosition.Manual,
        Bounds = Screen.PrimaryScreen!.Bounds,
        TopMost = true,
        BackColor = Color.Black,
        ShowInTaskbar = false,
    };
    game.Show();
    game.Activate();
    for (int i = 0; i < 10; i++) { Application.DoEvents(); Thread.Sleep(50); }
    Check("detecta un juego a pantalla completa", FullscreenDetector.CoversMonitor(game.Handle));
    game.Close();
}

// 10. Coste de cada parte de una consulta en este PC (informativo, no es una prueba).
{
    Console.WriteLine("\nCoste medio por consulta (este PC):");
    void Bench(string name, Action action, int runs = 20)
    {
        action();
        var cpu0 = System.Diagnostics.Process.GetCurrentProcess().TotalProcessorTime;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        for (int i = 0; i < runs; i++) action();
        sw.Stop();
        var cpu = System.Diagnostics.Process.GetCurrentProcess().TotalProcessorTime - cpu0;
        Console.WriteLine($"  {name,-38} {sw.Elapsed.TotalMilliseconds / runs,7:N2} ms reales · {cpu.TotalMilliseconds / runs,6:N2} ms de CPU");
    }
    var hidList = IvaroVolt.Native.Hid.Enumerate();
    Bench($"Enumerar USB ({hidList.Count} colecciones)", () => IvaroVolt.Native.Hid.Enumerate());
    Bench("Bluetooth (propiedades de Windows)", () => new BluetoothProvider().Poll(hidList).ToList());
    Bench("Mandos (XInput)", () => new XInputProvider().Poll(hidList).ToList());
    Bench("Detectar pantalla completa", () => FullscreenDetector.IsActive(), 200);
    var benchMonitor = new BatteryMonitor(new Settings { Persist = false }, BatteryMonitor.DefaultProviders());
    benchMonitor.CollectReadings();
    Bench("Consulta completa (con caché USB)", () => benchMonitor.CollectReadings());
    Bench("Dibujar un icono", () => { var (ic, h) = IconRenderer.Render(82, ChargeState.Discharging, LinkState.Online, DeviceKind.Mouse, IconStyle.Minimal, true, 24); IconRenderer.Free(h); }, 200);
}

Console.WriteLine(failures == 0 ? "\nTodas las pruebas pasaron." : $"\n{failures} prueba(s) fallaron.");
return failures == 0 ? 0 : 1;

sealed class FakeProvider : IBatteryProvider
{
    public string Name => "Demo";
    public bool Claims(IvaroVolt.Native.HidInfo hid) => false;
    public IEnumerable<BatteryReading> Poll(IReadOnlyList<IvaroVolt.Native.HidInfo> hid) =>
    [
        new("demo:mouse", "WLMOUSE Beast X Pro", DeviceKind.Mouse, 82, ChargeState.Discharging, LinkState.Online, "WLMOUSE"),
        new("demo:headset", "MCHOSE V9 Turbo+", DeviceKind.Headset, 100, ChargeState.Discharging, LinkState.Online, "MCHOSE"),
        new("demo:pad", "Mando de Xbox", DeviceKind.Controller, 60, ChargeState.Unknown, LinkState.Online, "XInput", Approximate: true),
    ];
}
static class Native
{
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    public static extern bool PrintWindow(IntPtr hwnd, IntPtr hdc, uint flags);
}