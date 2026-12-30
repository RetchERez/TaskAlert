# Checks how ChatGPT's tasks are read (src\ChatGptLogs.cs, src\ChatGptApp.cs), with made-up logs and databases only:
# the logs in tests\chatgpt\logs (what their # lines mean is in tests\chatgpt\Checks.cs), and many more made on the spot.
# Nothing of ChatGPT's own files is opened. -Exe can also be a dll built from just those two sources.
# With Python here the databases are made anew; otherwise the ones in tests\chatgpt\db are used.
param([Parameter(Mandatory = $true)][string]$Exe, [string]$Temp = [IO.Path]::GetTempPath())
$ErrorActionPreference = 'Stop'
$tests = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\tests\chatgpt'))
$asm = [Reflection.Assembly]::Load([IO.File]::ReadAllBytes((Resolve-Path $Exe).ProviderPath))
Add-Type -TypeDefinition ([IO.File]::ReadAllText("$tests\Checks.cs"))
$tmp = Join-Path (Resolve-Path $Temp).ProviderPath ('ta-test-' + [guid]::NewGuid().ToString('N').Substring(0, 8))
New-Item -ItemType Directory -Force $tmp | Out-Null
$fail = 1
try {
    $dbs = "$tests\db"
    if (Get-Command python -ErrorAction SilentlyContinue) {
        $made = "$tmp\db"
        try { & python "$tests\make-dbs.py" $made 2>$null | Out-Null; if ($LASTEXITCODE -eq 0) { $dbs = $made } } catch { }
    }
    if ($dbs -ne "$tests\db") { '  databases made with Python' } else { '  databases from tests\chatgpt\db' }
    $r = [Checks]::Run($asm, $tests, $dbs, $tmp)
    $fail = [int]$r[0]; $r | Select-Object -Skip 1
}
finally { Remove-Item $tmp -Recurse -Force -ErrorAction SilentlyContinue }
if ($fail -gt 0) { exit 1 }
