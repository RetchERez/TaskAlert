# Feeds the app broken and hostile files: settings, session logs, names, the deck's file. Nothing may crash it, hang
# it, or change a setting it shouldn't. Works in a temporary folder, never on your real settings. Run by build.ps1.
param([Parameter(Mandatory = $true)][string]$Exe)
$ErrorActionPreference = 'Stop'
$asm = [Reflection.Assembly]::Load([IO.File]::ReadAllBytes($Exe))
$bf = [Reflection.BindingFlags]'Static,Instance,NonPublic,Public'
$st = $asm.GetType('TaskAlert.Settings'); $safe = $asm.GetType('TaskAlert.SafeFile'); $log = $asm.GetType('TaskAlert.Log'); $tt = $asm.GetType('TaskAlert.Transcripts')
$dir = [string](Join-Path ([IO.Path]::GetTempPath()) ('ta-hostile-' + [guid]::NewGuid().ToString('N').Substring(0, 8)))
New-Item -ItemType Directory $dir | Out-Null
$st.GetField('testDir', $bf).SetValue($null, $dir)
if ($st.GetProperty('Dir').GetValue($null, $null) -ne $dir) { throw 'the tests would touch the real settings' }
$ini = Join-Path $dir 'settings.ini'
$script:fail = 0; $script:checks = 0
function Check($ok, $what) { $script:checks++; if (-not $ok) { $script:fail++; "FAIL $what" } }
function Load { $st.GetMethod('Load').Invoke($null, @()) }
function In-Range($s) {
    $s.ScanIntervalMs -ge 250 -and $s.ScanIntervalMs -le 60000 -and $s.GreenAfterSeconds -ge 0 -and $s.GreenAfterSeconds -le 3600 -and
    $s.FullWalkSeconds -ge 15 -and $s.FullWalkSeconds -le 3600 -and $s.MinSecondsForDonePopup -ge 0 -and
    $s.VoiceVolume -ge 0 -and $s.VoiceVolume -le 100 -and $s.ChimeVolume -ge 0 -and $s.ChimeVolume -le 100 -and
    $s.Colors -in 'standard', 'contrast', 'redgreen', 'blueyellow', 'gray', 'custom' -and $s.OwnColors -match '^([0-9A-F]{6} ){2}[0-9A-F]{6}$' -and $s.ClaudePet -in 'tv', 'blob', 'cat', 'dog', 'duck' -and $s.ChatGptPet -in 'tv', 'blob', 'cat', 'dog', 'duck' -and $s.ProcessNames.Length -gt 0
}
try {
    # Settings
    [IO.File]::WriteAllText($ini, "SettingsVersion=1`nScanIntervalMs=2147483647`nGreenAfterSeconds=2147483647`nFullWalkSeconds=99999999`nMinSecondsForDonePopup=-5`nVoiceVolume=-1`nChimeVolume=9999`nColors=<b>`nOwnColors=../../x 1 2`nClaudePet=..\..\x`nChatGptPet=%s`nQuietFrom=99:99`nProcessNames=|`nWorkingRows=*|a|**`nNeedsRows=*`nDoneRows=Unread response|*`n")
    $s = Load
    Check (In-Range $s) 'numbers out of range were accepted'
    Check ($s.WorkingRows[0] -eq 'Running' -and $s.NeedsRows.Length -gt 1 -and $s.DoneRows.Length -eq 1) 'a match-everything pattern was accepted'
    Check ($s.QuietFrom -eq '23:00') 'a time that does not exist was accepted'

    $rnd = New-Object Random 27
    $ok = $true
    for ($i = 0; $i -lt 60; $i++) { $b = New-Object byte[] ($rnd.Next(1, 5000)); $rnd.NextBytes($b); [IO.File]::WriteAllBytes($ini, $b); if (-not (In-Range (Load))) { $ok = $false } }
    Check $ok 'random bytes as settings'
    $s = [Activator]::CreateInstance($st); $s.Save(); $clean = [IO.File]::ReadAllBytes($ini); $ok = $true
    for ($i = 0; $i -lt 200; $i++) { $b = [byte[]]$clean.Clone(); for ($k = 0; $k -lt 12; $k++) { $b[$rnd.Next($b.Length)] = [byte]$rnd.Next(256) }; [IO.File]::WriteAllBytes($ini, $b); if (-not (In-Range (Load))) { $ok = $false } }
    Check $ok 'damaged settings'
    [IO.File]::WriteAllText($ini, 'Popups=0' + ('x' * 3000000)); $s = Load
    Check ($s.Popups -and (Test-Path (Join-Path $dir 'settings.bad.ini')) -and (Get-Item $ini).Length -lt 20000) 'an oversized settings file is set aside'

    # How pets move: the defaults, every choice, and nonsense
    function Motions { $r = Load; "$($r.WorkingMotion)/$($r.NeedsMotion)" }
    $s = [Activator]::CreateInstance($st); $s.Save(); $new = [IO.File]::ReadAllText($ini)
    Check ((Motions) -eq 'dance/wave' -and $new -match '(?m)^WorkingMotion=dance\r?$' -and $new -match '(?m)^NeedsMotion=wave\r?$') 'pets dance and wave by default'
    foreach ($c in @(('pulse', 'still'), ('still', 'pulse'), ('dance', 'wave'))) { $s.WorkingMotion = $c[0]; $s.NeedsMotion = $c[1]; $s.Save(); Check ((Motions) -eq "$($c[0])/$($c[1])") "the choice $($c -join '/') is saved" }
    $before = $new -replace '(Working|Needs)Motion=\w+\r?\n', ''
    foreach ($c in @(('', 'dance/wave'), ("NeedsMotion=pulse`n", 'dance/pulse'), ("WorkingMotion=PULSE`nNeedsMotion=Still`n", 'pulse/still'), ("WorkingMotion=wave`nNeedsMotion=`n", 'dance/wave'))) {
        [IO.File]::WriteAllText($ini, $before + $c[0]); $is = Motions
        Check ($is -eq $c[1] -and (Motions) -eq $c[1]) "settings with '$($c[0].Trim() -replace '\n', ', ')' read as $is"
    }

    # Names: they can hold anything, and must never become settings of their own
    $names = @("a`nPopups=0", "b`r`nProcessNames=notepad", 'one|two', '50% | 100%', '%7C literal', ("back" + [char]0x202E + "wards"), ("tab`tbell" + [char]7))
    $s = [Activator]::CreateInstance($st); $s.Muted = [string[]]$names; $s.Kept = [string[]]@('x|y'); $s.Save(); $r = Load
    Check ($r.Popups -and $r.ProcessNames[0] -eq 'claude') 'a session name changed a setting'
    Check ($r.Muted.Length -eq $names.Length -and $r.Muted[2] -eq 'one|two' -and $r.Muted[3] -eq '50% | 100%' -and $r.Muted[4] -eq '%7C literal' -and $r.Kept[0] -eq 'x|y') "names with | or % come back as they were: $($r.Muted.Length) of $($names.Length), '$($r.Muted -join "' '")', kept '$($r.Kept -join "' '")'"
    Check ($r.Muted[5] -eq 'backwards' -and $r.Muted[6] -eq 'tab bell') 'control characters in names'
    Check ($st.GetMethod('CleanName').Invoke($null, @([string]('n' * 100000))).Length -le 500) 'an endless name is cut'

    # The app's own log: nothing at all unless it's turned on; one line per entry, and no names when that's off
    $new = [Activator]::CreateInstance($st); Check (-not $new.KeepLog -and -not $new.Speak -and $new.LogDays -eq 7) 'private defaults'
    $log.GetMethod('Write').Invoke($null, @('x')); Check (-not (Test-Path (Join-Path $dir 'log.txt'))) 'no log is written unless it is turned on'
    $log.GetField('Enabled').SetValue($null, $true)
    $lf = Join-Path $dir 'log.txt'
    $write = { param($t) $log.GetMethod('Write').Invoke($null, @([string]$t)) }; $name = { param($t) $log.GetMethod('Name').Invoke($null, @([string]$t)) }
    & $write ('pet: ' + (& $name "Evil`n2026-01-01 00:00:00  fake line"))
    Check (@([IO.File]::ReadAllLines($lf)).Length -eq 1) 'a name added a line to the log'
    $log.GetField('HideNames').SetValue($null, $true); $log.GetMethod('Clear').Invoke($null, @())
    & $write ('pet: ' + (& $name 'Secret Project') + ' ' + (& $name 'Other') + ' ' + (& $name 'Secret Project'))
    & $write ('x: ' + $log.GetMethod('Why').Invoke($null, @([Exception](New-Object IO.IOException 'C:\Secret Project\x'))))
    $t = [IO.File]::ReadAllText($lf)
    Check ($t -notmatch 'Secret|Other' -and $t -match 'session 1 session 2 session 1') 'names were hidden in the log'
    $log.GetField('HideNames').SetValue($null, $false)

    # Saved names are encrypted; plain ones, typed in by hand, are read and then encrypted; damaged ones are dropped
    $s = [Activator]::CreateInstance($st); $s.Muted = [string[]]@('Secret Project'); $s.Kept = [string[]]@('Secret Project'); $s.Save()
    $t = [IO.File]::ReadAllText($ini); Check ($t -notmatch 'Secret' -and $t -match '(?m)^Muted=enc:' -and (Load).Muted[0] -eq 'Secret Project') 'saved names are encrypted'
    [IO.File]::WriteAllText($ini, ($t -replace '(?m)^Muted=.*$', 'Muted=Old Name|Other')); $r = Load
    Check ($r.Muted.Length -eq 2 -and $r.Muted[0] -eq 'Old Name' -and [IO.File]::ReadAllText($ini) -notmatch 'Old Name') 'plain names are read, then encrypted'
    foreach ($bad in 'enc:', 'enc:!!!', 'enc:AAAA', ('enc:' + ('QUJD' * 9000))) { [IO.File]::WriteAllText($ini, ($t -replace '(?m)^Muted=.*$', "Muted=$bad")); $r = Load; Check ($r.Muted.Length -eq 0 -and $r.Kept[0] -eq 'Secret Project') "damaged encrypted names ($($bad.Substring(0, [Math]::Min(8, $bad.Length))))" }
    Check ([Activator]::CreateInstance($st).HideNames) 'new installs keep names out of the log'
    [IO.File]::WriteAllText($ini, ([IO.File]::ReadAllText($ini) -replace 'HideNames=1', 'HideNames=0')); Check (-not (Load).HideNames) 'hiding names in the log can be turned off'
    $log.GetField('HideNames').SetValue($null, $false)

    # Private mode: a number instead of a name, the same one after a rename; the deck's file gets no name
    $ac = $asm.GetType('TaskAlert.AlertContext'); $shown = $ac.GetMethod('Shown', $bf, $null, [type[]]@([string]), $null)
    Check ($shown.Invoke($null, @('[Testing] Secret Project - V1')) -eq 'Secret Project - V1') 'names show normally'
    $ac.GetField('privateNow', $bf).SetValue($null, $true); $one = $shown.Invoke($null, @('[Testing] Secret Project - V1'))
    $log.GetMethod('Renamed').Invoke($null, @('[Testing] Secret Project - V1', 'Secret Two'))
    Check ($one -match '^Session \d+$' -and $shown.Invoke($null, @('Secret Two')) -eq $one -and $shown.Invoke($null, @('Third')) -ne $one) "private mode shows '$one'"
    $ac.GetField('privateNow', $bf).SetValue($null, $false)
    Check ($ac.GetMethod('DeckId', $bf).Invoke($null, @('Secret Two')) -match '^[0-9a-f]{24}$') 'the deck gets a code, not a name'

    # Which pet moves how, on the taskbar and in the deck's file. The tray icons here are never shown.
    $new = { param($t) [Runtime.Serialization.FormatterServices]::GetUninitializedObject($t) }
    $app = & $new $ac; $fld = { param($n) $ac.GetField($n, $bf) }; $petT = $ac.GetNestedType('SessionPet', 'NonPublic')
    foreach ($n in 'pets', 'deckFrames') { (& $fld $n).SetValue($app, [Activator]::CreateInstance((& $fld $n).FieldType)) }
    (& $fld 'gptState').SetValue($app, 'off')
    $o = [Activator]::CreateInstance($st); $o.BlinkDone = $true; (& $fld 'settings').SetValue($app, $o); [void]$ac.GetMethod('BuildIcons', $bf).Invoke($app, @()); $art = (& $fld 'claudeArt').GetValue($app); $part = { param($n) $art.GetType().GetField($n).GetValue($art) }
    $pet = [Activator]::CreateInstance($petT, $true); $ni = New-Object Windows.Forms.NotifyIcon
    [Windows.Forms.NotifyIcon].GetField('visible', $bf).SetValue($ni, $true)   # only says so: nothing appears on the taskbar
    $pet.Icon = $ni; $pet.Active = $true; $pet.Title = 'A'; [void](& $fld 'pets').GetValue($app).Add($pet)
    function Kind($icon) {
        foreach ($n in 'Dance', 'Wave', 'Pulse', 'PulseRed') { foreach ($i in (& $part $n)) { if ([object]::ReferenceEquals($i, $icon)) { return $n.Substring(0, 1).ToLower() + $n.Substring(1) } } }
        if ([object]::ReferenceEquals((& $part 'White'), $icon)) { return 'white' }
        foreach ($e in (& $part 'Still').GetEnumerator()) { if ([object]::ReferenceEquals($e.Value, $icon)) { return $e.Key } }
    }
    foreach ($c in @(   # state, background jobs, working motion, needs motion -> taskbar pet, key color, pulse, dance, pictures
        ('working', 0, 'dance', 'still', 'dance|working|True|True|8'), ('working', 0, 'pulse', 'wave', 'pulse|working|True|False|13'), ('working', 0, 'still', 'wave', 'working|working|False|False|1'),
        ('needs', 0, 'still', 'wave', 'wave|needs|True|True|8'), ('needs', 2, 'dance', 'wave', 'wave|needs|True|True|8'), ('needs', 0, 'dance', 'pulse', 'pulseRed|needs|True|False|13'), ('needs', 2, 'dance', 'still', 'needs|needs|False|False|1'),
        ('done', 0, 'dance', 'wave', 'white|done|False|False|2'), ('done', 2, 'dance', 'wave', 'dance|working|True|True|8'), ('done', 2, 'pulse', 'wave', 'pulse|working|True|False|13'), ('done', 2, 'still', 'wave', 'working|working|False|False|1'))) {
        $pet.State = $c[0]; $pet.Background = $c[1]; $pet.Unseen = $true; $o.WorkingMotion = $c[2]; $o.NeedsMotion = $c[3]
        $k = ($ac.GetMethod('DeckJson', $bf).Invoke($app, @($false)) | ConvertFrom-Json).pets[0]
        $is = "$(Kind $ac.GetMethod('IconFor', $bf).Invoke($app, @($pet)))|$($k.color)|$($k.pulse)|$($k.dance)|$($k.frames.Count)"
        Check ($is -eq $c[4]) "a pet that is $($c[0..3] -join ', ') shows as $is, not $($c[4])"
        if ($c[1] -eq 0) {
            (& $fld 'state').SetValue($app, $(if ($c[0] -eq 'done') { 'ready' } else { $c[0] })); $is = Kind $ac.GetMethod('MainIcon', $bf).Invoke($app, @())
            Check ($is -eq $c[4].Split('|')[0].Replace('white', 'ready')) "the main pet that is $($c[0..3] -join ', ') shows as $is"
        }
    }
    $p60 = & $part 'Pulse'; $half = 0; for ($i = 1; $i -lt 30; $i++) { if ([object]::ReferenceEquals($p60[$i], $p60[60 - $i])) { $half++ } }
    Check ($p60.Count -eq 60 -and $half -eq 29) 'the pulse has 60 steps, and the way back uses the same icons'
    # Every figure: 8 frames per move, only black, the one color and one darker shade of it, more of the color than of the shade, nothing cut off or uneven, at every taskbar size
    $fig = $asm.GetType('TaskAlert.Figure'); $draw = $fig.GetMethod('Draw', $bf); $body = [Drawing.Color]::FromArgb(200, 100, 0); $bad = ''
    foreach ($n in 'Robot', 'Blob', 'Cat', 'Dog', 'Duck') {
        $f = $fig.GetField($n, $bf).GetValue($null); $all = @($fig.GetField('Still', $bf).GetValue($f)) + $fig.GetField('Done', $bf).GetValue($f) + $fig.GetField('Working', $bf).GetValue($f) + $fig.GetField('Needs', $bf).GetValue($f)
        if ($all.Count -ne 18) { $bad += " $n has $($all.Count) frames" }
        foreach ($size in 16, 20, 24, 28, 32, 40) { foreach ($frame in $all) {
            # At 16 and 32 every pixel is one of the two shades; in between it may be a mix of them and the black outline
            $b = $draw.Invoke($null, @($frame, $body, [int]$size)); $e = $size - 1; $clear = 0; $dark = 0; $whole = $size % 16 -eq 0; $odd = $false
            for ($y = 0; $y -lt $size; $y++) { for ($x = 0; $x -lt $size; $x++) {
                $v = $b.GetPixel($x, $y); if ($v.A -eq 0 -or ($v.R -eq 0 -and $v.G -eq 0 -and $v.B -eq 0 -and ($v.A -eq 255 -or -not $whole))) { continue }
                if ($v.R -gt 160) { $clear++ } else { $dark++ }
                $shade = if ($whole) { $v.A -eq 255 -and (($v.R -eq 200 -and $v.G -eq 100) -or ($v.R -eq 132 -and $v.G -eq 66)) } else { [Math]::Abs($v.R - 2 * $v.G) -le 2 -and $v.R -le 200 }
                if (-not $shade -or $v.B -ne 0 -or $x -eq 0 -or $y -eq 0 -or $x -eq $e -or $y -eq $e) { $odd = $true }
            } }
            if ($odd) { $bad += " $n $size" }
            if ($whole -and $dark -ge $clear) { $bad += " $n $size too dark ($clear/$dark)" }
            # Happy robots and blobs are the same on both sides, so their pictures have to be too, at every size
            if (($n -eq 'Robot' -or $n -eq 'Blob') -and [object]::ReferenceEquals($frame, $all[1])) {
                for ($y = 0; $y -lt $size; $y++) { for ($x = 0; $x -lt $size / 2; $x++) {
                    $l = $b.GetPixel($x, $y); $r = $b.GetPixel($e - $x, $y); if ([Math]::Abs($l.R - $r.R) + [Math]::Abs($l.G - $r.G) + [Math]::Abs($l.A - $r.A) -gt 6) { $odd = $null }
                } }
                if ($null -eq $odd) { $bad += " $n $size uneven" }
            }
            $b.Dispose()
        } }
    }
    Check ($bad -eq '') "animation frames:$bad"

    # The log: off again by itself, the same trouble once an hour, never more than about 400 KB
    $day = { param($n) [datetime]::ParseExact("2026-01-$n 12:00", 'yyyy-MM-dd HH:mm', [Globalization.CultureInfo]::InvariantCulture) }
    $o = [Activator]::CreateInstance($st); $o.KeepLog = $true
    Check ($o.CheckLogTime((& $day '10')) -and $o.LogSince -eq '2026-01-10' -and -not $o.CheckLogTime((& $day '16')) -and $o.KeepLog) 'the log stays on for its days'
    Check ($o.CheckLogTime((& $day '17')) -and -not $o.KeepLog -and $o.LogSince -eq '') 'the log turns itself off after 7 days'
    $o.KeepLog = $true; $o.LogDays = 0; [void]$o.CheckLogTime((& $day '01')); Check (-not $o.CheckLogTime((& $day '31')) -and $o.KeepLog) 'never means never'
    foreach ($bad in 'x', '9999-12-31', '2026-13-40') { $o.LogSince = $bad; [void]$o.CheckLogTime((& $day '10')); Check ($o.LogSince -eq '2026-01-10') "a start day of '$bad'" }
    $log.GetMethod('Clear').Invoke($null, @()); for ($i = 0; $i -lt 300; $i++) { $log.GetMethod('Trouble').Invoke($null, @('scan: failed')) }
    Check (@([IO.File]::ReadAllLines($lf)).Length -eq 1) 'the same trouble is written once'
    $big = 'z' * 900; for ($i = 0; $i -lt 700; $i++) { & $write $big }
    $sum = (Get-ChildItem $dir -Filter 'log*.txt' | Measure-Object Length -Sum).Sum; Check ($sum -lt 420000) "the log grew to $sum bytes"
    $log.GetMethod('DeleteFiles').Invoke($null, @()); Check (-not (Get-ChildItem $dir -Filter 'log*.txt')) 'turning it off deletes it all'

    # The troubleshooting report is safe to share: no names, no text from chats
    $sc = $asm.GetType('TaskAlert.Scanner'); $known = [string[]]@('Secret', 'Secret Project')
    foreach ($c in @(('Secret Project Running', '^session \d+: Running$'), ('Secret Project', '^session \d+: no status$'), ('Secret Project Started by Claude from Other Plan', '^session \d+: Started by another session$'),
        ('Unheard of Plan Running', '^\(a row'), ('Secret plan to change the whole world', '^session \d+: \((longer|other) text\)$'), ('Secret Berlin Plan', '^session \d+: \(other text\)$'))) { $got = $sc.GetMethod('ReportRow').Invoke($null, @([string]$c[0], $known)); Check ($got -match $c[1]) "the report shows '$($c[0])' as '$got'" }
    foreach ($c in @(('stop response', 'Stop response'), ('Open Secret Project', '(another button, short name)'), ('Stop the Berlin plan and tell everyone about it', '(another button, long name)'))) { $got = $sc.GetMethod('ReportButton').Invoke($null, @([string]$c[0], $known)); Check ($got -eq $c[1]) "the report shows the button '$($c[0])' as '$got'" }

    # Small files: the size limit
    $f = Join-Path $dir 'deck-open.txt'; $small = $safe.GetMethod('ReadSmall')
    [IO.File]::WriteAllText($f, ('t' * 5000)); Check ($null -eq $small.Invoke($null, @([string]$f, 4096))) 'an oversized key press file is ignored'
    [IO.File]::WriteAllText($f, 'A session', [Text.Encoding]::UTF8); Check ($small.Invoke($null, @([string]$f, 4096)) -eq 'A session') 'a normal key press is read'

    # Deck plugins: found in each deck app's folder, and nothing is written when there are none
    $has = $asm.GetType('TaskAlert.AlertContext').GetMethod('HasDeckPlugin', $bf); $app = [string](Join-Path $dir 'appdata')
    Check (-not $has.Invoke($null, @($app))) 'a deck plugin was found where there is none'
    foreach ($d in 'Ulanzi\UlanziDeck\Plugins\com.ulanzi.taskalert.ulanziPlugin', 'Elgato\StreamDeck\Plugins\com.retch.taskalert.sdPlugin', 'HotSpot\StreamDock\plugins\com.retch.taskalert.sdPlugin') {
        New-Item -ItemType Directory (Join-Path $app $d) | Out-Null
        Check ($has.Invoke($null, @($app))) "the plugin in $d wasn't found"
        Remove-Item $app -Recurse
    }

    # Session logs
    $fsT = $tt.GetNestedType('FileState', 'NonPublic'); $parse = $tt.GetMethod('Parse', $bf); $scan = $tt.GetMethod('ScanBackground', $bf); $pending = $tt.GetMethod('Pending', $bf); $open = $tt.GetMethod('HasOpenStep', $bf)
    function Read-One([string]$p) {
        $x = [Activator]::CreateInstance($fsT); $fsT.GetField('Path').SetValue($x, $p)
        [void]$parse.Invoke($null, @($p, $x)); [void]$scan.Invoke($null, @($p, $x)); [void]$pending.Invoke($null, @($x)); [void]$open.Invoke($null, (, [string[]][IO.File]::ReadAllLines($p))); $x
    }
    $p = [string](Join-Path $dir 'log.jsonl'); $crash = ''; $watch = [Diagnostics.Stopwatch]::StartNew(); $worst = 0
    foreach ($src in Get-ChildItem (Join-Path $PSScriptRoot '..\tests\logs') -Filter *.jsonl) {
        $clean = [IO.File]::ReadAllBytes($src.FullName)
        for ($i = 0; $i -lt 40; $i++) {
            $b = [byte[]]$clean.Clone(); for ($k = 0; $k -lt 20; $k++) { $b[$rnd.Next($b.Length)] = [byte]$rnd.Next(256) }
            if ($i % 4 -eq 0) { $cut = New-Object byte[] ($rnd.Next(1, $b.Length)); [Array]::Copy($b, $cut, $cut.Length); $b = $cut }
            [IO.File]::WriteAllBytes($p, $b); try { [void](Read-One $p) } catch { $crash = "$($src.Name): $($_.Exception.InnerException)" }
        }
    }
    Check ($crash -eq '') "damaged session logs: $crash"
    $deep = '{"type":"user","message":' + ('[' * 200000) + (']' * 200000) + '}'
    $nasty = @{
        'nested 200,000 deep' = $deep
        'one 20 MB line' = '{"type":"assistant","x":"' + ('y' * 20000000) + '"}'
        '20,000 open notices' = '{"type":"user","timestamp":"2026-01-01T00:00:00Z","message":{"content":"' + ('<task-notification><task-id>a' * 20000) + '"}}'
        'a watch that ends in the year 9,999,999' = '{"type":"user","timestamp":"2026-01-01T00:00:00Z","message":{"content":[{"type":"tool_result","content":"Monitor started (task m1, expires in 999999999999999999999999h)"}]}}'
    }
    foreach ($n in $nasty.Keys) {
        [IO.File]::WriteAllText($p, $nasty[$n] + "`n" + '{"type":"custom-title","customTitle":"Still\nhere"}' + "`n" + '{"type":"assistant","message":{"stop_reason":"end_turn","content":[]}}' + "`n")
        $one = [Diagnostics.Stopwatch]::StartNew(); $title = ''
        try { $title = $fsT.GetField('Title').GetValue((Read-One $p)) } catch { $title = $_.Exception.InnerException }
        Check ($title -eq 'Still here') "$n (got '$title')"
        Check ($one.Elapsed.TotalSeconds -lt 8) "$n took $([int]$one.Elapsed.TotalSeconds) s"
    }

    # Colors and alerts: names with status words in them, names that start alike, and other odd cases
    $set = New-Object 'System.Collections.Generic.HashSet[string]'; foreach ($x in 'Refunds Awaiting Review', 'Fix', 'Fix login') { [void]$set.Add($x) }
    $tt.GetField('Titles', $bf).SetValue($null, $set); $d = [Activator]::CreateInstance($st)
    function Row($name) { $s = $null; $r = $d.ReadRow([string]$name, $set, [ref]$s); "$r|$s" }
    foreach ($c in @(('My project Running', 'My project|working'), ('My project Awaiting input', 'My project|needs'), ('My project Unread response', 'My project|done'), ('My project', 'My project|'),
        ('My project Running Cloud', 'My project|working'), ('Refunds Awaiting Review', 'Refunds Awaiting Review|'), ('Refunds Awaiting Review Running', 'Refunds Awaiting Review|working'),
        ('Keep server running', 'Keep server running|'), ('Invoices awaiting payment', 'Invoices awaiting payment|'))) { $got = Row $c[0]; Check ($got -ceq $c[1]) "row '$($c[0])' reads as '$got'" }
    $res = [Activator]::CreateInstance($asm.GetType('TaskAlert.ScanResult'))
    foreach ($x in 'Fix login Running', 'New words Something new') { $res.RowNames.Add($x); $res.RowTitles.Add((Row $x).Split('|')[0]) }
    Check ($null -eq $res.RowOf('Fix') -and $res.RowOf('Fix login') -eq 'Fix login Running' -and $res.RowOf('New words') -eq 'New words Something new') 'a session is not mixed up with one whose name starts the same'
    Check ($st.GetMethod('ParseTime').Invoke($null, @('23.05')) -eq 1385 -and $st.GetMethod('ParseTime').Invoke($null, @('23:05')) -eq 1385) 'quiet hours written with a dot'

    # Settings that can't be read right now are never replaced by defaults
    $s1 = Load; $s1.Speak = $true; $s1.Save(); $was = [IO.File]::ReadAllText($ini)
    $lock = [IO.File]::Open($ini, 'Open', 'ReadWrite', 'None'); $s2 = Load; $s2.Save(); $lock.Close()
    Check ($s2.Unread -and $s2.PrivateMode -and [IO.File]::ReadAllText($ini) -ceq $was -and (Load).Speak) 'locked settings are kept'

    # Text a tool returned (a web page, say) can't make a session look busy
    $page = -join (1..300 | ForEach-Object { '{\"resumedAgentId\":\"a' + $_ + '\"} ' })
    [IO.File]::WriteAllText($p, '{"type":"user","timestamp":"' + [DateTime]::UtcNow.ToString('o') + '","message":{"role":"user","content":[{"tool_use_id":"t1","type":"tool_result","content":"' + $page + '"}]}}' + "`n" + '{"type":"assistant","message":{"stop_reason":"end_turn","content":[]}}' + "`n")
    Check ($pending.Invoke($null, @([object](Read-One $p))) -eq 0) 'text in a tool result counted as running helpers'

    # The state is found behind a last line of several MB, and in the same place however the log is cut
    $end = '{"type":"assistant","message":{"stop_reason":"end_turn","content":[]}}'
    [IO.File]::WriteAllText($p, $end + "`n" + '{"type":"api-request-blob","x":"' + ('y' * 3000000) + '"}' + "`n"); Check ($fsT.GetField('State').GetValue((Read-One $p)) -eq 'ended') 'a state behind a 3 MB line'
    $ask = '{"type":"assistant","message":{"stop_reason":"tool_use","content":[{"type":"tool_use","id":"t1","name":"mcp__ccd_turn__wrap_up","input":{"ask":"Which one?"}}]}}'
    [IO.File]::WriteAllText($p, '{"type":"user","message":{"content":"hi"}}' + "`n" + $ask + "`n" + '{"type":"attachment","x":"' + ('y' * 300000) + '"}' + "`n" + $end + "`n"); Check ($fsT.GetField('State').GetValue((Read-One $p)) -eq 'needs') 'a question 300 KB back'
    foreach ($c in @(('stop_sequence', '[{"type":"text","text":"x"}]', 'ended'), ('stop_sequence', '[{"type":"tool_use","id":"a","name":"Bash"}]', 'working'), ('tool_use', '[{"type":"text","text":"x"}]', 'working'))) {
        [IO.File]::WriteAllText($p, '{"type":"assistant","message":{"stop_reason":"' + $c[0] + '","content":' + $c[1] + '}}' + "`n"); Check ($fsT.GetField('State').GetValue((Read-One $p)) -eq $c[2]) "a reply that stops with $($c[0]) is $($c[2])" }

    # The fast search finds exactly what a plain one does
    $ft = $tt.GetNestedType('Finder', 'NonPublic'); $words = 'abcab', 'bcabca', 'cccccc'; $finder = $ft.GetConstructors()[0].Invoke((, [string[]]$words)); $in = $ft.GetMethod('In'); $wrong = 0
    for ($i = 0; $i -lt 3000; $i++) {
        $text = -join (1..($rnd.Next(0, 24)) | ForEach-Object { 'abc'[$rnd.Next(3)] }); $bytes = [Text.Encoding]::ASCII.GetBytes('ab' + $text + 'cab'); $plainHit = $false
        foreach ($w in $words) { if ($text.Contains($w)) { $plainHit = $true } }
        if ($in.Invoke($finder, @($bytes, 2, ($bytes.Length - 5))) -ne $plainHit) { $wrong++ }
    }
    Check ($wrong -eq 0) "the log search missed or made up $wrong of 3000"
}
finally { Remove-Item $dir -Recurse -Force -ErrorAction SilentlyContinue }
if ($script:fail -gt 0) { "$($script:fail) of $($script:checks) hostile-file checks failed"; exit 1 }
"All $($script:checks) hostile-file checks passed"
