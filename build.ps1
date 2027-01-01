# Builds dist\TaskAlert.exe with the C# compiler that ships with Windows. No SDK or Visual Studio needed.
#   powershell -ExecutionPolicy Bypass -File build.ps1
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$fw = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
if (-not (Test-Path "$fw\csc.exe")) { $fw = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319' }
$csc = "$fw\csc.exe"
if (-not (Test-Path $csc)) { throw "Can't find csc.exe from .NET Framework 4.x in $fw" }

$obj = Join-Path $root 'build'
$dist = Join-Path $root 'dist'
New-Item -ItemType Directory -Force $obj, $dist | Out-Null

$common = @('/nologo', '/target:winexe', '/optimize+', '/langversion:5', '/highentropyva+',
    '/r:System.Windows.Forms.dll', '/r:System.Drawing.dll', '/r:Accessibility.dll', '/r:System.Web.Extensions.dll', '/r:System.Management.dll', '/r:System.Security.dll',
    "/r:$fw\WPF\UIAutomationClient.dll", "/r:$fw\WPF\UIAutomationTypes.dll", "/r:$fw\WPF\WindowsBase.dll", "/r:$fw\WPF\System.Speech.dll")

# 0. The deck plugins: packed for the release page, and as source for "Set Up My Deck". To test them (needs Node.js): node tools\test-deck.js
foreach ($t in 'pack-decks.ps1', 'make-deckfiles.ps1') {
    & powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $root "tools\$t")
    if ($LASTEXITCODE -ne 0) { throw "$t failed" }
}
$src = @(Get-ChildItem (Join-Path $root 'src') -Filter *.cs | ForEach-Object FullName) + (Join-Path $obj 'DeckFiles.cs')

function Invoke-Csc([string[]]$extra) {
    & $csc @common @extra $src
    if ($LASTEXITCODE -ne 0) { throw "csc failed ($LASTEXITCODE)" }
}

# 1. A first build, only to draw the pet icon with the app's own drawing code.
$stage = Join-Path $obj ('stage-' + [guid]::NewGuid().ToString('N').Substring(0, 8) + '.exe')
Invoke-Csc @("/out:$stage")
$ico = Join-Path $root 'assets\TaskAlert.ico'
$preview = Join-Path $root 'assets\pets.png'
& powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $root 'tools\make-icon.ps1') -Exe $stage -Ico $ico -Preview $preview
$iconOk = $LASTEXITCODE -eq 0
Remove-Item (Join-Path $obj 'stage-*.exe') -ErrorAction SilentlyContinue
if (-not $iconOk) { throw "make-icon failed" }

# 2. The real build, with the icon.
$exe = Join-Path $dist 'TaskAlert.exe'
Invoke-Csc @("/out:$exe", "/win32icon:$ico")
$v = (Get-Item $exe).VersionInfo
"Built $exe  (version $($v.ProductVersion), $([int]((Get-Item $exe).Length / 1KB)) KB)"
"SHA256 $((Get-FileHash $exe -Algorithm SHA256).Hash)"
# Windows' memory protections must be on: high-entropy ASLR (0x20), ASLR (0x40) and DEP (0x100).
$b = [IO.File]::ReadAllBytes($exe)
$flags = [BitConverter]::ToUInt16($b, [BitConverter]::ToInt32($b, 0x3C) + 24 + 70)
if (($flags -band 0x160) -ne 0x160) { throw ("memory protections are missing (flags 0x{0:x})" -f $flags) }
"Memory protections on: ASLR, high-entropy ASLR, DEP"

# 3. The tests, side by side: made-up logs of both apps, what the pets do with them, broken and hostile files, and a check
# for anything that could go online or spy. Each has to say that it passed; silence isn't a pass.
$tests = @(
    @{ File = 'test-logs.ps1'; Says = 'All \d+ checks passed' },
    @{ File = 'test-chatgpt.ps1'; Says = 'All [\d,]+ .*passed' },
    @{ File = 'test-pets.ps1'; Says = 'All \d+ pet checks passed'; NoExe = $true },
    @{ File = 'test-hostile.ps1'; Says = 'All \d+ hostile-file checks passed' },
    @{ File = 'test-setup.ps1'; Says = 'All \d+ deck setup checks passed' },
    @{ File = 'check-offline.ps1'; Says = '(?s)Offline check passed.*Privacy check passed' })
foreach ($t in $tests) {
    $t.Out = Join-Path $obj ($t.File + '.txt')
    $line = '-NoProfile -ExecutionPolicy Bypass -File "' + (Join-Path $root "tools\$($t.File)") + '"'
    if (-not $t.NoExe) { $line += ' -Exe "' + $exe + '"' }
    $t.Run = Start-Process powershell -ArgumentList $line -NoNewWindow -PassThru -RedirectStandardOutput $t.Out -RedirectStandardError "$($t.Out).err"
    [void]$t.Run.Handle   # or its exit code is lost
}
$failed = @()
foreach ($t in $tests) {
    $t.Run.WaitForExit()
    $said = [IO.File]::ReadAllText($t.Out) + [IO.File]::ReadAllText("$($t.Out).err")
    $said.Trim()
    if ($t.Run.ExitCode -ne 0 -or $said -notmatch $t.Says) { $failed += $t.File }
    Remove-Item $t.Out, "$($t.Out).err"
}
if ($failed.Count) { throw "failed: $($failed -join ', ')" }
