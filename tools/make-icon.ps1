# Draws src\app.ico from the MHSW.NET palette and writes a preview sheet.
# Run it only when the icon should change - the .ico itself is checked in.
param(
    [string]$IcoOut = "C:\Claude\mhcommander\src\app.ico",
    [string]$PreviewOut = "$env:TEMP\mhcommander-icon-preview.png"
)

Add-Type -AssemblyName System.Drawing
$ErrorActionPreference = 'Stop'

# MHSW.NET palette
$Dark   = [System.Drawing.Color]::FromArgb(255, 24, 26, 30)
$Paper  = [System.Drawing.Color]::FromArgb(255, 236, 240, 245)
$Accent = [System.Drawing.Color]::FromArgb(255, 52, 152, 219)
$Grey   = [System.Drawing.Color]::FromArgb(255, 126, 134, 146)
$Rows   = [System.Drawing.Color]::FromArgb(255, 150, 158, 170)
$Edge   = [System.Drawing.Color]::FromArgb(255, 44, 48, 56)

function New-RoundedPath([single]$x, [single]$y, [single]$w, [single]$h, [single]$r) {
    $p = New-Object System.Drawing.Drawing2D.GraphicsPath
    if ($r -lt 0.5) { $p.AddRectangle((New-Object System.Drawing.RectangleF $x, $y, $w, $h)); return $p }
    $d = $r * 2
    $p.AddArc($x, $y, $d, $d, 180, 90)
    $p.AddArc($x + $w - $d, $y, $d, $d, 270, 90)
    $p.AddArc($x + $w - $d, $y + $h - $d, $d, $d, 0, 90)
    $p.AddArc($x, $y + $h - $d, $d, $d, 90, 90)
    $p.CloseFigure()
    return $p
}

function New-IconBitmap([int]$s) {
    $bmp = New-Object System.Drawing.Bitmap $s, $s, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $g.Clear([System.Drawing.Color]::Transparent)

    # dark rounded plate
    $inset = [single]($s * 0.02)
    $plate = New-RoundedPath $inset $inset ([single]($s - 2 * $inset)) ([single]($s - 2 * $inset)) ([single]($s * 0.17))
    $b = New-Object System.Drawing.SolidBrush $Dark
    $g.FillPath($b, $plate)
    $b.Dispose()
    if ($s -ge 32) {
        $pen = New-Object System.Drawing.Pen $Edge, ([single]([Math]::Max(1, $s / 64)))
        $g.DrawPath($pen, $plate)
        $pen.Dispose()
    }
    $plate.Dispose()

    # two panels side by side
    $pad = [single]($s * 0.13)
    $gap = [single]($s * 0.07)
    $top = [single]($s * 0.21)
    $bot = [single]($s * 0.79)
    $ph = $bot - $top
    $pw = ($s - 2 * $pad - $gap) / 2
    $radius = [single]([Math]::Max(0, $s * 0.05))
    $headH = [single]([Math]::Max(1, $s * 0.16))

    for ($i = 0; $i -lt 2; $i++) {
        $x = $pad + $i * ($pw + $gap)
        $path = New-RoundedPath $x $top $pw $ph $radius
        $b = New-Object System.Drawing.SolidBrush $Paper
        $g.FillPath($b, $path)
        $b.Dispose()

        # header bar - the left panel is the active one, so it wears the accent
        $clip = $g.Save()
        $g.SetClip($path)
        $b = New-Object System.Drawing.SolidBrush $(if ($i -eq 0) { $Accent } else { $Grey })
        $g.FillRectangle($b, $x, $top, $pw, $headH)
        $b.Dispose()
        $g.Restore($clip)
        $path.Dispose()

        # file rows - only where they can still be told apart
        if ($s -ge 32) {
            $count = if ($s -ge 48) { 4 } else { 3 }
            $lineH = [single]([Math]::Max(1, $s * 0.055))
            $space = ($ph - $headH) / ($count + 1)
            $b = New-Object System.Drawing.SolidBrush $Rows
            for ($r = 0; $r -lt $count; $r++) {
                $ly = $top + $headH + $space * ($r + 0.6) - $lineH / 2
                $lx = $x + $pw * 0.15
                $lw = $pw * 0.70
                $g.FillRectangle($b, $lx, $ly, $lw, $lineH)
            }
            $b.Dispose()
        }
    }

    $g.Dispose()
    return $bmp
}

