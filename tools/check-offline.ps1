# A guard against anything slipping in, for people who read the source too; no scan can prove a program harmless.
# Fails if the program could go online: looks inside the built exe for Windows' and .NET's networking code, web
# addresses and unexpected DLLs, and at what the deck plugin loads. Checks the source's Process.Start calls too. Then proves the check works, on a small program
# that does go online. Also fails if it could spy: every Windows function it calls must be on the list below, and it
# may not look up hardware, take pictures of the screen, or read the clipboard. Run by build.ps1 and on GitHub for every change.
param([Parameter(Mandatory = $true)][string]$Exe)
$ErrorActionPreference = 'Stop'
$allowedAssemblies = 'mscorlib', 'System', 'System.Core', 'System.Drawing', 'System.Windows.Forms', 'System.Web.Extensions', 'System.Management',
    'System.Speech', 'System.Security', 'Accessibility', 'UIAutomationClient', 'UIAutomationTypes', 'WindowsBase'
$allowedDlls = 'kernel32.dll', 'user32.dll', 'shell32.dll', 'oleacc.dll', 'mscoree.dll'
$network = 'System.Net', 'System.ServiceModel', 'System.Runtime.Remoting', 'System.Messaging', 'System.IO.Pipes', 'WebClient', 'HttpClient', 'WebRequest', 'WebBrowser',
    'TcpClient', 'UdpClient', 'ws2_32', 'wininet', 'winhttp', 'urlmon', 'XMLHTTP', 'WinHttpRequest', 'InternetExplorer', 'ManagementScope', 'ConnectionOptions',
    'http://', 'https://', 'ftp://', 'powershell', 'bitsadmin', 'certutil', 'curl'

# The only Windows functions it may call: find Claude's window and read it, show it, draw the pets, and have one shortcut.
$allowedCalls = 'GetCurrentPackageFullName', 'Shell_NotifyIcon', 'Shell_NotifyIconGetRect', 'mouse_event', 'EnumWindows', 'GetWindowThreadProcessId',
    'GetClassName', 'GetWindowText', 'IsWindowVisible', 'IsIconic', 'GetForegroundWindow', 'GetWindowRect', 'DestroyIcon', 'SetProcessDPIAware',
    'OpenProcess', 'CloseHandle', 'QueryFullProcessImageName', 'SetForegroundWindow', 'ShowWindow', 'AccessibleObjectFromWindow', 'AccessibleChildren',
    'RegisterHotKey'   # asks Windows to say when the one shortcut you picked is pressed; it can't read other keys
$hidden = '^System\.(Reflection\.(Assembly|Module|Emit|AssemblyName)\b|Activator\.(?!CreateInstance$)|Type\.(GetType$|GetTypeFromCLSID)|AppDomain\.(Load|ExecuteAssembly|CreateInstance)|CodeDom\.|Runtime\.InteropServices\.Marshal\.(GetDelegateForFunctionPointer|BindToMoniker|GetActiveObject)|Media\.SoundPlayer\.set_SoundLocation|Xml\.)'
$spying = 'Clipboard', 'CopyFromScreen', 'NetworkInterface', 'MachineGuid', 'MachineName', 'SerialNumber', 'ManagementObjectSearcher', 'SecurityCenter', 'Win32_(?!Process\b)\w+'

function Get-Problems([string]$path) {
    $bytes = [IO.File]::ReadAllBytes($path)
    $program = [Reflection.Assembly]::Load($bytes)
    foreach ($t in $program.GetTypes()) {
        foreach ($m in $t.GetMethods([Reflection.BindingFlags]'Static,Instance,Public,NonPublic,DeclaredOnly')) {
            if ($m.Attributes -band [Reflection.MethodAttributes]::PinvokeImpl) {
                # Its real name and DLL, whatever the program calls it
                $d = [Runtime.InteropServices.DllImportAttribute][Attribute]::GetCustomAttribute($m, [Runtime.InteropServices.DllImportAttribute])
                if ($allowedCalls -cnotcontains $d.EntryPoint) { "calls the Windows function $($d.EntryPoint)" }
                if ($allowedDlls -notcontains $d.Value) { "calls into $($d.Value)" }
            }
        }
    }
    # Every .NET function it uses: none that load a file or address by name, or reach code this check can't see
    $module = $program.ManifestModule
    for ($i = 1; $i -lt 20000; $i++) {
        try { $u = $module.ResolveMember(0x0A000000 + $i) } catch [ArgumentOutOfRangeException] { break } catch { continue }
        $name = "$($u.DeclaringType.FullName).$($u.Name)"
        if ($name -match $hidden -or ($name -eq 'System.Media.SoundPlayer..ctor' -and "$u" -match 'String')) { "uses $name" }
    }
    foreach ($a in $program.GetReferencedAssemblies()) { if ($allowedAssemblies -notcontains $a.Name) { "uses the library $($a.Name)" } }
    $narrow = [Text.Encoding]::GetEncoding(28591).GetString($bytes)
    # .NET keeps text as two bytes a letter, starting at odd or even places
    $wide = [Text.Encoding]::Unicode.GetString($bytes) + "`n" + [Text.Encoding]::Unicode.GetString($bytes, 1, $bytes.Length - 1)
    foreach ($w in $network) {
        foreach ($t in $narrow, $wide) {
            if ($t.IndexOf($w, [StringComparison]::OrdinalIgnoreCase) -ge 0) { "contains '$w'"; break }
        }
    }
    # Text that starts like a network share: \\server\share (each text starts right after its length)
    foreach ($m in [regex]::Matches($wide, '(?<![\x20-\x7e])\\\\[A-Za-z0-9.]')) { "contains a network path"; break }
    foreach ($w in $spying) { foreach ($t in $narrow, $wide) { $hit = [regex]::Match($t, $w); if ($hit.Success) { "contains '$($hit.Value)'"; break } } }
    foreach ($m in [regex]::Matches($narrow, '(?i)[a-z0-9_]+\.dll')) { if ($allowedDlls -notcontains $m.Value) { "calls into $($m.Value)" } }
}

