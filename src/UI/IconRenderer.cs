using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using IvaroVolt.Devices;
using IvaroVolt.Native;
using Microsoft.Win32;

namespace IvaroVolt.UI;

public enum IconStyle
{
    /// <summary>Apilado: silueta del dispositivo arriba (color del nivel) y porcentaje debajo. Por defecto.</summary>
    Minimal,
    /// <summary>Cuadrado de color con el porcentaje.</summary>
    Classic,
    /// <summary>Solo el porcentaje, lo más grande posible, en el color del nivel. El más legible a 16 px.</summary>
    BigNumber,
}

/// <summary>Iconos de bandeja y glifos de dispositivo. El llamador libera el HICON con <see cref="Free"/>.</summary>
public static class IconRenderer
{
    public static readonly Color Green = Color.FromArgb(0x16, 0xA3, 0x4A);
    public static readonly Color Amber = Color.FromArgb(0xD9, 0x77, 0x06);
    public static readonly Color Red = Color.FromArgb(0xDC, 0x26, 0x26);
    public static readonly Color Blue = Color.FromArgb(0x25, 0x63, 0xEB);
    public static readonly Color Gray = Color.FromArgb(0x6B, 0x72, 0x80);

    public static Color LevelColor(int? percent, ChargeState charge, LinkState link)
    {
        if (link != LinkState.Online || percent is null) return Gray;
        if (charge is ChargeState.Charging or ChargeState.Full) return Blue;
        return percent <= 20 ? Red : percent <= 50 ? Amber : Green;
    }

    /// <summary>Colores más vivos para leerse bien sobre la barra de tareas oscura.</summary>
    static Color LevelColorOnTaskbar(int? percent, ChargeState charge, LinkState link, bool dark)
    {
        if (!dark) return LevelColor(percent, charge, link);
        if (link != LinkState.Online || percent is null) return Color.FromArgb(0x9C, 0xA3, 0xAF);
        if (charge is ChargeState.Charging or ChargeState.Full) return Color.FromArgb(0x60, 0xA5, 0xFA);
        return percent <= 20 ? Color.FromArgb(0xF8, 0x71, 0x71)
            : percent <= 50 ? Color.FromArgb(0xFB, 0xBF, 0x24)
            : Color.FromArgb(0x4A, 0xDE, 0x80);
    }

