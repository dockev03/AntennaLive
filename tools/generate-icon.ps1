# Dessine l'icone d'AntennaLive (PER-13) d'apres docs/assets/icone-source.png.
# Usage : powershell -File tools/generate-icon.ps1 [-Preview apercu.png]
param([string]$Preview)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing

$background = [System.Drawing.ColorTranslator]::FromHtml('#070B11')
$wave = [System.Drawing.ColorTranslator]::FromHtml('#52E1BE')
# Hauteurs des six barres du modele, rapportees a la plus haute.
$ratios = 11, 23, 35, 18, 27.5, 11 | ForEach-Object { $_ / 35 }
# Taille = largeur d'une barre, ecart, hauteur de la plus haute (pixels entiers, pour rester net).
$layouts = [ordered]@{
    16 = 1, 1, 12;   20 = 2, 1, 14;   24 = 2, 1, 16
    32 = 3, 1, 22;   40 = 3, 2, 28;   48 = 4, 2, 34
    64 = 6, 2, 44;  128 = 12, 4, 90; 256 = 24, 9, 180
}

function Add-RoundedRectangle($graphics, $brush, [single]$x, [single]$y, [single]$width, [single]$height, [single]$radius) {
    $path = New-Object System.Drawing.Drawing2D.GraphicsPath
    $d = 2 * $radius
    $path.AddArc($x, $y, $d, $d, 180, 90)
    $path.AddArc($x + $width - $d, $y, $d, $d, 270, 90)
    $path.AddArc($x + $width - $d, $y + $height - $d, $d, $d, 0, 90)
    $path.AddArc($x, $y + $height - $d, $d, $d, 90, 90)
    $path.CloseFigure()
    $graphics.FillPath($brush, $path)
    $path.Dispose()
}

function New-IconBitmap([int]$size) {
    $bar, $gap, $tallest = $layouts[[object]$size]
    $bitmap = New-Object System.Drawing.Bitmap($size, $size, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $graphics = [System.Drawing.Graphics]::FromImage($bitmap)
    $graphics.SmoothingMode = 'AntiAlias'
    $graphics.PixelOffsetMode = 'Half'
    $back = New-Object System.Drawing.SolidBrush($background)
    $front = New-Object System.Drawing.SolidBrush($wave)
    Add-RoundedRectangle $graphics $back 0 0 $size $size ($size * 0.18)
    $x = [math]::Floor(($size - 6 * $bar - 5 * $gap) / 2)
    foreach ($ratio in $ratios) {
        # Meme parite que la plus haute : toutes les barres restent centrees au pixel pres.
        $height = $tallest - 2 * [math]::Round($tallest * (1 - $ratio) / 2)
        $y = ($size - $height) / 2
        if ($bar -lt 3) { $graphics.FillRectangle($front, [single]$x, [single]$y, [single]$bar, [single]$height) }
        else { Add-RoundedRectangle $graphics $front $x $y $bar $height ($bar / 2) }
        $x += $bar + $gap
    }
    $back.Dispose(); $front.Dispose(); $graphics.Dispose()
    return $bitmap
}

# Image d'une entree .ico : PNG a 256 px, DIB 32 bits en dessous.
function Get-IconImage([System.Drawing.Bitmap]$bitmap) {
    $size = $bitmap.Width
    $stream = New-Object System.IO.MemoryStream
    if ($size -ge 256) {
        $bitmap.Save($stream, [System.Drawing.Imaging.ImageFormat]::Png)
    }
    else {
        $writer = New-Object System.IO.BinaryWriter($stream)
        $writer.Write([int]40); $writer.Write([int]$size); $writer.Write([int](2 * $size))
        $writer.Write([int16]1); $writer.Write([int16]32)
        foreach ($unused in 1..6) { $writer.Write([int]0) }
        for ($y = $size - 1; $y -ge 0; $y--) {
            for ($x = 0; $x -lt $size; $x++) { $writer.Write([int]$bitmap.GetPixel($x, $y).ToArgb()) }
        }
        # Masque AND vide : la transparence vient du canal alpha.
        $writer.Write((New-Object byte[] ([math]::Floor(($size + 31) / 32) * 4 * $size)))
        $writer.Flush()
    }
    return , $stream.ToArray()
}

$sizes = @($layouts.Keys)
$bitmaps = @($sizes | ForEach-Object { New-IconBitmap $_ })
$images = @($bitmaps | ForEach-Object { , (Get-IconImage $_) })

$target = Join-Path $PSScriptRoot '..\src\AntennaLive.App\Assets\AntennaLive.ico'
New-Item -ItemType Directory -Force (Split-Path $target) | Out-Null
$file = New-Object System.IO.MemoryStream
$writer = New-Object System.IO.BinaryWriter($file)
$writer.Write([int16]0); $writer.Write([int16]1); $writer.Write([int16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $side = [byte]($sizes[$i] % 256)
    $writer.Write($side); $writer.Write($side); $writer.Write([int16]0)
    $writer.Write([int16]1); $writer.Write([int16]32)
    $writer.Write([int]$images[$i].Length); $writer.Write([int]$offset)
    $offset += $images[$i].Length
}
foreach ($image in $images) { $writer.Write([byte[]]$image) }
$writer.Flush()
[System.IO.File]::WriteAllBytes($target, $file.ToArray())
Write-Host "Ecrit : $([System.IO.Path]::GetFullPath($target))"

if ($Preview) {
    # Tailles reelles sur fond sombre et clair, puis petites tailles agrandies 8 fois.
    $sheet = New-Object System.Drawing.Bitmap(900, 940)
    $graphics = [System.Drawing.Graphics]::FromImage($sheet)
    $graphics.Clear([System.Drawing.Color]::White)
    $taskbar = New-Object System.Drawing.SolidBrush([System.Drawing.ColorTranslator]::FromHtml('#202020'))
    $graphics.FillRectangle($taskbar, 0, 0, 900, 300)
    foreach ($top in 20, 320) {
        $x = 20
        foreach ($bitmap in $bitmaps) {
            $graphics.DrawImage($bitmap, $x, $top, $bitmap.Width, $bitmap.Height)
            $x += $bitmap.Width + 20
        }
    }
    $graphics.InterpolationMode = 'NearestNeighbor'
    $graphics.PixelOffsetMode = 'Half'
    $x = 20
    foreach ($i in 0, 2, 3) {
        $side = 8 * $sizes[$i]
        $graphics.DrawImage($bitmaps[$i], $x, 640, $side, $side)
        $x += $side + 40
    }
    $sheet.Save($Preview, [System.Drawing.Imaging.ImageFormat]::Png)
    $taskbar.Dispose(); $graphics.Dispose(); $sheet.Dispose()
}
$bitmaps | ForEach-Object { $_.Dispose() }
