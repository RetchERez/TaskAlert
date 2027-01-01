# Builds the app's own code together with tests\pets\PetTests.cs and runs it. Nothing shows on your screen, and your
# real settings and logs aren't used. Run by build.ps1 after each build.
param([string]$DeckOut)   # leaves a sample of the deck's file there
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$fw = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$exe = Join-Path ([IO.Path]::GetTempPath()) ('pet-tests-' + [guid]::NewGuid().ToString('N').Substring(0, 8) + '.exe')
$files = @(Get-ChildItem (Join-Path $root 'src') -Filter *.cs | ForEach-Object FullName) + (Join-Path $root 'build\DeckFiles.cs') + (Join-Path $root 'tests\pets\PetTests.cs')
& "$fw\csc.exe" /nologo /target:exe /langversion:5 /nowarn:1701 /main:TaskAlert.PetTests /out:$exe /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:Accessibility.dll `
    /r:System.Web.Extensions.dll /r:System.Management.dll /r:System.Security.dll "/r:$fw\WPF\UIAutomationClient.dll" "/r:$fw\WPF\UIAutomationTypes.dll" "/r:$fw\WPF\WindowsBase.dll" "/r:$fw\WPF\System.Speech.dll" $files
if ($LASTEXITCODE -ne 0) { 'the pet tests did not compile'; exit 1 }
try { if ($DeckOut) { & $exe $DeckOut } else { & $exe }; $code = $LASTEXITCODE } finally { Remove-Item $exe -ErrorAction SilentlyContinue }
exit $code
