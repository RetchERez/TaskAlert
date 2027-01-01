# "Set Up My Deck", on made-up deck folders in a temporary place: never on your real deck. Run by build.ps1.
param([Parameter(Mandatory = $true)][string]$Exe)
$ErrorActionPreference = 'Stop'
$asm = [Reflection.Assembly]::Load([IO.File]::ReadAllBytes($Exe)); $bf = [Reflection.BindingFlags]'Static,Instance,NonPublic,Public'
$appT = $asm.GetType('TaskAlert.DeckApp'); $pageT = $asm.GetType('TaskAlert.DeckPage')
$root = Split-Path $PSScriptRoot
$tmp = Join-Path ([IO.Path]::GetTempPath()) ('ta-setup-' + [guid]::NewGuid().ToString('N').Substring(0, 8))
$script:fail = 0; $script:checks = 0
function Check($ok, $what) { $script:checks++; if (-not $ok) { $script:fail++; "FAIL $what" } }
function Found { , @($appT.GetMethod('Found').Invoke($null, @([string]$tmp))) }
function Look { $pageT.GetMethod('Look').Invoke($null, @([string]$tmp)) }
function Json($f) { [IO.File]::ReadAllText($f) | ConvertFrom-Json }
function Write-Json($f, $o) { New-Item -ItemType Directory -Force (Split-Path $f) | Out-Null; [IO.File]::WriteAllText($f, ($o | ConvertTo-Json -Depth 20 -Compress)) }
function Key($action, $rel) { @{ Action = $action; ActionID = [guid]::NewGuid().ToString(); ActionParam = @{ Text = "it's <b> & " + [char]0xFC; N = 5 }; LinkedTitle = $true; Name = 'x'; Plugin = @{}; ViewParam = @(@{ Icon = "C:/old/$rel"; IconRel = $rel }) } }
function Snapshot { $h = @{}; Get-ChildItem $tmp -Recurse -File | ForEach-Object { $h[$_.FullName] = (Get-FileHash $_.FullName).Hash }; $h }
$prev = 'com.ulanzi.ulanzideck.page.prev'; $next = 'com.ulanzi.ulanzideck.page.next'; $win = 'com.ulanzi.ulanzideck.smallwindow.window'
$deck = Join-Path $tmp 'Ulanzi\UlanziDeck'; $prof = Join-Path $deck 'ProfilesV2\one.ulanziProfile'
$ids = 1..3 | ForEach-Object { [guid]::NewGuid().ToString() }
# Three pages: the last one has a Previous button but no Next, like a page you'd make yourself.
function New-Deck([string]$model = 'D200X', [switch]$NoPrev) {
    if (Test-Path $tmp) { Remove-Item $tmp -Recurse -Force }
    Write-Json "$prof\manifest.json" @{ Device = @{ Model = $model; UUID = 'u' }; Icon = ''; Name = 'P'; Version = 2; Pages = @{ Current = $ids[0]; Pages = $ids } }
    $n = 0
    foreach ($i in $ids) {
        $a = @{ '0_0' = (Key 'my.own.key' 'Images/mine.png') }
        if ($n -gt 0 -and -not $NoPrev) { $a['0_3'] = Key $prev ''; $a['3_2'] = Key $win 'Images/window.png' }
        if ($n -lt 2) { $a['1_3'] = Key $next '' }
        Write-Json "$prof\Profiles\$i\manifest.json" @{ Controllers = @(@{ Actions = $null; Type = 'Encoder' }, @{ Actions = $a; Type = 'Keypad' }); Icon = ''; Name = '' }
        New-Item -ItemType Directory "$prof\Profiles\$i\Images" | Out-Null; [IO.File]::WriteAllText("$prof\Profiles\$i\Images\window.png", 'w')
        $n++
    }
}
function Keypad($id) { @((Json "$prof\Profiles\$id\manifest.json").Controllers | Where-Object { $_.Type -eq 'Keypad' })[0].Actions }
try {
    New-Item -ItemType Directory $tmp | Out-Null
    Check ((Found).Count -eq 0) 'no deck app, nothing found'
    New-Deck
    New-Item -ItemType Directory "$tmp\HotSpot\StreamDock", "$tmp\Elgato\StreamDeck" | Out-Null
    $f = Found; Check (($f.Name -join '') -eq 'Ulanzi StudioStream DeckStream Dock') "the three deck apps are found: $($f.Name -join ', ')"
    Check (-not $f[0].HasPlugin($tmp)) 'no plugin yet'

    # The plugin: the very files of the release page, next to what's there
    $before = Snapshot
    foreach ($d in @(@(0, 'ulanzi', "$deck\Plugins\com.ulanzi.taskalert.ulanziPlugin"), @(2, 'streamdock', "$tmp\HotSpot\StreamDock\plugins\com.retch.taskalert.sdPlugin"))) {
        $f[$d[0]].Install($tmp)
        $src = @(Get-ChildItem "$root\dist\decks\$($d[1])" -Directory)[0].FullName; $want = @(Get-ChildItem $src -Recurse -File); $same = $true
        foreach ($w in $want) {
            $g = $d[2] + $w.FullName.Substring($src.Length)
            if (-not (Test-Path $g)) { $same = $false; continue }
            if ($w.Extension -eq '.png') { if ((Get-FileHash $g).Hash -ne (Get-FileHash $w.FullName).Hash) { $same = $false } }
            elseif ($w.Name -eq 'manifest.json') { $x = Json $g; $y = Json $w.FullName; if ($x.Version -ne $y.Version -or $x.Actions[0].UUID -ne $y.Actions[0].UUID) { $same = $false } }
            elseif ([IO.File]::ReadAllText($g) -cne [IO.File]::ReadAllText($w.FullName).Replace("`r`n", "`n")) { $same = $false }
        }
        Check ($same -and @(Get-ChildItem $d[2] -Recurse -File).Count -eq $want.Count) "the $($d[1]) plugin is complete"
    }
    Check ($f[0].HasPlugin($tmp)) 'the plugin is there now'
    $after = Snapshot; Check (@($before.Keys | Where-Object { $after[$_] -ne $before[$_] }).Count -eq 0) 'the plugin changes nothing that was there'
    $app = "$deck\Plugins\com.ulanzi.taskalert.ulanziPlugin\plugin\app.js"; [IO.File]::WriteAllText($app, 'old'); $f[0].Install($tmp); Check ((Get-Item $app).Length -gt 5000) 'an old plugin is replaced'

    # The page
    $old = Snapshot; $p = Look
    Check ($p.Why -eq '' -and $p.Number -eq 4) "a page can be added as page 4: $($p.Why)"
    Check (@(Compare-Object @($old.Values) @((Snapshot).Values)).Count -eq 0) 'looking changes nothing'
    $lastBefore = Keypad $ids[2] | ConvertTo-Json -Depth 20 -Compress; $own = (Keypad $ids[2]).'0_0' | ConvertTo-Json -Depth 20 -Compress
    $kept = $p.Add(); $top = Json "$prof\manifest.json"; $new = $top.Pages.Pages[3]
    Check ($top.Pages.Pages.Count -eq 4 -and ($top.Pages.Pages[0..2] -join '') -eq ($ids -join '') -and $top.Pages.Current -eq $new -and $top.Device.Model -eq 'D200X' -and $top.Name -eq 'P') 'it comes after the last page, and that one opens'
    $k = Keypad $new; $names = @($k.PSObject.Properties.Name); $ours = @($k.PSObject.Properties | Where-Object { $_.Value.Action -eq 'com.ulanzi.ulanzistudio.taskalert.session' })
    Check ($ours.Count -eq 13 -and $names.Count -eq 15 -and $k.'0_3'.Action -eq $prev -and $k.'3_2'.Action -eq $win) "13 TaskAlert keys, Previous and the window: $($names -join ' ')"
    Check (@($k.PSObject.Properties.Value.ActionID | Select-Object -Unique).Count -eq 15 -and $k.'0_3'.ActionID -ne (Keypad $ids[1]).'0_3'.ActionID) 'every key has an id of its own'
    Check ((Test-Path "$prof\Profiles\$new\Images\window.png") -and $k.'3_2'.ViewParam[0].Icon -like "*$new/Images/window.png") "the window's picture comes along"
    $l = Keypad $ids[2]; Check ($l.'1_3'.Action -eq $next -and ($l.'0_0' | ConvertTo-Json -Depth 20 -Compress) -eq $own -and $l.'0_0'.ActionParam.Text -eq ("it's <b> & " + [char]0xFC)) 'the page before gets Next, its own keys stay as they were'
    $now = Snapshot; $changed = @($old.Keys | Where-Object { $now[$_] -ne $old[$_] })
    Check ($changed.Count -eq 2) "only two files that were there changed: $($changed.Count)"
    Check ((Get-FileHash "$kept\manifest.json").Hash -eq $old["$prof\manifest.json"] -and (Get-FileHash "$kept\$($ids[2]).json").Hash -eq $old["$prof\Profiles\$($ids[2])\manifest.json"]) 'the old files are kept'
    Check (([IO.File]::ReadAllBytes("$prof\manifest.json"))[0] -eq 0x7B) 'saved without a byte order mark, like Ulanzi Studio does'
    $p = Look; Check ($p.Why -eq 'Page 4 already has TaskAlert keys.') "a second page isn't offered: $($p.Why)"

    # Decks it must leave alone
    New-Deck 'D100'; Check ((Look).Why -eq 'This deck has another layout.') 'another layout'
    New-Deck -NoPrev; Check ((Look).Why -like '*Previous Page*') 'no way back from the new page'
    New-Deck; Copy-Item $prof "$deck\ProfilesV2\two.ulanziProfile" -Recurse; Check ((Look).Why -like '*one deck*') 'two decks or profiles'
    New-Deck; Remove-Item $deck\ProfilesV2 -Recurse -Force; Check ((Look).Why -ne '') 'no pages at all'
    foreach ($bad in '', '{', 'null', '[]', '{"Device":{"Model":"D200"},"Pages":{"Pages":["..\\..\\x"]}}', '{"Device":{"Model":"D200"},"Pages":{"Pages":[]}}', '{"Device":5,"Pages":7}', ('[' * 5000)) {
        New-Deck; [IO.File]::WriteAllText("$prof\manifest.json", $bad); $s = Snapshot; $p = Look; $threw = $false; try { [void]$p.Add() } catch { $threw = $true }
        Check ($p.Why -ne '' -and $threw -and @(Compare-Object @($s.Values) @((Snapshot).Values)).Count -eq 0) "a broken list of pages is left alone: $($bad.Substring(0, [Math]::Min(20, $bad.Length)))"
    }
    New-Deck; [IO.File]::WriteAllText("$prof\Profiles\$($ids[1])\manifest.json", '{"Controllers":5}'); Check ((Look).Why -ne '') 'a broken page'
    # If the last step fails, nothing is half done.
    New-Deck; $p = Look; $s = (Get-FileHash "$prof\Profiles\$($ids[2])\manifest.json").Hash; $hold = [IO.File]::Open("$prof\manifest.json", 'Open', 'Read', 'Read'); $threw = $false
    try { [void]$p.Add() } catch { $threw = $true } finally { $hold.Dispose() }
    Check ($threw -and (Get-FileHash "$prof\Profiles\$($ids[2])\manifest.json").Hash -eq $s -and (Json "$prof\manifest.json").Pages.Pages.Count -eq 3) 'a list that is in use: everything as before'
    # A plugin folder that leads somewhere else
    New-Deck; $else = Join-Path $tmp 'elsewhere'; New-Item -ItemType Directory $else, "$deck\Plugins" | Out-Null; cmd /c mklink /J "$deck\Plugins\com.ulanzi.taskalert.ulanziPlugin" $else | Out-Null
    $threw = $false; try { (Found)[0].Install($tmp) } catch { $threw = $true }; Check ($threw -and @(Get-ChildItem $else).Count -eq 0) 'a linked folder is not written through'
    cmd /c rmdir "$deck\Plugins\com.ulanzi.taskalert.ulanziPlugin"
}
finally { if (Test-Path $tmp) { Remove-Item $tmp -Recurse -Force } }
if ($script:fail) { "$script:fail of $script:checks deck setup checks failed"; exit 1 }
"All $script:checks deck setup checks passed"
