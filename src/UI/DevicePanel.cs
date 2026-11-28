using System.Drawing.Drawing2D;
using System.Drawing.Text;
using IvaroVolt.Core;
using IvaroVolt.Devices;
using IvaroVolt.Native;
using Microsoft.Win32;

namespace IvaroVolt.UI;

/// <summary>Ventana emergente junto a la bandeja con todos los dispositivos.</summary>
public sealed class DevicePanel : Form
{
    IReadOnlyList<DeviceState> _devices = [];
    DateTime _lastPoll;
    DateTime _hiddenAt;
    RectangleF _refreshRect;
    RectangleF _settingsRect;
    bool _dark;

    readonly Font _titleFont = new("Segoe UI Semibold", 11f);
    readonly Font _nameFont = new("Segoe UI Semibold", 10f);
    readonly Font _textFont = new("Segoe UI", 9f);
    readonly Image? _mark = LoadMark();

    static Image? LoadMark()
    {
        using var stream = typeof(DevicePanel).Assembly.GetManifestResourceStream("IvaroVolt.ivaro-mark.png");
        return stream is null ? null : new Bitmap(stream);
    }

    public event Action? RefreshRequested;
    public event Action? SettingsRequested;

    public DevicePanel()
    {
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        StartPosition = FormStartPosition.Manual;
        DoubleBuffered = true;
        AutoScaleMode = AutoScaleMode.None;
        Text = "IvaroVolt";
        Deactivate += (_, _) => HidePanel();
        KeyPreview = true;
        KeyDown += (_, e) => { if (e.KeyCode == Keys.Escape) HidePanel(); };
    }

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ClassStyle |= 0x00020000; // CS_DROPSHADOW
            cp.ExStyle |= 0x00000080;    // WS_EX_TOOLWINDOW: no aparece en Alt+Tab
            return cp;
        }
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        int round = 2; // DWMWCP_ROUND (esquinas redondeadas de Windows 11)
        Win32.DwmSetWindowAttribute(Handle, 33, ref round, sizeof(int));
    }

    float DpiScale => DeviceDpi / 96f;

    public void SetDevices(IReadOnlyList<DeviceState> devices, DateTime lastPoll)
    {
        _devices = devices;
        _lastPoll = lastPoll;
        if (Visible)
        {
            Height = ComputeHeight();
            Reposition();
            Invalidate();
        }
    }

    public void Toggle()
    {
        if (Visible)
        {
            HidePanel();
            return;
        }
        // El clic en el icono desactiva primero la ventana; no la volvemos a abrir en ese mismo clic.
        if ((DateTime.Now - _hiddenAt).TotalMilliseconds < 300) return;

        _dark = IsDarkTheme();
        BackColor = _dark ? Color.FromArgb(0x20, 0x20, 0x20) : Color.FromArgb(0xF9, 0xFA, 0xFB);
        Width = (int)(320 * DpiScale);
        Height = ComputeHeight();
        Reposition();
        Show();
        Activate();
        Invalidate();
    }

    void HidePanel()
    {
        if (!Visible) return;
        Hide();
        _hiddenAt = DateTime.Now;
    }

    int ComputeHeight()
    {
        int rows = Math.Max(1, _devices.Count);
        return (int)((52 + rows * 62 + 34) * DpiScale);
    }

    void Reposition()
    {
        var area = Screen.FromPoint(Cursor.Position).WorkingArea;
        int margin = (int)(12 * DpiScale);
        Location = new Point(area.Right - Width - margin, area.Bottom - Height - margin);
    }

    static bool IsDarkTheme()
    {
        using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
        return key?.GetValue("AppsUseLightTheme") is int light && light == 0;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
        float s = DpiScale;

        Color fg = _dark ? Color.White : Color.FromArgb(0x11, 0x18, 0x27);
        Color sub = _dark ? Color.FromArgb(0x9C, 0xA3, 0xAF) : Color.FromArgb(0x6B, 0x72, 0x80);
        Color track = _dark ? Color.FromArgb(0x3F, 0x3F, 0x46) : Color.FromArgb(0xE5, 0xE7, 0xEB);
        Color accent = _dark ? Color.FromArgb(0x60, 0xA5, 0xFA) : IconRenderer.Blue;

        float pad = 16 * s;
        float width = Width - 2 * pad;
        using var fgBrush = new SolidBrush(fg);
        using var subBrush = new SolidBrush(sub);
        using var accentBrush = new SolidBrush(accent);

        float titleX = pad;
        if (_mark is not null)
        {
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            float markH = 15 * s;
            float markW = markH * _mark.Width / _mark.Height;
            g.DrawImage(_mark, pad, 18 * s, markW, markH);
            titleX += markW + 8 * s;
        }
        g.DrawString("IvaroVolt", _titleFont, fgBrush, titleX, 14 * s);
        const string refresh = "Actualizar";
        var refreshSize = g.MeasureString(refresh, _textFont);
        _refreshRect = new RectangleF(Width - pad - refreshSize.Width, 16 * s, refreshSize.Width, refreshSize.Height);
        g.DrawString(refresh, _textFont, accentBrush, _refreshRect.Location);
        const string settings = "Ajustes";
        var settingsSize = g.MeasureString(settings, _textFont);
        _settingsRect = new RectangleF(_refreshRect.X - 14 * s - settingsSize.Width, 16 * s, settingsSize.Width, settingsSize.Height);
        g.DrawString(settings, _textFont, accentBrush, _settingsRect.Location);

        float y = 52 * s;
        if (_devices.Count == 0)
        {
            g.DrawString("No se detectó ningún dispositivo compatible.", _textFont, fgBrush, pad, y + 6 * s);
            g.DrawString("Conecta el receptor o enciende el dispositivo.", _textFont, subBrush, pad, y + 26 * s);
        }

        foreach (var d in _devices)
        {
            // Glifo del tipo de dispositivo a la izquierda, en el color del nivel.
            var levelColor = IconRenderer.LevelColor(d.Percent, d.Charge, d.Link);
            float glyph = 26 * s;
            IconRenderer.DrawGlyph(g, d.Kind, new RectangleF(pad, y + 6 * s, glyph, glyph * 0.8f), levelColor, 2f * s);
            var badge = IconRenderer.BadgeFor(d.Charge, d.Link);
            if (badge != IconRenderer.StatusBadge.None)
                IconRenderer.DrawStatusBadge(g, badge, new RectangleF(pad + glyph * 0.62f, y + 22 * s, glyph * 0.5f, glyph * 0.55f),
                    badge == IconRenderer.StatusBadge.Charging ? levelColor : sub, 1.6f * s);
            float textX = pad + glyph + 12 * s;
            float textW = width - glyph - 12 * s;

            g.DrawString(d.Name, _nameFont, fgBrush, new RectangleF(textX, y, textW, 22 * s));
            g.DrawString(Texts.Status(d), _textFont, subBrush, new RectangleF(textX, y + 20 * s, textW, 20 * s));

            var bar = new RectangleF(textX, y + 42 * s, textW, 6 * s);
            using (var trackBrush = new SolidBrush(track))
            using (var trackPath = IconRenderer.RoundedRect(bar, 3 * s))
                g.FillPath(trackBrush, trackPath);

            if (d.Percent is int p && p > 0)
            {
                var fill = bar with { Width = Math.Max(bar.Height, bar.Width * p / 100f) };
                using var fillBrush = new SolidBrush(IconRenderer.LevelColor(p, d.Charge, d.Link));
                using var fillPath = IconRenderer.RoundedRect(fill, 3 * s);
                g.FillPath(fillBrush, fillPath);
            }
            y += 62 * s;
        }

        string footer = _lastPoll == default ? "Consultando…" : $"Última consulta: {_lastPoll:HH:mm:ss}";
        g.DrawString(footer, _textFont, subBrush, pad, Height - 28 * s);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        Cursor = _refreshRect.Contains(e.Location) || _settingsRect.Contains(e.Location) ? Cursors.Hand : Cursors.Default;
    }

    protected override void OnMouseClick(MouseEventArgs e)
    {
        base.OnMouseClick(e);
        if (_refreshRect.Contains(e.Location)) RefreshRequested?.Invoke();
        if (_settingsRect.Contains(e.Location))
        {
            HidePanel();
            SettingsRequested?.Invoke();
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _titleFont.Dispose();
            _nameFont.Dispose();
            _textFont.Dispose();
            _mark?.Dispose();
        }
        base.Dispose(disposing);
    }
}
