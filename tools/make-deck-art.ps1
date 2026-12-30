# Draws the deck plugins' fixed pictures (decks\images) with the app's own figures, so they match the taskbar.
#   powershell -ExecutionPolicy Bypass -File tools\make-deck-art.ps1
# Compiles only src\Figure.cs, so it works without building the app first.
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$out = "$root\decks\images"
New-Item -ItemType Directory -Force $out | Out-Null
Add-Type -AssemblyName System.Drawing
$dll = Join-Path ([IO.Path]::GetTempPath()) ('figure-' + [guid]::NewGuid().ToString('N').Substring(0, 8) + '.dll')
& "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /target:library /r:System.Drawing.dll "/out:$dll" "$root\src\Figure.cs"
if ($LASTEXITCODE -ne 0) { throw 'Figure.cs does not compile' }
[void][Reflection.Assembly]::Load([IO.File]::ReadAllBytes($dll)); Remove-Item $dll

$green = [Drawing.Color]::FromArgb(70, 196, 96); $black = [Drawing.Color]::Black; $white = [Drawing.Color]::White
$none = [Drawing.Color]::Transparent; $keyColor = [Drawing.Color]::FromArgb(31, 30, 29)   # the app's own key background
$robot = [TaskAlert.Figure]::Robot.Still.Rows; $blob = [TaskAlert.Figure]::Blob.Still.Rows
$happyRobot = [TaskAlert.Figure]::Robot.Done.Rows; $happyBlob = [TaskAlert.Figure]::Blob.Done.Rows

function New-Canvas([int]$size, $color) {
    $b = New-Object Drawing.Bitmap $size, $size, ([Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [Drawing.Graphics]::FromImage($b); $g.Clear($color); $g.Dispose(); $b
}
function Save-Picture($bitmap, $file) { $bitmap.Save("$out\$file", [Drawing.Imaging.ImageFormat]::Png); $bitmap.Dispose() }
# Both pets as one grid, robot left, blob right, standing on the same line.
function Join-Pets($left, $right) {
    $h = [Math]::Max($left.Count, $right.Count); $empty = '.' * $left[0].Length
    for ($y = 0; $y -lt $h; $y++) {
        $l = $y - $h + $left.Count; $r = $y - $h + $right.Count
        $(if ($l -ge 0) { $left[$l] } else { $empty }) + '..' + $(if ($r -ge 0) { $right[$r] } else { $empty })
    }
}
# Eyes shut: a flat line, two cells wide, where the lower half of each eye was.
function Close-Eyes($rows, $skin, [int]$widen) {
    $eyes = @(0..($rows.Count - 1) | Where-Object { $rows[$_] -match 'E' })
    for ($y = 0; $y -lt $rows.Count; $y++) {
        if ($y -eq $eyes[0]) { $rows[$y] -replace '[EW]', $skin }
        elseif ($y -eq $eyes[1] -and $widen) { ($rows[$y] -replace "$($skin)E(\w{4})E$skin", 'EE$1EE') }
        else { $rows[$y] }
    }
}
# Draws a grid in the middle of a picture, "cell" pixels to a cell, so every cell is the same whole number of pixels.
function Add-Pets($canvas, [string[]]$rows, $body, $outline, [int]$cell, [int]$middle) {
    $size = $cell * ($rows[0].Length + 2)
    $pets = [TaskAlert.Figure]::DrawRows($rows, $body, $outline, $black, $size, [Math]::Floor(($size - $cell * ($rows.Count + 2)) / 2))
    $g = [Drawing.Graphics]::FromImage($canvas)
    $g.DrawImage($pets, (New-Object Drawing.Rectangle ([int](($canvas.Width - $size) / 2)), ($middle - [int]($size / 2)), $size, $size))
    $g.Dispose(); $pets.Dispose()
}

# Keys and color icons
$both = @(Join-Pets $happyRobot $happyBlob)
$b = New-Canvas 196 $keyColor; Add-Pets $b $both $green $black 5 98; Save-Picture $b 'icon.png'
foreach ($s in @(@('plugin', 256, 8), @('plugin@2x', 512, 16), @('key', 72, 2), @('key@2x', 144, 4))) {
    $b = New-Canvas $s[1] $none; Add-Pets $b $both $green $black $s[2] ($s[1] / 2); Save-Picture $b "$($s[0]).png"
}
Save-Picture (New-Canvas 196 $black) 'blank.png'

# Asleep, with a few words
$asleep = @(Join-Pets @(Close-Eyes $robot 'X' 1) @(Close-Eyes $blob 'X' 1))
function Save-Asleep([string]$text, $file) {
    $b = New-Canvas 196 $keyColor
    Add-Pets $b $asleep ([Drawing.Color]::FromArgb(104, 104, 110)) $black 6 60
    $g = [Drawing.Graphics]::FromImage($b); $g.TextRenderingHint = 'AntiAliasGridFit'
    $f = New-Object Drawing.Font 'Segoe UI', 28, ([Drawing.FontStyle]::Bold), ([Drawing.GraphicsUnit]::Pixel)
    $sf = New-Object Drawing.StringFormat; $sf.Alignment = 'Center'; $sf.LineAlignment = 'Center'
    $br = New-Object Drawing.SolidBrush ([Drawing.Color]::FromArgb(240, 238, 230))
    $g.DrawString($text, $f, $br, (New-Object Drawing.RectangleF 4, 110, 188, 78), $sf)
    $g.Dispose(); Save-Picture $b $file
}
Save-Asleep "Apps`nclosed" 'closed.png'
Save-Asleep "Start`nTaskAlert" 'off.png'

# Stream Deck's lists want white shapes on nothing. The robot's screen is open there, so it still reads as a television.
# These are tiny, so some columns and rows of the grids are left out: then every cell is a whole pixel and stays sharp.
function Select-Cells($rows, $columns, $lines) { foreach ($y in $lines) { -join ($columns | ForEach-Object { $rows[$y][$_] }) } }
$tv = @($robot | ForEach-Object { if ($_ -match '^DX') { ($_ -replace 'X', '.') -replace '[DE]', 'X' } else { $_ -replace 'D', 'X' } }); $soft = @($blob | ForEach-Object { $_ -replace '[EW]', '.' })
$most = 0, 1, 2, 3, 4, 5, 7, 8, 9, 10, 11, 12, 13; $few = 0, 2, 4, 5, 6, 7, 9, 11, 13
$category = @(Join-Pets @(Select-Cells $tv $most (0..8)) @(Select-Cells $soft $most (0..8)))
$action = @(Join-Pets @(Select-Cells $tv $few (0, 1, 2, 3, 4, 6, 7)) @(Select-Cells $soft $few (0, 1, 3, 4, 5, 6, 8)))
foreach ($s in @(@('category', 28, 1, $category), @('category@2x', 56, 2, $category), @('action', 20, 1, $action), @('action@2x', 40, 2, $action))) {
    $b = New-Canvas $s[1] $none; Add-Pets $b $s[3] $white $none $s[2] ($s[1] / 2); Save-Picture $b "$($s[0]).png"
}
