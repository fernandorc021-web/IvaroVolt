# Genera assets\ivarovolt.ico y assets\ivaro-mark.png a partir del logo de la marca (assets\ivaro-logo.png).
# Uso: powershell -NoProfile -ExecutionPolicy Bypass -File tools\make-icon.ps1 [-Preview ruta.png] [-Variant 1|2]
param([string]$Preview, [int]$Variant = 1)
Add-Type -AssemblyName System.Drawing
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$assets = Join-Path $root 'assets'

# ---------- máscara de la marca (las dos barras) a partir del logo ----------
$logo = [System.Drawing.Bitmap]::FromFile((Join-Path $assets 'ivaro-logo.png'))
$crop = [System.Drawing.Rectangle]::new(36, 30, 290, 192)   # región de las barras (sin el texto IVARO)
$src = $logo.Clone($crop, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
$logo.Dispose()
$mw = $src.Width; $mh = $src.Height

function Get-Bytes($bmp) {
    $r = [System.Drawing.Rectangle]::new(0, 0, $bmp.Width, $bmp.Height)
    $d = $bmp.LockBits($r, 'ReadOnly', [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $bytes = New-Object byte[] ($d.Stride * $bmp.Height)
    [Runtime.InteropServices.Marshal]::Copy($d.Scan0, $bytes, 0, $bytes.Length)
    $bmp.UnlockBits($d)
    return , $bytes
}
function Set-Bytes($bmp, [byte[]]$bytes) {
    $r = [System.Drawing.Rectangle]::new(0, 0, $bmp.Width, $bmp.Height)
    $d = $bmp.LockBits($r, 'WriteOnly', [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    [Runtime.InteropServices.Marshal]::Copy($bytes, 0, $d.Scan0, $bytes.Length)
    $bmp.UnlockBits($d)
}

# alfa = cuánto de oscuro tiene cada píxel (fondo blanco → transparente)
$sb = Get-Bytes $src
$alpha = New-Object byte[] ($mw * $mh)
for ($i = 0; $i -lt $alpha.Length; $i++) {
    $o = $i * 4
    $lum = (0.114 * $sb[$o] + 0.587 * $sb[$o + 1] + 0.299 * $sb[$o + 2]) * ($sb[$o + 3] / 255.0) + 255 * (1 - $sb[$o + 3] / 255.0)
    $a = [Math]::Round((255 - $lum) * 1.08)
    $alpha[$i] = [byte][Math]::Max(0, [Math]::Min(255, $a))
}
$src.Dispose()

# Marca coloreada con degradado vertical
function New-Mark([System.Drawing.Color]$top, [System.Drawing.Color]$bottom) {
    $bmp = New-Object System.Drawing.Bitmap $mw, $mh, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $b = New-Object byte[] ($mw * $mh * 4)
    for ($y = 0; $y -lt $mh; $y++) {
        $t = $y / ($mh - 1)
        $r = [byte]($top.R + ($bottom.R - $top.R) * $t)
        $g = [byte]($top.G + ($bottom.G - $top.G) * $t)
        $bl = [byte]($top.B + ($bottom.B - $top.B) * $t)
        for ($x = 0; $x -lt $mw; $x++) {
            $i = $y * $mw + $x; $o = $i * 4
            $b[$o] = $bl; $b[$o + 1] = $g; $b[$o + 2] = $r; $b[$o + 3] = $alpha[$i]
        }
    }
    Set-Bytes $bmp $b
    return $bmp
}

function New-RoundedPath([float]$x, [float]$y, [float]$w, [float]$h, [float]$r) {
    $p = New-Object System.Drawing.Drawing2D.GraphicsPath
    $d = $r * 2
    $p.AddArc($x, $y, $d, $d, 180, 90)
    $p.AddArc($x + $w - $d, $y, $d, $d, 270, 90)
    $p.AddArc($x + $w - $d, $y + $h - $d, $d, $d, 0, 90)
    $p.AddArc($x, $y + $h - $d, $d, $d, 90, 90)
    $p.CloseFigure()
    return $p
}

$C = { param($hex) [System.Drawing.ColorTranslator]::FromHtml($hex) }
$green = New-Mark (& $C '#6EF59B') (& $C '#16A34A')
$white = New-Mark (& $C '#FFFFFF') (& $C '#DCE3DF')

function Draw-Mark($g, $mark, [float]$cx, [float]$cy, [float]$height) {
    $w = $height * $mw / $mh
    $g.DrawImage($mark, [System.Drawing.RectangleF]::new($cx - $w / 2, $cy - $height / 2, $w, $height))
}

function New-IconBitmap([int]$s, [int]$variant) {
    $bmp = New-Object System.Drawing.Bitmap $s, $s
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'
    $g.InterpolationMode = 'HighQualityBicubic'
    $g.PixelOffsetMode = 'HighQuality'
    $g.Clear([System.Drawing.Color]::Transparent)

    # Fondo: negro de la marca con un leve degradado
    $bg = New-RoundedPath 0 0 $s $s ($s * 0.22)
    $grad = New-Object System.Drawing.Drawing2D.LinearGradientBrush ([System.Drawing.PointF]::new(0, 0)), ([System.Drawing.PointF]::new($s, $s)), (& $C '#222A26'), (& $C '#0B0F0D')
    $g.FillPath($grad, $bg)

    if ($s -lt 32) {
        # Tamaños pequeños: solo la marca, grande y legible
        Draw-Mark $g $green ($s / 2) ($s / 2) ($s * 0.56)
    }
    else {
        # Batería horizontal; la marca hace de carga
        $bw = $s * 0.72; $bh = $s * 0.50
        $tipW = $s * 0.055
        $bx = ($s - $bw - $tipW) / 2; $by = ($s - $bh) / 2
        $stroke = [Math]::Max(1.5, $s * 0.05)
        $outline = if ($variant -eq 2) { & $C '#22C55E' } else { & $C '#E8EEEA' }
        $pen = New-Object System.Drawing.Pen $outline, $stroke
        $g.DrawPath($pen, (New-RoundedPath $bx $by $bw $bh ($s * 0.085)))
        $brush = New-Object System.Drawing.SolidBrush $outline
        $g.FillPath($brush, (New-RoundedPath ($bx + $bw + $stroke * 0.35) ($by + $bh * 0.31) $tipW ($bh * 0.38) ($s * 0.02)))

        $innerH = $bh - 2 * ($stroke + $s * 0.032)
        $mark = if ($variant -eq 2) { $white } else { $green }
        Draw-Mark $g $mark ($bx + $bw / 2) ($by + $bh / 2) $innerH
    }
    $g.Dispose()
    return $bmp
}

# ---------- vista previa (opcional): variantes 1 y 2 a varios tamaños ----------
if ($Preview) {
    $prevSizes = 256, 64, 48, 32, 24, 16
    $sheet = New-Object System.Drawing.Bitmap 900, 560
    $g = [System.Drawing.Graphics]::FromImage($sheet)
    $g.Clear((& $C '#F3F4F6'))
    $g.InterpolationMode = 'NearestNeighbor'
    foreach ($v in 1, 2) {
        $x = 10; $y = 10 + ($v - 1) * 275
        foreach ($s in $prevSizes) {
            $ic = New-IconBitmap $s $v
            $draw = if ($s -le 64) { $s * 2 } else { $s }
            $g.DrawImage($ic, $x, $y, $draw, $draw)
            $x += $draw + 14
            $ic.Dispose()
        }
    }
    $g.Dispose()
    $sheet.Save($Preview, [System.Drawing.Imaging.ImageFormat]::Png)
    $sheet.Dispose()
    "vista previa: $Preview"
    return
}

# ---------- .ico con entradas PNG ----------
$sizes = 16, 20, 24, 32, 40, 48, 64, 128, 256
$pngs = foreach ($s in $sizes) {
    $bmp = New-IconBitmap $s $Variant
    $ms = New-Object System.IO.MemoryStream
    $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    $bmp.Dispose()
    , $ms.ToArray()
}
$out = Join-Path $assets 'ivarovolt.ico'
$fs = [System.IO.File]::Create($out)
$w = New-Object System.IO.BinaryWriter $fs
$w.Write([UInt16]0); $w.Write([UInt16]1); $w.Write([UInt16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $s = $sizes[$i]; $len = $pngs[$i].Length
    $dim = if ($s -ge 256) { 0 } else { $s }
    $w.Write([byte]$dim); $w.Write([byte]$dim); $w.Write([byte]0); $w.Write([byte]0)
    $w.Write([UInt16]1); $w.Write([UInt16]32); $w.Write([UInt32]$len); $w.Write([UInt32]$offset)
    $offset += $len
}
foreach ($p in $pngs) { $w.Write($p) }
$w.Dispose()

# Marca suelta (verde, fondo transparente) para el panel de la app
$green.Save((Join-Path $assets 'ivaro-mark.png'), [System.Drawing.Imaging.ImageFormat]::Png)
"ok: $out"
