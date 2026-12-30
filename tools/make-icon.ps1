# Draws the pets with the app's own drawing code and writes:
#   - the exe icon (.ico with sizes 16-256, PNG-compressed): the robot alone up to 32 px, both pets from 40 px
#   - a preview of both pets in each color, for the README
param(
    [Parameter(Mandatory = $true)][string]$Exe,
    [Parameter(Mandatory = $true)][string]$Ico,
    [string]$Preview
)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing

$type = [Reflection.Assembly]::LoadFrom($Exe).GetType('TaskAlert.Figure')
$draw = $type.GetMethod('Draw')
$robot = $type.GetField('Robot').GetValue($null)
$blob = $type.GetField('Blob').GetValue($null)
$yellow = [Drawing.Color]::FromArgb(255, 210, 0)
$red    = [Drawing.Color]::FromArgb(229, 75, 75)
$green  = [Drawing.Color]::FromArgb(70, 196, 96)

function Get-Pet($frame, $color, [int]$size) { return $draw.Invoke($null, [object[]]@($frame, $color, $size)) }

# The rows of the picture that have something in them.
function Get-Rows($bmp) {
    $filled = @(0..($bmp.Height - 1) | Where-Object { $y = $_; @(0..($bmp.Width - 1) | Where-Object { $bmp.GetPixel($_, $y).A -gt 0 }).Count -gt 0 })
    return @($filled[0], $filled[-1])
}

function Get-IconPicture([int]$size) {
    $img = New-Object Drawing.Bitmap $size, $size
    $g = [Drawing.Graphics]::FromImage($img)
    if ($size -lt 40) {
        $pet = Get-Pet $robot.Working[0] $yellow $size
        $r = Get-Rows $pet
        $g.DrawImageUnscaled($pet, 0, [int][Math]::Floor(($size - $r[1] + $r[0] - 1) / 2) - $r[0])
        $pet.Dispose()
    }
    else {
        # A pet is 16 cells wide with its outline. Whole pixels per cell keep it crisp.
        $cell = [int][Math]::Floor($size / 20)
        $right = [Math]::Min([int][Math]::Floor($size / $cell) - 16, 7) * $cell
        $up = 7 * $cell
        $back = Get-Pet $blob.Working[0] $yellow (16 * $cell)
        $front = Get-Pet $robot.Working[0] $yellow (16 * $cell)
        $b = Get-Rows $back; $f = Get-Rows $front
        $x = [int][Math]::Floor(($size - 16 * $cell - $right) / 2)
        $y = [int][Math]::Floor(($size - ($f[1] - $f[0] + 1) - $up) / 2)
        $g.DrawImageUnscaled($back, $x + $right, $y - $b[0])
        $g.DrawImageUnscaled($front, $x, $y + $up - $f[0])
        $back.Dispose(); $front.Dispose()
    }
    $g.Dispose()
    return $img
}

# ICO: header, one 16-byte entry per size, then the PNG data.
$sizes = 16, 20, 24, 32, 40, 48, 64, 128, 256
$images = @()
foreach ($s in $sizes) {
    $bmp = Get-IconPicture $s
    $ms = New-Object IO.MemoryStream
    $bmp.Save($ms, [Drawing.Imaging.ImageFormat]::Png); $bmp.Dispose()
    $images += , $ms.ToArray()
}
$out = New-Object IO.MemoryStream
$bw = New-Object IO.BinaryWriter($out)
$bw.Write([UInt16]0); $bw.Write([UInt16]1); $bw.Write([UInt16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $s = $sizes[$i]; $b = if ($s -ge 256) { 0 } else { $s }
    $bw.Write([Byte]$b); $bw.Write([Byte]$b); $bw.Write([Byte]0); $bw.Write([Byte]0)
    $bw.Write([UInt16]1); $bw.Write([UInt16]32)
    $bw.Write([UInt32]$images[$i].Length); $bw.Write([UInt32]$offset)
    $offset += $images[$i].Length
}
foreach ($img in $images) { $bw.Write([byte[]]$img) }
$bw.Flush()
New-Item -ItemType Directory -Force (Split-Path $Ico) | Out-Null
[IO.File]::WriteAllBytes($Ico, $out.ToArray())

if ($Preview) {
    # One column per color: the robot (Claude) and the blob (ChatGPT), and what the color means.
    $columns = @(
        @($robot.Working[0], $blob.Working[2], $yellow, 'Working'),
        @($robot.Needs[1], $blob.Needs[1], $red, 'Needs You'),
        @($robot.Done, $blob.Done, $green, 'Done')
    )
    $pet = 128; $gap = 12; $wide = 2 * $pet + $gap; $pad = 28
    $img = New-Object Drawing.Bitmap (3 * $wide + 4 * $pad), 196
    $g = [Drawing.Graphics]::FromImage($img)
    $g.Clear([Drawing.Color]::FromArgb(36, 36, 40))
    $g.TextRenderingHint = 'AntiAlias'
    $font = New-Object Drawing.Font 'Segoe UI', 18, ([Drawing.FontStyle]::Regular), ([Drawing.GraphicsUnit]::Pixel)
    $fmt = New-Object Drawing.StringFormat; $fmt.Alignment = 'Center'
    for ($i = 0; $i -lt 3; $i++) {
        $c = $columns[$i]; $x = $pad + $i * ($wide + $pad)
        $left = Get-Pet $c[0] $c[2] $pet; $rightPet = Get-Pet $c[1] $c[2] $pet
        # Both stand on the same line: the blob's feet line is one cell lower in its square.
        $g.DrawImageUnscaled($left, $x, 16 + ($blob.Still.Ground - $robot.Still.Ground) * $pet / 16)
        $g.DrawImageUnscaled($rightPet, $x + $pet + $gap, 16)
        $left.Dispose(); $rightPet.Dispose()
        $box = New-Object Drawing.RectangleF ([float]$x), ([float]152), ([float]$wide), ([float]30)
        $g.DrawString($c[3], $font, [Drawing.Brushes]::White, $box, $fmt)
    }
    $g.Dispose()
    $img.Save($Preview, [Drawing.Imaging.ImageFormat]::Png)
}
