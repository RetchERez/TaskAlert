# Writes build\DeckFiles.cs: the files of the packed deck plugins as plain source, so "Set Up My Deck" can put them in
# place. Text stays readable text, so check-offline.ps1 sees it too. Pictures are base64. Run by build.ps1 after packing.
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$sb = New-Object Text.StringBuilder
[void]$sb.Append("// Made by tools\make-deckfiles.ps1 from the decks folder. Not part of the source: change the files there.`nnamespace TaskAlert`n{`n    static class DeckFiles`n    {`n")
foreach ($p in @(@('Ulanzi', 'ulanzi'), @('StreamDock', 'streamdock'))) {
    $dir = @(Get-ChildItem (Join-Path $root "dist\decks\$($p[1])") -Directory)[0].FullName
    [void]$sb.Append("        // file, then what's in it`n        public static readonly string[] $($p[0]) = {`n")
    foreach ($f in Get-ChildItem $dir -Recurse -File | Sort-Object FullName) {
        $name = $f.FullName.Substring($dir.Length + 1)
        if ($f.Extension -eq '.png') { $text = [Convert]::ToBase64String([IO.File]::ReadAllBytes($f.FullName)) }
        else {
            $text = [IO.File]::ReadAllText($f.FullName).Replace("`r`n", "`n")
            # TaskAlert.exe holds no web addresses at all: the two links in a manifest are left out.
            if ($f.Name -eq 'manifest.json') { $text = [regex]::Replace($text, '(?m)^\s*"[^"]+":\s*"https://[^"]*",\n', ''); [void]($text | ConvertFrom-Json) }
        }
        $text = $text.Replace('"', '""')
        [void]$sb.Append('            @"' + $name + '", @"' + $text + '",' + "`n")
    }
    [void]$sb.Append("        };`n")
}
[void]$sb.Append("    }`n}`n")
New-Item -ItemType Directory -Force (Join-Path $root 'build') | Out-Null
[IO.File]::WriteAllText((Join-Path $root 'build\DeckFiles.cs'), $sb.ToString(), (New-Object Text.UTF8Encoding $true))