$problems = @(Get-Problems $Exe | Select-Object -Unique)
# Everything it can start, by file: a new one has to be looked at and added here.
$starts = foreach ($f in Get-ChildItem (Join-Path $PSScriptRoot '..\src') -Filter *.cs) { $n = [regex]::Matches([IO.File]::ReadAllText($f.FullName), 'Process\.Start\(|ProcessStartInfo\(').Count; if ($n) { "$($f.Name)=$n" } }
$starts = $starts -join ' '
# What it reaches by name instead of calling it directly: the Start menu shortcut, and three hidden parts of Windows Forms' tray icon
$all = -join (Get-ChildItem (Join-Path $PSScriptRoot '..\src') -Filter *.cs | ForEach-Object { [IO.File]::ReadAllText($_.FullName) })
$named = @([regex]::Matches($all, '(?:GetMethod|GetField|GetProperty|InvokeMember|GetTypeFromProgID)\("([\w.]+)"') | ForEach-Object { $_.Groups[1].Value })
$calls = [regex]::Matches($all, '\.(GetMethods?|GetFields?|GetPropert(y|ies)|GetMembers?|InvokeMember|GetTypeFromProgID)\(').Count
if ((($named | Sort-Object -Unique) -join ' ') -ne 'CreateShortcut Description IconLocation id Save ShowContextMenu TargetPath window WorkingDirectory WScript.Shell' -or $calls -ne $named.Count) { $problems += "reaches new things by name: $named ($calls calls)" }
# ChatGPT (a checked task link); the app itself, Explorer and the uninstaller's cleanup; Notepad; the settings folder; Windows' taskbar settings
if ($starts -ne 'ChatGptApp.cs=2 Installer.cs=4 Pets.cs=1 SettingsWindow.cs=3 WelcomeWindow.cs=1') { $problems += "starts other programs in new places: $starts" }
# The deck plugin: only Node's own modules, and only this computer
$js = [IO.File]::ReadAllText((Join-Path $PSScriptRoot '..\decks\app.js'))
foreach ($m in [regex]::Matches($js, "require\b(\('([^']+)'\))?")) { if ('net', 'fs', 'path', 'crypto', 'child_process' -cnotcontains $m.Groups[2].Value) { $problems += "plugin loads something else: $($js.Substring($m.Index, [Math]::Min(40, $js.Length - $m.Index)))" } }
if ([regex]::Matches($js, 'net\.connect\(').Count -ne 1 -or $js -match 'fetch\(|import\(|https?://|net\.(?!connect\()|new Socket|eval\(|Function\(|process\.binding' -or $js -notmatch "\['127\.0\.0\.1', 'localhost', '::1'\]\.includes\(HOST\)") { $problems += 'plugin may connect somewhere else' }

# Does the check notice a program that goes online?
$fw = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$bad = Join-Path ([IO.Path]::GetTempPath()) ('online-' + [guid]::NewGuid().ToString('N').Substring(0, 8))
[IO.File]::WriteAllText("$bad.cs", 'class P { static void Main() { new System.Net.WebClient().DownloadString("https://example.com"); } }')
& "$fw\csc.exe" /nologo /out:"$bad.exe" "$bad.cs"
$caught = @(Get-Problems "$bad.exe").Count
Remove-Item "$bad.cs", "$bad.exe" -ErrorAction SilentlyContinue
# ... and one that reads keys, the clipboard and the hardware?
[IO.File]::WriteAllText("$bad.cs", 'class P { [System.Runtime.InteropServices.DllImport("user32.dll")] static extern short GetAsyncKeyState(int k); static void Main() { GetAsyncKeyState(1); System.Windows.Forms.Clipboard.GetText(); System.Console.Write("Win32_BIOS" + System.Environment.MachineName); IsIconic(); System.Console.Write(@"\\server.invalid\share"); new System.Media.SoundPlayer("x"); } [System.Runtime.InteropServices.DllImport("kernel32.dll", EntryPoint = "GetTickCount")] static extern int IsIconic(); }')
& "$fw\csc.exe" /nologo /r:System.Windows.Forms.dll /out:"$bad.exe" "$bad.cs"
$spy = @(Get-Problems "$bad.exe") -join '; '
Remove-Item "$bad.cs", "$bad.exe" -ErrorAction SilentlyContinue
foreach ($w in 'GetAsyncKeyState', 'GetTickCount', 'Clipboard', 'Win32_BIOS', 'MachineName', 'network path', 'SoundPlayer') { if ($spy -notmatch $w) { "The privacy check itself is broken: it missed $w"; exit 1 } }
if ($caught -eq 0) { 'The offline check itself is broken: it missed a program that goes online'; exit 1 }

if ($problems.Count -gt 0) { 'OFFLINE CHECK FAILED:'; $problems | ForEach-Object { "  $_" }; exit 1 }
'Offline check passed: no networking code, web addresses or unexpected DLLs'
'Privacy check passed: no code for keys, clipboard, screenshots, hardware or network details'
