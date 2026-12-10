<#
 Gera o icone do Spot (src\Spot.App\Assets): Spot.ico (16-256 px) e os PNGs do MSIX. Os arquivos gerados ficam no repositorio;
 rode de novo so se mudar o desenho.
#>
$ErrorActionPreference = "Stop"
Add-Type -AssemblyName System.Drawing
$out = Join-Path (Split-Path $PSScriptRoot -Parent) "src\Spot.App\Assets"
New-Item -ItemType Directory -Force $out | Out-Null

function New-Spot([int]$px) {
    $S = 1024                                     # desenha grande e reduz (melhor serrilhado nos tamanhos pequenos)
    $bmp = New-Object System.Drawing.Bitmap $S, $S
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = "AntiAlias"; $g.PixelOffsetMode = "HighQuality"; $g.Clear([System.Drawing.Color]::Transparent)

    # fundo: quadrado arredondado com degrade azul -> violeta
    $r = $S * 0.22; $m = $S * 0.04; $w = $S - 2 * $m
    $path = New-Object System.Drawing.Drawing2D.GraphicsPath
    $path.AddArc($m, $m, $r * 2, $r * 2, 180, 90); $path.AddArc($m + $w - $r * 2, $m, $r * 2, $r * 2, 270, 90)
    $path.AddArc($m + $w - $r * 2, $m + $w - $r * 2, $r * 2, $r * 2, 0, 90); $path.AddArc($m, $m + $w - $r * 2, $r * 2, $r * 2, 90, 90)
    $path.CloseFigure()
    $grad = New-Object System.Drawing.Drawing2D.LinearGradientBrush ([System.Drawing.PointF]::new(0, 0)), ([System.Drawing.PointF]::new($S, $S)), ([System.Drawing.Color]::FromArgb(255, 0, 120, 212)), ([System.Drawing.Color]::FromArgb(255, 108, 76, 226))
    $g.FillPath($grad, $path)

    # lupa branca: aro + cabo
    $white = [System.Drawing.Color]::White
    $pen = New-Object System.Drawing.Pen $white, ($S * 0.075); $pen.StartCap = "Round"; $pen.EndCap = "Round"
    $cx = $S * 0.45; $cy = $S * 0.45; $rad = $S * 0.215
    $g.DrawEllipse($pen, $cx - $rad, $cy - $rad, 2 * $rad, 2 * $rad)
    $k = [math]::Sqrt(0.5)
    $g.DrawLine($pen, $cx + $rad * $k * 1.12, $cy + $rad * $k * 1.12, $S * 0.78, $S * 0.78)

    # brilho de quatro pontas no centro da lente
    $star = New-Object System.Drawing.Drawing2D.GraphicsPath
    $a = $S * 0.105; $b = $S * 0.026
    $pts = @(
        [System.Drawing.PointF]::new($cx, $cy - $a), [System.Drawing.PointF]::new($cx + $b, $cy - $b),
        [System.Drawing.PointF]::new($cx + $a, $cy), [System.Drawing.PointF]::new($cx + $b, $cy + $b),
        [System.Drawing.PointF]::new($cx, $cy + $a), [System.Drawing.PointF]::new($cx - $b, $cy + $b),
        [System.Drawing.PointF]::new($cx - $a, $cy), [System.Drawing.PointF]::new($cx - $b, $cy - $b))
    $star.AddPolygon($pts)
    $g.FillPath([System.Drawing.Brushes]::White, $star)
    $g.Dispose()

    $res = New-Object System.Drawing.Bitmap $px, $px
    $g2 = [System.Drawing.Graphics]::FromImage($res)
    $g2.InterpolationMode = "HighQualityBicubic"; $g2.SmoothingMode = "HighQuality"; $g2.PixelOffsetMode = "HighQuality"
    $g2.DrawImage($bmp, 0, 0, $px, $px); $g2.Dispose(); $bmp.Dispose()
    return $res
}

function Get-PngBytes($bmp) { $ms = New-Object System.IO.MemoryStream; $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png); return ,$ms.ToArray() }

# PNGs do MSIX
foreach ($a in @(@("StoreLogo", 50), @("Square44x44Logo", 44), @("Square150x150Logo", 150))) {
    $b = New-Spot $a[1]; $b.Save((Join-Path $out "$($a[0]).png"), [System.Drawing.Imaging.ImageFormat]::Png); $b.Dispose()
}

# ICO com entradas PNG
$sizes = 16, 24, 32, 48, 64, 128, 256
$imgs = New-Object System.Collections.Generic.List[byte[]]
foreach ($s in $sizes) { $b = New-Spot $s; $imgs.Add((Get-PngBytes $b)); $b.Dispose() }
$ms = New-Object System.IO.MemoryStream; $bw = New-Object System.IO.BinaryWriter $ms
$bw.Write([uint16]0); $bw.Write([uint16]1); $bw.Write([uint16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $s = $sizes[$i]; $d = if ($s -ge 256) { 0 } else { $s }
    $bw.Write([byte]$d); $bw.Write([byte]$d); $bw.Write([byte]0); $bw.Write([byte]0)
    $bw.Write([uint16]1); $bw.Write([uint16]32); $bw.Write([uint32]$imgs[$i].Length); $bw.Write([uint32]$offset)
    $offset += $imgs[$i].Length
}
foreach ($b in $imgs) { $bw.Write($b) }
[IO.File]::WriteAllBytes((Join-Path $out "Spot.ico"), $ms.ToArray())
Write-Host "Icones gerados em $out"