    /// <summary>True si la barra de tareas usa el tema oscuro (lo habitual en Windows 11).</summary>
    public static bool TaskbarIsDark()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("SystemUsesLightTheme") is not int light || light == 0;
        }
        catch
        {
            return true;
        }
    }

    public static (Icon Icon, IntPtr Handle) Render(int? percent, ChargeState charge, LinkState link, DeviceKind kind,
        IconStyle style, bool darkTaskbar, int size)
    {
        size = Math.Max(16, size);
        // Se dibuja a 8× y se reduce promediando: bordes suaves y nítidos, y los huecos de las siluetas quedan limpios.
        using var big = new Bitmap(size * Supersample, size * Supersample, PixelFormat.Format32bppPArgb);
        using (var g = Graphics.FromImage(big))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAlias;
            g.Clear(Color.Transparent);
            g.ScaleTransform(Supersample, Supersample);

            switch (style)
            {
                case IconStyle.Classic: DrawClassic(g, percent, charge, link, size); break;
                case IconStyle.BigNumber: DrawBigNumber(g, percent, charge, link, darkTaskbar, size); break;
                default: DrawStacked(g, percent, charge, link, kind, darkTaskbar, size); break;
            }
        }

        using var bitmap = Downsample(big, size);
        IntPtr handle = bitmap.GetHicon();
        return (Icon.FromHandle(handle), handle);
    }

    const int Supersample = 8;

    /// <summary>Promedia bloques de <see cref="Supersample"/>² píxeles (alfa premultiplicado) y devuelve un ARGB normal.</summary>
    static Bitmap Downsample(Bitmap big, int size)
    {
        const int n = Supersample;
        var src = big.LockBits(new Rectangle(0, 0, big.Width, big.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppPArgb);
        var data = new byte[src.Stride * big.Height];
        Marshal.Copy(src.Scan0, data, 0, data.Length);
        int stride = src.Stride;
        big.UnlockBits(src);

        var result = new Bitmap(size, size, PixelFormat.Format32bppArgb);
        var dst = result.LockBits(new Rectangle(0, 0, size, size), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
        var output = new byte[dst.Stride * size];
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
        {
            int b = 0, gr = 0, r = 0, a = 0;
            for (int j = 0; j < n; j++)
            {
                int o = (y * n + j) * stride + x * n * 4;
                for (int i = 0; i < n; i++, o += 4)
                {
                    b += data[o]; gr += data[o + 1]; r += data[o + 2]; a += data[o + 3];
                }
            }
            int d = y * dst.Stride + x * 4;
            if (a == 0) continue;
            // De premultiplicado a recto: color = suma / alfa total.
            output[d] = (byte)Math.Min(255, b * 255 / a);
            output[d + 1] = (byte)Math.Min(255, gr * 255 / a);
            output[d + 2] = (byte)Math.Min(255, r * 255 / a);
            output[d + 3] = (byte)(a / (n * n));
        }
        Marshal.Copy(output, 0, dst.Scan0, output.Length);
        result.UnlockBits(dst);
        return result;
    }

    /// <summary>Marca pequeña junto al dibujo del dispositivo.</summary>
    public enum StatusBadge { None, Charging, Asleep }

    public static StatusBadge BadgeFor(ChargeState charge, LinkState link) =>
        link == LinkState.Asleep ? StatusBadge.Asleep
        : link == LinkState.Online && charge is ChargeState.Charging or ChargeState.Full ? StatusBadge.Charging
        : StatusBadge.None;

    static void DrawClassic(Graphics g, int? percent, ChargeState charge, LinkState link, int size)
    {
        using (var path = RoundedRect(new RectangleF(0, 0, size, size), size / 4.5f))
        using (var brush = new SolidBrush(LevelColor(percent, charge, link)))
            g.FillPath(brush, path);

        var badge = BadgeFor(charge, link);
        using var white = new SolidBrush(Color.White);
        float inset = size * 0.12f;
        var numberBox = badge == StatusBadge.None
            ? new RectangleF(inset * 0.6f, inset, size - inset * 1.2f, size - inset * 2)
            : new RectangleF(inset * 0.6f, size * 0.40f, size - inset * 1.2f, size * 0.50f); // con marca, el número baja
        DrawFitted(g, percent?.ToString() ?? "–", white, numberBox);
        if (badge != StatusBadge.None)
            DrawStatusBadge(g, badge, new RectangleF(size * 0.34f, size * 0.06f, size * 0.32f, size * 0.30f), Color.White,
                Math.Max(1f, size * 0.07f));
    }

    /// <summary>
    /// Apilado: silueta del dispositivo arriba, en el color del nivel de batería, y el número debajo en el color del texto
    /// de la barra. Sin márgenes y con la división en un píxel entero, para aprovechar todo el icono.
    /// </summary>
    static void DrawStacked(Graphics g, int? percent, ChargeState charge, LinkState link, DeviceKind kind, bool dark, int size)
    {
        bool online = link == LinkState.Online && percent is not null;
        Color foreground = dark ? Color.White : Color.FromArgb(0x1A, 0x1A, 0x1A);
        Color dim = Color.FromArgb(150, foreground);
        Color level = LevelColorOnTaskbar(percent, charge, link, dark);
        var badge = BadgeFor(charge, link);

        int numberH = (int)Math.Round(size * 0.5f);
        int gap = Math.Max(1, (int)Math.Round(size * 0.05f));
        int glyphH = size - numberH - gap;
        int badgeW = badge == StatusBadge.None ? 0 : (int)Math.Round(size * 0.3f);

        FillGlyph(g, kind, new RectangleF(0, 0, size - badgeW, glyphH), level);
        if (badge != StatusBadge.None)
            DrawStatusBadge(g, badge, new RectangleF(size - badgeW, 0, badgeW, glyphH),
                badge == StatusBadge.Charging ? level : dim, Math.Max(1.1f, size * 0.08f));

        using var brush = new SolidBrush(online ? foreground : dim);
        DrawFitted(g, percent?.ToString() ?? "–", brush, new RectangleF(0, size - numberH, size, numberH), stretch: true);
    }

    /// <summary>Silueta rellena (con huecos) del tipo de dispositivo; se ensancha hasta un 30 % para aprovechar el ancho.</summary>
    public static void FillGlyph(Graphics g, DeviceKind kind, RectangleF box, Color color)
    {
        var (aspect, add, cut) = Silhouette(kind);
        float sy = Math.Min(box.Height, box.Width / aspect);
        float sx = Math.Min(box.Width / aspect, sy * 1.3f);
        float w = sx * aspect;
        using var matrix = new Matrix();
        matrix.Translate(box.X + (box.Width - w) / 2, box.Y + (box.Height - sy) / 2);
        matrix.Scale(sx, sy);
        using var region = new Region(RectangleF.Empty);
        foreach (var p in add) { p.Transform(matrix); region.Union(p); p.Dispose(); }
        foreach (var p in cut) { p.Transform(matrix); region.Exclude(p); p.Dispose(); }
        using var brush = new SolidBrush(color);
        g.FillRegion(brush, region);
    }

    static GraphicsPath Ellipse(float x, float y, float w, float h) { var p = new GraphicsPath(); p.AddEllipse(x, y, w, h); return p; }
    static GraphicsPath Box(float x, float y, float w, float h) { var p = new GraphicsPath(); p.AddRectangle(new RectangleF(x, y, w, h)); return p; }

    /// <summary>Formas en unidades de alto 1: proporción ancho/alto, partes que suman y huecos.</summary>
    static (float Aspect, List<GraphicsPath> Add, List<GraphicsPath> Cut) Silhouette(DeviceKind kind) => kind switch
    {
        // Cápsula con la ranura entre los dos botones y la línea que los separa del cuerpo.
        DeviceKind.Mouse => (0.62f, [RoundedRect(new RectangleF(0, 0, 0.62f, 1), 0.31f)],
            [Box(0.265f, -0.05f, 0.09f, 0.44f), Box(0, 0.36f, 0.62f, 0.07f)]),
        // Diadema gruesa y dos almohadillas.
        DeviceKind.Headset => (1.2f, [HeadBand(), RoundedRect(new RectangleF(0, 0.46f, 0.36f, 0.54f), 0.13f),
            RoundedRect(new RectangleF(0.84f, 0.46f, 0.36f, 0.54f), 0.13f)], []),
        // Bloque con tres teclas y la barra espaciadora.
        DeviceKind.Keyboard => (1.6f, [RoundedRect(new RectangleF(0, 0.05f, 1.6f, 0.9f), 0.18f)],
            [Box(0.2f, 0.26f, 0.26f, 0.2f), Box(0.67f, 0.26f, 0.26f, 0.2f), Box(1.14f, 0.26f, 0.26f, 0.2f), Box(0.42f, 0.6f, 0.76f, 0.15f)]),
        // Cuerpo con dos empuñaduras, cruceta y dos botones.
        DeviceKind.Controller => (1.6f, [RoundedRect(new RectangleF(0.12f, 0.06f, 1.36f, 0.6f), 0.3f),
                Ellipse(0, 0.22f, 0.62f, 0.78f), Ellipse(0.98f, 0.22f, 0.62f, 0.78f)],
            [Box(0.26f, 0.33f, 0.3f, 0.1f), Box(0.36f, 0.23f, 0.1f, 0.3f), Ellipse(1.1f, 0.22f, 0.14f, 0.14f), Ellipse(1.1f, 0.42f, 0.14f, 0.14f)]),
        // Otros: pila con su borne.
        _ => (1.6f, [RoundedRect(new RectangleF(0, 0.12f, 1.42f, 0.76f), 0.16f), Box(1.42f, 0.34f, 0.18f, 0.32f)],
            [Box(0.14f, 0.26f, 1.14f, 0.48f)]),
    };

    static GraphicsPath HeadBand()
    {
        const float t = 0.16f;
        var p = new GraphicsPath();
        p.AddArc(0.08f, 0, 1.04f, 1.04f, 180, 180);
        p.AddLine(1.12f, 0.52f, 1.12f - t, 0.52f);
        p.AddArc(0.08f + t, t, 1.04f - 2 * t, 1.04f - 2 * t, 0, -180);
        p.CloseFigure();
        return p;
    }

    static void DrawBigNumber(Graphics g, int? percent, ChargeState charge, LinkState link, bool dark, int size)
    {
        Color foreground = dark ? Color.White : Color.FromArgb(0x1A, 0x1A, 0x1A);
        bool online = link == LinkState.Online && percent is not null;
        Color level = LevelColorOnTaskbar(percent, charge, link, dark);
        // Verde/ámbar/rojo/azul como el dibujo del estilo minimalista; gris si no responde.
        Color color = online ? level : Color.FromArgb(150, foreground);
        using var brush = new SolidBrush(color);
        DrawFitted(g, percent?.ToString() ?? "–", brush, new RectangleF(0, size * 0.06f, size, size * 0.88f));

        var badge = BadgeFor(charge, link);
        if (badge == StatusBadge.Charging)
        {
            // Rayo pequeño arriba a la derecha, con un contorno del color del fondo para que se separe del número.
            var box = new RectangleF(size * 0.62f, 0, size * 0.38f, size * 0.46f);
            DrawStatusBadge(g, badge, box, foreground, 1);
        }
    }

    // Dígitos estrechos (Bahnschrift Condensed, incluida en Windows 10/11): caben más altos en el mismo ancho.
    static readonly FontFamily NumberFont = LoadNumberFont();

    static FontFamily LoadNumberFont()
    {
        foreach (var name in new[] { "Bahnschrift SemiBold Condensed", "Bahnschrift Condensed", "Segoe UI" })
        {
            try { return new FontFamily(name); }
            catch (ArgumentException) { }
        }
        return FontFamily.GenericSansSerif;
    }

    /// <summary>Dibuja el texto como trazado, escalado para ocupar todo el recuadro (sin márgenes de la fuente).</summary>
    /// <param name="stretch">Ensancha los dígitos (hasta 1,7×) para llenar el ancho del recuadro.</param>
    static void DrawFitted(Graphics g, string text, Brush brush, RectangleF box, bool stretch = false)
    {
        // Winding: con el relleno alterno, los trazos que se cruzan (el «4» de Bahnschrift) dejaban un hueco.
        using var path = new GraphicsPath(FillMode.Winding);
        var style = NumberFont.Name.StartsWith("Bahnschrift", StringComparison.Ordinal) ? FontStyle.Regular : FontStyle.Bold;
        path.AddString(text, NumberFont, (int)style, 100f, PointF.Empty, StringFormat.GenericTypographic);
        var bounds = path.GetBounds();
        if (bounds.Width <= 0 || bounds.Height <= 0) return;
        // Un guion (sin dato) no debe estirarse a todo el ancho.
        if (text == "–")
        {
            box = RectangleF.Inflate(box, -box.Width * 0.22f, 0);
            stretch = false;
        }

        float sy = box.Height / bounds.Height, sx = box.Width / bounds.Width;
        if (stretch) sx = Math.Min(sx, sy * 1.7f);
        else sx = sy = Math.Min(sx, sy);
        float w = bounds.Width * sx, h = bounds.Height * sy;
        using var matrix = new Matrix();
        matrix.Translate(box.X + (box.Width - w) / 2, box.Y + (box.Height - h) / 2);
        matrix.Scale(sx, sy);
        matrix.Translate(-bounds.X, -bounds.Y);
        path.Transform(matrix);
        g.FillPath(brush, path);
    }

    /// <summary>Rayo (cargando) o «z» (en reposo), centrado en <paramref name="box"/>.</summary>
    public static void DrawStatusBadge(Graphics g, StatusBadge badge, RectangleF box, Color color, float stroke)
    {
        switch (badge)
        {
            case StatusBadge.Charging:
            {
                // Rayo relleno, proporción ~0.62:1.
                float h = box.Height;
                float w = Math.Min(box.Width, h * 0.62f);
                float x = box.X + (box.Width - w) / 2;
                float y = box.Y;
                PointF P(float px, float py) => new(x + px * w, y + py * h);
                using var path = new GraphicsPath();
                path.AddPolygon([P(0.62f, 0f), P(0.05f, 0.58f), P(0.45f, 0.58f), P(0.32f, 1f), P(0.95f, 0.38f), P(0.55f, 0.38f)]);
                using var brush = new SolidBrush(color);
                g.FillPath(brush, path);
                break;
            }
            case StatusBadge.Asleep:
            {
                // «z» trazada a mano: se lee mejor que una letra a 16 px.
                float side = Math.Min(box.Width, box.Height) * 0.72f;
                float x = box.X + (box.Width - side) / 2;
                float y = box.Y + (box.Height - side) / 2 + side * 0.12f;
                using var pen = new Pen(color, stroke) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
                g.DrawLines(pen, [new PointF(x, y), new PointF(x + side, y), new PointF(x, y + side), new PointF(x + side, y + side)]);
                break;
            }
        }
    }

    /// <summary>Dibujo lineal y minimalista del tipo de dispositivo, centrado en <paramref name="box"/>.</summary>
    public static void DrawGlyph(Graphics g, DeviceKind kind, RectangleF box, Color color, float stroke)
    {
        using var pen = new Pen(color, stroke) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
        using var brush = new SolidBrush(color);
        float h = box.Height - stroke;
        float cx = box.X + box.Width / 2;
        float top = box.Y + stroke / 2;

        switch (kind)
        {
            case DeviceKind.Mouse:
            {
                // Cápsula vertical con la línea que separa los botones.
                float w = h * 0.64f;
                var body = new RectangleF(cx - w / 2, top, w, h);
                using (var path = RoundedRect(body, w / 2)) g.DrawPath(pen, path);
                g.DrawLine(pen, cx, top + stroke * 0.4f, cx, top + h * 0.36f);
                break;
            }
            case DeviceKind.Headset:
            {
                // Diadema (medio arco) y dos almohadillas rellenas.
                float w = h * 1.2f;
                float left = cx - w / 2;
                float cupW = w * 0.32f;
                float cupH = h * 0.56f;
                float cupTop = top + h - cupH;
                // El arco termina justo en el centro superior de cada almohadilla.
                var arc = new RectangleF(left + cupW / 2, top, w - cupW, (cupTop - top) * 2 + stroke * 0.6f);
                g.DrawArc(pen, arc, 180, 180);
                using (var l = RoundedRect(new RectangleF(left, cupTop, cupW, cupH), cupW * 0.4f)) g.FillPath(brush, l);
                using (var r = RoundedRect(new RectangleF(left + w - cupW, cupTop, cupW, cupH), cupW * 0.4f)) g.FillPath(brush, r);
                break;
            }
            case DeviceKind.Keyboard:
            {
                // Rectángulo con una fila de teclas y la barra espaciadora.
                float w = Math.Min(box.Width - stroke, h * 1.5f);
                float kh = h * 0.78f;
                var body = new RectangleF(cx - w / 2, top + (h - kh) / 2, w, kh);
                using (var path = RoundedRect(body, kh * 0.2f)) g.DrawPath(pen, path);
                float dot = Math.Max(stroke * 0.9f, 1f);
                float rowY = body.Y + kh * 0.36f;
                for (int i = 0; i < 3; i++)
                {
                    float x = body.X + w * (0.28f + 0.22f * i);
                    g.FillEllipse(brush, x - dot / 2, rowY - dot / 2, dot, dot);
                }
                g.DrawLine(pen, body.X + w * 0.32f, body.Y + kh * 0.7f, body.X + w * 0.68f, body.Y + kh * 0.7f);
                break;
            }
            case DeviceKind.Controller:
            {
                // Mando: cuerpo redondeado con cruceta y botón.
                float w = Math.Min(box.Width - stroke, h * 1.55f);
                float ch = h * 0.8f;
                var body = new RectangleF(cx - w / 2, top + (h - ch) / 2, w, ch);
                using (var path = RoundedRect(body, ch * 0.45f)) g.DrawPath(pen, path);
                float my = body.Y + ch / 2;
                float lx = body.X + w * 0.3f;
                float arm = ch * 0.2f;
                g.DrawLine(pen, lx - arm, my, lx + arm, my);
                g.DrawLine(pen, lx, my - arm, lx, my + arm);
                float dot = Math.Max(stroke * 1.2f, 1.2f);
                g.FillEllipse(brush, body.X + w * 0.7f - dot / 2, my - dot / 2, dot, dot);
                break;
            }
            default:
            {
                // Genérico: batería.
                float w = Math.Min(box.Width - stroke * 2, h * 1.5f);
                float bh = h * 0.7f;
                var body = new RectangleF(cx - w / 2 - stroke / 2, top + (h - bh) / 2, w, bh);
                using (var path = RoundedRect(body, bh * 0.22f)) g.DrawPath(pen, path);
                g.FillRectangle(brush, body.Right + stroke * 0.3f, body.Y + bh * 0.3f, stroke * 1.1f, bh * 0.4f);
                break;
            }
        }
    }

    public static void Free(IntPtr handle)
    {
        if (handle != IntPtr.Zero) Win32.DestroyIcon(handle);
    }

    public static GraphicsPath RoundedRect(RectangleF r, float radius)
    {
        radius = Math.Max(0.01f, Math.Min(radius, Math.Min(r.Width, r.Height) / 2));
        float d = radius * 2;
        var path = new GraphicsPath();
        path.AddArc(r.X, r.Y, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }
}