# ---- write a real multi-size .ico -------------------------------------------------
$sizes = 16, 24, 32, 48, 64, 128, 256
$bitmaps = @{}
$payloads = @()

foreach ($s in $sizes) {
    $bmp = New-IconBitmap $s
    $bitmaps[$s] = $bmp

    if ($s -eq 256) {
        # PNG payload - the shell reads it and the file stays small
        $ms = New-Object System.IO.MemoryStream
        $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
        $payloads += , @{ Size = $s; Data = $ms.ToArray() }
        $ms.Dispose()
        continue
    }

    # 32bpp DIB payload: BITMAPINFOHEADER + bottom-up BGRA + empty AND mask
    $rect = New-Object System.Drawing.Rectangle 0, 0, $s, $s
    $data = $bmp.LockBits($rect, [System.Drawing.Imaging.ImageLockMode]::ReadOnly, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $pixels = New-Object byte[] ($data.Stride * $s)
    [System.Runtime.InteropServices.Marshal]::Copy($data.Scan0, $pixels, 0, $pixels.Length)
    $bmp.UnlockBits($data)

    $maskStride = [int]([Math]::Floor(($s + 31) / 32) * 4)
    $ms = New-Object System.IO.MemoryStream
    $w = New-Object System.IO.BinaryWriter $ms
    $w.Write([int]40); $w.Write([int]$s); $w.Write([int]($s * 2))
    $w.Write([int16]1); $w.Write([int16]32); $w.Write([int]0)
    $w.Write([int]($s * $s * 4 + $maskStride * $s))
    $w.Write([int]0); $w.Write([int]0); $w.Write([int]0); $w.Write([int]0)
    for ($y = $s - 1; $y -ge 0; $y--) { $w.Write($pixels, $y * $data.Stride, $s * 4) }
    $zero = New-Object byte[] ($maskStride * $s)
    $w.Write($zero, 0, $zero.Length)
    $w.Flush()
    $payloads += , @{ Size = $s; Data = $ms.ToArray() }
    $w.Dispose(); $ms.Dispose()
}

$out = New-Object System.IO.MemoryStream
$w = New-Object System.IO.BinaryWriter $out
$w.Write([int16]0); $w.Write([int16]1); $w.Write([int16]$payloads.Count)
$offset = 6 + 16 * $payloads.Count
foreach ($p in $payloads) {
    $dim = if ($p.Size -ge 256) { 0 } else { $p.Size }
    $w.Write([byte]$dim); $w.Write([byte]$dim); $w.Write([byte]0); $w.Write([byte]0)
    $w.Write([int16]1); $w.Write([int16]32)
    $w.Write([int]$p.Data.Length); $w.Write([int]$offset)
    $offset += $p.Data.Length
}
foreach ($p in $payloads) { $w.Write($p.Data, 0, $p.Data.Length) }
$w.Flush()
[System.IO.File]::WriteAllBytes($IcoOut, $out.ToArray())
$w.Dispose(); $out.Dispose()

# ---- preview sheet ----------------------------------------------------------------
$pv = New-Object System.Drawing.Bitmap 560, 200
$g = [System.Drawing.Graphics]::FromImage($pv)
$g.Clear([System.Drawing.Color]::FromArgb(255, 240, 242, 245))
$x = 16
foreach ($s in 16, 24, 32, 48, 64, 128) {
    $g.DrawImage($bitmaps[$s], $x, 16, $s, $s)
    $x += $s + 16
}
$g.FillRectangle((New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(255, 24, 26, 30))), 0, 150, 560, 50)
$x = 16
foreach ($s in 16, 24, 32, 48) {
    $g.DrawImage($bitmaps[$s], $x, 160, $s, $s)
    $x += $s + 16
}
$g.Dispose()
$pv.Save($PreviewOut, [System.Drawing.Imaging.ImageFormat]::Png)
$pv.Dispose()
foreach ($b in $bitmaps.Values) { $b.Dispose() }

"$IcoOut ({0:N0} bytes), preview: $PreviewOut" -f (Get-Item $IcoOut).Length
