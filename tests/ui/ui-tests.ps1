# UI tests against the simulated keyboard. They run in Windows Sandbox, or on this desktop, and use the mouse and the keyboard at times.
# They never start the app without --simulate, so they cannot reach a real keyboard.
param(
    # Runs in Windows Sandbox. Its window opens on this desktop and may take the focus for a moment. Then it must stay open, but can be behind others. The script moves it off the screen, so that the mouse on this desktop stays where it is.
    [switch]$Sandbox,
    # For a run on this desktop: whoever uses this PC must have said that they are ready. No answer is not a yes.
    [switch]$DesktopIsFree,
    # Leaves out the tests that move the mouse or type (marked -RealInput). The window still opens and takes the focus.
    [switch]$NoInput,
    [string]$ArtifactDirectory = (Join-Path $PSScriptRoot "artifacts\$(Get-Date -Format 'yyyyMMdd-HHmmss')")
)

if ($Sandbox -eq $DesktopIsFree) {
    Write-Error 'Use -Sandbox, or run on this desktop: These tests open windows, take the focus and move the mouse. Say what they do and how long they take, wait until whoever uses this PC is ready, then add -DesktopIsFree.' -ErrorAction Continue
    exit 2
}

$ErrorActionPreference = 'Stop'
$env:WINAPP_CLI_TELEMETRY_OPTOUT = '1'
$env:MSBUILDDISABLENODEREUSE = '1'
$env:WINAPP_UI_WORKFLOW_ID = [guid]::NewGuid().ToString('N')
$project = Join-Path $PSScriptRoot '..\..\src\Tombo.App'
$results = [Collections.Generic.List[object]]::new()
$script:appPid = 0
$scope = @(if ($Sandbox) { '--on', 'sandbox' })
$script:hwnd = ''
$script:isBuilt = $false
$script:failures = 0
New-Item -ItemType Directory -Force $ArtifactDirectory | Out-Null

function Invoke-WinApp {
    param([string[]]$Arguments)
    # What follows "--" belongs to the app.
    $at = [Array]::IndexOf($Arguments, '--')
    $all = if ($at -lt 0) { $Arguments + $scope } else { $Arguments[0..($at - 1)] + $scope + $Arguments[$at..($Arguments.Count - 1)] }
    $output = @(& winapp @all)
    if ($LASTEXITCODE -ne 0) { throw "winapp $($Arguments -join ' ') failed. $($output -join ' ')" }
    $output
}

# Runs a block where the app is. It can't use anything from this script, and gets and returns only text.
function Invoke-There {
    param([scriptblock]$Script, [string[]]$Values = @())
    if (-not $Sandbox) { return & $Script @Values }
    $quoted = ($Values | ForEach-Object { "'" + $_.Replace("'", "''") + "'" }) -join ' '
    $text = "`$ErrorActionPreference = 'Stop'; `$ProgressPreference = 'SilentlyContinue'; [Console]::OutputEncoding = [Text.Encoding]::UTF8; & { $Script } $quoted"
    $output = @(& winapp target exec sandbox -- powershell.exe -NoProfile -NonInteractive -ExecutionPolicy Bypass -EncodedCommand ([Convert]::ToBase64String([Text.Encoding]::Unicode.GetBytes($text))))
    if ($LASTEXITCODE -ne 0) { throw "A step in the sandbox failed. $($output -join ' ')" }
    $output
}

function Test-AppRuns { (Invoke-There { param($id) [bool](Get-Process -Id $id -ErrorAction SilentlyContinue) } "$script:appPid") -eq 'True' }

# What tools/update-app.ps1 does before it updates the app.
function Send-QuitSignal {
    Invoke-There { param($id)
        $folder = Split-Path (Get-Process -Id $id).Path
        $package = Get-AppxPackage -Name 'Tombo*' | Where-Object { $_.InstallLocation -eq $folder }
        $signal = [Threading.EventWaitHandle]::OpenExisting("Local\$($package.PackageFamilyName).Quit.Simulated")
        [void]$signal.Set()
        $signal.Dispose()
    } "$script:appPid"
}

# The text of a file where the app is.
function Read-There { param([string]$Path) [Text.Encoding]::UTF8.GetString([Convert]::FromBase64String((Invoke-There { param($file) [Convert]::ToBase64String([IO.File]::ReadAllBytes($file)) } $Path))).TrimStart([char]0xfeff) }

# A new folder for files, where the app is.
function Get-FilesThere {
    if (-not $Sandbox) { return $ArtifactDirectory }
    Invoke-There { $folder = Join-Path $env:TEMP 'tombo-ui-tests'; [IO.Directory]::CreateDirectory($folder) | Out-Null; $folder }
}

# Copies a file from this PC to where the app is, in pieces because a command has a limited length. Returns its path there.
function Copy-There {
    param([string]$Path)
    if (-not $Sandbox) { return $Path }
    $there = Join-Path $script:filesThere (Split-Path $Path -Leaf)
    $bytes = [Convert]::ToBase64String([IO.File]::ReadAllBytes($Path))
    Invoke-There { param($file) [IO.File]::WriteAllText("$file.part", '') } $there
    for ($i = 0; $i -lt $bytes.Length; $i += 9000) {
        Invoke-There { param($file, $part) [IO.File]::AppendAllText("$file.part", $part) } @($there, $bytes.Substring($i, [Math]::Min(9000, $bytes.Length - $i)))
    }
    Invoke-There { param($file) [IO.File]::WriteAllBytes($file, [Convert]::FromBase64String([IO.File]::ReadAllText("$file.part"))) } $there
    $there
}

function Invoke-Ui { param([string[]]$Arguments) Invoke-WinApp (@('ui') + $Arguments + @('-a', "$script:appPid")) }

function Wait-Value {
    param([string]$Id, [string]$Value, [int]$Timeout = 5000, [switch]$Contains)
    Invoke-Ui (@('wait-for', $Id, '--value', $Value, '-t', "$Timeout") + @(if ($Contains) { '--contains' }))
}

function Test-UI {
    param([string]$Name, [scriptblock]$Script, [switch]$RealInput, [switch]$NeedsDotNet)
    # The command line tool needs .NET, which a new sandbox does not have. GitHub and this desktop have it.
    if ($NeedsDotNet -and $Sandbox -and (Invoke-There { Test-Path "$env:ProgramFiles\dotnet\dotnet.exe" }) -ne 'True') {
        $results.Add([ordered]@{ name = $Name; status = 'SKIP'; detail = 'The sandbox has no .NET. GitHub runs this one.' }); return
    }
    # Each of these leaves everything as it was, so that later tests work without it. The tray tests are last for that reason.
    if ($RealInput -and $NoInput) { $results.Add([ordered]@{ name = $Name; status = 'SKIP' }); return }
    try { & $Script | Out-Null; $results.Add([ordered]@{ name = $Name; status = 'PASS' }) }
    catch {
        $results.Add([ordered]@{ name = $Name; status = 'FAIL'; detail = "$_" })
        $script:failures++
        try {
            if (Test-AppRuns) {
                Save-Screenshot "failed-$script:failures" | Out-Null
                # A dialog left open would make every later test fail as well.
                try { Invoke-Ui @('wait-for', 'CloseButton', '-t', '500') | Out-Null; Invoke-Ui @('invoke', 'CloseButton') | Out-Null }
                catch { Send-Keys 'esc' | Out-Null } # a list or a menu
                # The view with Fn has other controls than the next test expects.
                Invoke-Ui @('invoke', 'MainLayer') | Out-Null
            }
        } catch { Write-Verbose "$_" }
    }
}

function Save-Screenshot {
    param([string]$Name)
    $path = Join-Path $ArtifactDirectory "$Name.png"
    Invoke-WinApp @('ui', 'screenshot', '-w', $script:hwnd, '--output', $path)
    if (-not (Test-Path $path)) { throw "No screenshot: $path" }
}

function Start-App {
    param([string]$Mode, [switch]$IsHidden)
    if ($Mode -notlike '--simulate*') { throw 'These tests only use the simulated keyboard.' }
    if (-not $script:isBuilt) {
        # Built here because a restore started inside winapp can hang when its output is captured.
        $build = @(& dotnet build $project --nologo -v q)
        if ($LASTEXITCODE -ne 0) { throw "The build failed. $($build -join " ")" }
    }
    $json = Invoke-WinApp (@("run", $project, "--no-build", "--no-restore", "--devtools", "off", "--detach", "--json", "--") + $Mode.Split(' '))
    $text = "`n" + ($json -join "`n")
    $script:appPid = [int]($text.Substring($text.IndexOf("`n{") + 1) | ConvertFrom-Json).ProcessId
    if ($script:appPid -le 0) { throw 'The app did not start.' }
    $script:isBuilt = $true
    if ($IsHidden) { return }
    Invoke-Ui @('wait-for', 'BackUpButton', '-t', '15000') | Out-Null
    $script:hwnd = [string](Get-AppWindow)[0].hwnd
}

function Get-AppWindow {
    @(Invoke-WinApp @('ui', 'list-windows', '--json') | ConvertFrom-Json) |
        ForEach-Object { $_ } | Where-Object { $_.processId -eq $script:appPid -and $_.title -eq 'Tombo' }
}

function Find-Node {
    param($Nodes, [scriptblock]$Match)
    foreach ($node in $Nodes) {
        if ($null -eq $node) { continue }
        if (& $Match $node) { $node }
        Find-Node $node.children $Match
    }
}

function Get-ShellNode {
    param([string]$ClassName, [scriptblock]$Match)
    $window = @(Invoke-WinApp @('ui', 'list-windows', '--json') | ConvertFrom-Json) | ForEach-Object { $_ } |
        Where-Object { $_.className -eq $ClassName } | Select-Object -First 1
    if (-not $window) { return }
    $tree = Invoke-WinApp @('ui', 'inspect', '-w', "$($window.hwnd)", '--depth', '12', '--json') | ConvertFrom-Json
    Find-Node @($tree.windows | ForEach-Object { $_.elements }) $Match | Select-Object -First 1 |
        Select-Object *, @{ n = 'windowHandle'; e = { $window.hwnd } }
}

# The icon is on the taskbar, or behind the "show hidden icons" arrow.
function Invoke-TrayIcon {
    param([switch]$Right)
    # A full-screen program in front would hide the taskbar.
    if (Get-AppWindow) { try { Invoke-Ui @('focus', 'RefreshButton') | Out-Null } catch { Write-Verbose "$_" } }
    $isIcon = { param($n) $n.name -like 'Tombo*' -and $n.name -notlike '*running window*' -and $n.type -eq 'Button' }
    # An auto-hidden taskbar has no buttons until the mouse reaches the screen edge.
    Invoke-There {
        Add-Type -AssemblyName System.Windows.Forms, System.Drawing
        $screen = [Windows.Forms.Screen]::PrimaryScreen.Bounds
        [Windows.Forms.Cursor]::Position = [Drawing.Point]::new($screen.Left + [int]($screen.Width / 2), $screen.Bottom - 1)
    }
    Start-Sleep -Milliseconds 1200
    $icon = Get-ShellNode 'Shell_TrayWnd' $isIcon
    if (-not $icon) {
        # The popup may still be open from the last test, and the arrow would close it.
        $icon = Get-ShellNode 'TopLevelWindowForOverflowXamlIsland' { param($n) (& $isIcon $n) -and -not $n.isOffscreen }
    }
    if (-not $icon) {
        $arrow = Get-ShellNode 'Shell_TrayWnd' { param($n) $n.name -like 'Show Hidden Icons*' }
        if (-not $arrow) { throw 'Neither the tray icon nor the hidden icons arrow was found.' }
        Invoke-WinApp @('ui', 'invoke', $arrow.selector, '-w', "$($arrow.windowHandle)") | Out-Null
        Start-Sleep -Milliseconds 700
        $icon = Get-ShellNode 'TopLevelWindowForOverflowXamlIsland' $isIcon
    }
    if (-not $icon) { throw 'The tray icon was not found.' }
    # The taskbar or its popup has to be in front before it can be clicked.
    try { Invoke-WinApp @('ui', 'focus', '-w', "$($icon.windowHandle)") | Out-Null } catch { Write-Verbose "$_" }
    try { Invoke-WinApp (@('ui', 'click', $icon.selector, '-w', "$($icon.windowHandle)") + @(if ($Right) { '--right' })) }
    catch {
        # winapp only clicks in the window in front, which the taskbar often isn't. Click where the icon is, if it really is there.
        Invoke-There {
            param($x, $y, $down, $up)
            Add-Type -AssemblyName System.Windows.Forms, System.Drawing, UIAutomationClient, UIAutomationTypes, WindowsBase
            if (-not ('TomboTests.Mouse' -as [type])) {
                Add-Type -Namespace TomboTests -Name Mouse -MemberDefinition '[DllImport("user32.dll")] public static extern void mouse_event(uint flags, uint x, uint y, uint data, UIntPtr extra);'
            }
            [Windows.Forms.Cursor]::Position = [Drawing.Point]::new([int]$x, [int]$y)
            Start-Sleep -Milliseconds 300
            $there = [Windows.Automation.AutomationElement]::FromPoint([Windows.Point]::new([int]$x, [int]$y)).Current.Name
            # Windows may only name the popup the icon is in.
            if ($there -notlike 'Tombo*' -and $there -ne 'System tray overflow window.') { throw "The tray icon is not where it should be: $there" }
            foreach ($flag in $down, $up) { [TomboTests.Mouse]::mouse_event([uint32]$flag, 0, 0, 0, [UIntPtr]::Zero); Start-Sleep -Milliseconds 50 }
        } (@("$([int]($icon.x + ($icon.width / 2)))", "$([int]($icon.y + ($icon.height / 2)))") + $(if ($Right) { '8', '16' } else { '2', '4' }))
    }
    Start-Sleep -Milliseconds 700
}

function Invoke-TrayMenu {
    param([string]$Item)
    Invoke-TrayIcon -Right
    Invoke-Ui @('invoke', $Item, '--type', 'MenuItem')
}

function Wait-AppExit {
    for ($i = 0; $i -lt 50; $i++) {
        if (-not (Test-AppRuns)) { return }
        Start-Sleep -Milliseconds 100
    }
    throw 'The app is still running.'
}

function Get-SimulatedBackup {
    Invoke-There { param($folder) (Get-ChildItem $folder -Filter '*.json' | Sort-Object LastWriteTime | Select-Object -Last 1).FullName } (Join-Path (Get-TempState) 'SimulatedBackups')
}

function Wait-Name { param([string]$Id, [string]$Name) Invoke-Ui @('wait-for', $Id, '-p', 'Name', '--value', $Name, '-t', '5000') }

function Wait-Enabled { param([string]$Id, [bool]$IsEnabled) Invoke-Ui @('wait-for', $Id, '-p', 'IsEnabled', '--value', "$IsEnabled", '-t', '5000') }

function Send-Keys { param([string]$Keys, [string]$Target) Invoke-Ui (@('send-keys', $Keys, '--via', 'send-input') + @(if ($Target) { '--target', $Target })) }

# Presses X and then Space as a keyboard does, with scan codes. The recorder goes by those, and winapp sends none.
function Send-XAndSpace {
    Invoke-There {
        param($handle)
        if (-not ('TomboTests.Keys' -as [type])) {
            Add-Type -Namespace TomboTests -Name Keys -MemberDefinition '[DllImport("user32.dll")] public static extern void keybd_event(byte key, byte scan, uint flags, UIntPtr extra); [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();'
        }
        if ([TomboTests.Keys]::GetForegroundWindow() -ne [IntPtr][long]$handle) { throw 'The app is not in front, so no key was pressed.' }
        foreach ($key in @(0x58, 0x2d), @(0x20, 0x39)) {
            foreach ($flags in 0, 2) { [TomboTests.Keys]::keybd_event($key[0], $key[1], $flags, [UIntPtr]::Zero); Start-Sleep -Milliseconds 60 }
        }
    } $script:hwnd
}

# Picks from a combo box.
function Select-Choice {
    param([string]$Id, [string]$Item)
    Invoke-Ui @('scroll-into-view', $Id)
    Invoke-Ui @('invoke', $Id)
    Start-Sleep -Milliseconds 300
    # A long list only has the items near its visible part. Typing a name goes there, and so do these keys.
    foreach ($keys in '', "text=$($Item.Replace(' ', '\s'))", 'end', 'home') {
        if ($keys) { Send-Keys $keys | Out-Null; Start-Sleep -Milliseconds 400 }
        try { Invoke-Ui @('invoke', $Item, '--type', 'ListItem'); Start-Sleep -Milliseconds 300; return } catch { $problem = $_ }
    }
    Send-Keys 'esc' | Out-Null
    throw $problem
}

# All text of the message on the left, or nothing when there is none.
function Get-Message {
    try { $tree = (Invoke-Ui @('inspect', 'BackupResult', '--depth', '5', '--json')) -join "`n" } catch { return '' }
    ([regex]::Matches($tree, '"name":\s*"((?:[^"\\]|\\.)*)"') | ForEach-Object { $_.Groups[1].Value }) -join ' | '
}

# Presses the button of the dialog and waits until the save has ended. The message of the save before must not count. Each names another backup or
# profile, so the text tells them apart. A save can be over before anyone could see its progress.
function Confirm-Save {
    param([string]$Message)
    $before = Get-Message
    Invoke-Ui @('invoke', 'PrimaryButton')
    $until = (Get-Date).AddSeconds(60)
    while (($now = Get-Message) -eq $before -or $now -notlike "*$Message*") {
        if ((Get-Date) -gt $until) { throw "No new message `"$Message`". It says: $now" }
        Start-Sleep -Milliseconds 300
    }
    Invoke-Ui @('wait-for', 'BackupProgress', '--gone', '-t', '10000')
    Wait-Enabled 'BackUpButton' $true
}

function Select-Profile { param([string]$Name) Invoke-Ui @('invoke', $Name, '--type', 'ListItem', '--root', 'ProfileList') }

function Set-WindowSize {
    param([int]$Width, [int]$Height)
    Invoke-There {
        param($handle, $width, $height)
        if (-not ('TomboTests.Native' -as [type])) {
            Add-Type -Namespace TomboTests -Name Native -MemberDefinition '[DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags); [DllImport("user32.dll")] public static extern uint GetDpiForWindow(IntPtr window);'
        }
        $window = [IntPtr][long]$handle
        $scale = [TomboTests.Native]::GetDpiForWindow($window) / 96
        [TomboTests.Native]::SetWindowPos($window, [IntPtr]::Zero, 0, 0, [int]([int]$width * $scale), [int]([int]$height * $scale), 0x16) | Out-Null
    } @($script:hwnd, "$Width", "$Height")
    Start-Sleep -Milliseconds 500
}

function Get-TempState {
    $name = ([xml](Get-Content (Join-Path $project 'Package.appxmanifest') -Raw)).Package.Identity.Name
    Invoke-There { param($package) Join-Path $env:LOCALAPPDATA "Packages\$((Get-AppxPackage $package).PackageFamilyName)\TempState" } $name
}

function Open-View { param([string]$Id) Invoke-Ui @('invoke', $Id) }

# Types a path into the app's own file dialog.
function Complete-FileDialog {
    param([string]$Path, [string]$Title, [string]$Box)
    $dialog = $null
    for ($i = 0; $i -lt 40 -and -not $dialog; $i++) {
        Start-Sleep -Milliseconds 250
        $dialog = @(Invoke-WinApp @('ui', 'list-windows', '--json') | ConvertFrom-Json) | ForEach-Object { $_ } |
            Where-Object { [string]$_.ownerHwnd -eq $script:hwnd -and $_.title -match $Title } | Select-Object -First 1
    }
    if (-not $dialog) { throw 'The file dialog did not open.' }
    if ($Title -eq 'Save') {
        # This dialog shows a name set with set-value, but saves under its own suggestion. Typed letters count, and these go only to its box.
        Invoke-WinApp @('ui', 'send-keys', $Path, '--verbatim', '--target', $Box, '-w', "$($dialog.hwnd)")
        Invoke-WinApp @('ui', 'wait-for', $Box, '--type', 'Edit', '--value', $Path, '-t', '5000', '-w', "$($dialog.hwnd)")
    }
    else { Invoke-WinApp @('ui', 'set-value', $Box, $Path, '--type', 'Edit', '-w', "$($dialog.hwnd)") }
    Invoke-WinApp @('ui', 'invoke', '1', '--type', 'Button', '-w', "$($dialog.hwnd)") # its Open or Save button
}

function Open-BackupFile { param([string]$Path) Invoke-Ui @('invoke', 'BackupsButton'); Invoke-Ui @('wait-for', 'BackupList', '-t', '5000'); Invoke-Ui @('invoke', 'OpenBackupButton'); Complete-FileDialog $Path 'Open' '1148' }

function Invoke-MoreMenu { param([string]$Id) Invoke-Ui @('invoke', 'MoreButton'); Start-Sleep -Milliseconds 400; Invoke-Ui @('invoke', $Id) }

# Runs the command line tool as an agent would: by the name that the app adds. Returns all it says, with its exit code.
function Invoke-Tool {
    param([string[]]$Arguments)
    (Invoke-There {
        $ErrorActionPreference = 'Continue' # what the tool says about a problem is not a failure of this step
        $said = & "$env:LOCALAPPDATA\Microsoft\WindowsApps\tombo-dev.exe" @args 2>&1 | ForEach-Object { "$_" }
        "$($said -join ' ') exit code $LASTEXITCODE"
    } $Arguments) -join ' '
}

# Starting the app a second time makes the copy that runs show its window.
function Show-App {
    # As the Start menu does it, but always with the simulated keyboard. Not with winapp, which ends the copy that runs.
    $name = ([xml](Get-Content (Join-Path $project 'Package.appxmanifest') -Raw)).Package.Identity.Name
    Invoke-There {
        param($package)
        Add-Type -TypeDefinition 'using System; using System.Runtime.InteropServices;
            [ComImport, Guid("2e941141-7f97-4756-ba1d-9decde894a3d"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
            public interface IActivator { [PreserveSig] int ActivateApplication([MarshalAs(UnmanagedType.LPWStr)] string app, [MarshalAs(UnmanagedType.LPWStr)] string arguments, int options, out uint process); }
            public static class Starter { public static int Start(string app, string arguments) { uint process; return ((IActivator)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("45BA127D-10A8-46EA-8AB7-56EA9078943C")))).ActivateApplication(app, arguments, 0, out process); } }'
        $answer = [Starter]::Start("$((Get-AppxPackage $package).PackageFamilyName)!App", '--simulate')
        if ($answer -ne 0) { throw "The app could not be started again: $answer" }
    } $name
    for ($i = 0; $i -lt 40; $i++) {
        if ($window = @(Get-AppWindow)[0]) { $script:hwnd = [string]$window.hwnd; return }
        Start-Sleep -Milliseconds 250
    }
    throw 'The window did not open.'
}

# Explorer opens it, because what a step in the sandbox starts itself ends with the step.
function Start-Game { Invoke-There { param($path) & explorer.exe $path; Start-Sleep -Seconds 1 } $game; Get-GameWindow | Out-Null }

function Stop-Game { Invoke-There { param($path) Get-Process winver -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $path } | Stop-Process -Force } $game }

function Get-GameWindow {
    for ($i = 0; $i -lt 40; $i++) {
        $window = @(Invoke-WinApp @('ui', 'list-windows', '--json') | ConvertFrom-Json) | ForEach-Object { $_ } | Where-Object { $_.processName -like 'winver*' } | Select-Object -First 1
        if ($window) { return $window }
        Start-Sleep -Milliseconds 250
    }
    throw 'The program that stands for a game did not open.'
}

function Set-GameInFront {
    for ($i = 0; $i -lt 8; $i++) {
        $window = Get-GameWindow
        if ($window.isForeground) { return }
        # Windows refuses a plain request from a program that isn't in front itself. Restoring a minimised window does it.
        Invoke-There {
            param($handle)
            Add-Type -Namespace TomboTests -Name Front -MemberDefinition '[DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr window, int how);'
            [void][TomboTests.Front]::ShowWindow([IntPtr][long]$handle, 6)
            Start-Sleep -Milliseconds 300
            [void][TomboTests.Front]::ShowWindow([IntPtr][long]$handle, 9)
        } "$($window.hwnd)"
        Start-Sleep -Milliseconds 250
    }
    throw 'The program that stands for a game did not come to the front.'
}

function Stop-App { Invoke-There { param($id) Stop-Process -Id $id -Force -ErrorAction SilentlyContinue } "$script:appPid"; Start-Sleep -Milliseconds 500 }

function Assert-DesktopIsFree {
    if (Get-Process LogonUI -ErrorAction SilentlyContinue) { throw 'The screen is locked.' }
    if ($Sandbox) { return } # its window can take the focus while it opens, then goes behind the one in use, even behind a game in full screen
    Add-Type -AssemblyName System.Windows.Forms
    $screen = [Windows.Forms.Screen]::PrimaryScreen.Bounds
    $front = @(& winapp ui list-windows --json | ConvertFrom-Json) | ForEach-Object { $_ } | Where-Object { $_.isForeground }
    if ($front -and $front.processName -ne 'explorer' -and $front.width -ge $screen.Width -and $front.height -ge $screen.Height) {
        throw "$($front.processName) is running full screen. Close it first: these tests open windows and use the mouse."
    }
}

function Get-Sandboxes { @((& wsb list --raw | ConvertFrom-Json).WindowsSandboxEnvironments | Where-Object { $_ } | ForEach-Object { $_.Id }) }

function Start-Sandbox {
    & winapp target snapshot sandbox | Out-Null
    if (-not (Get-Command wsb -ErrorAction SilentlyContinue)) { throw 'Windows Sandbox is not ready. "winapp target snapshot sandbox" says what is missing.' }
    if (Get-Sandboxes) { throw 'A sandbox is already open. It may be someone''s own, so close it first.' }
    $script:sandboxId = [guid]::NewGuid().ToString()
    $env:WINAPP_EXPECT_SANDBOX = $script:sandboxId # winapp then uses no other one
    & wsb start --id $script:sandboxId | Out-Null
    if ($LASTEXITCODE -ne 0) { throw 'The sandbox did not start.' }
    $script:startedSandbox = $true

    # Smart App Control can be on in a new sandbox, also when it is off on this PC, and blocks the app because it isn't signed. So it is turned
    # off there. Never do that on the PC: both commands go through "wsb exec" to the sandbox with this number.
    foreach ($command in 'reg.exe add HKLM\SYSTEM\CurrentControlSet\Control\CI\Policy /v VerifiedAndReputablePolicyState /t REG_DWORD /d 0 /f', 'citool.exe -r -json') {
        $answer = & wsb exec --id $script:sandboxId -r System -c $command --raw | Out-String
        if ($LASTEXITCODE -ne 0 -or ($answer | ConvertFrom-Json).ExitCode -ne 0) { throw "Smart App Control could not be turned off in the sandbox. $answer" }
    }
    Move-SandboxAway
}

# The sandbox's window is a remote desktop connection: when a program inside moves the pointer, it moves the one of this PC as well,
# but not while the window is off the screen. Clicks and screenshots inside still work there. A few pixels stay on the screen.
function Move-SandboxAway {
    & winapp target exec sandbox -- cmd.exe /c exit 0 | Out-Null # opens the window
    if ($LASTEXITCODE -ne 0) { throw 'The sandbox did not answer.' }
    Add-Type -AssemblyName System.Windows.Forms
    Add-Type -Namespace TomboTests -Name Windows -MemberDefinition @'
[System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)] public struct Rect { public int Left, Top, Right, Bottom; }
[DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr window, out Rect rect);
[DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);
'@
    $window = @(& winapp ui list-windows --json | ConvertFrom-Json) | ForEach-Object { $_ } | Where-Object { $_.processName -like 'WindowsSandbox*' } | Select-Object -First 1
    if (-not $window) { throw 'The window of the sandbox was not found.' }
    $handle = [IntPtr][long]$window.hwnd
    $rect = New-Object TomboTests.Windows+Rect
    [void][TomboTests.Windows]::GetWindowRect($handle, [ref]$rect)
    $left = [Windows.Forms.SystemInformation]::VirtualScreen.Right - 10
    [void][TomboTests.Windows]::SetWindowPos($handle, [IntPtr]::Zero, $left, $rect.Top, 0, 0, 0x15) # same size and order, and no focus
    [void][TomboTests.Windows]::GetWindowRect($handle, [ref]$rect)
    if ($rect.Left -lt $left) { throw "The window of the sandbox could not be moved off the screen. It is at $($rect.Left)." }
}

# Shared with the guided test, where someone types answers: these windows could take the focus. Each refuses to start while the other runs.
$reports = (New-Item -ItemType Directory -Force (Join-Path $PSScriptRoot '..\..\reports')).FullName
try { $only = [IO.FileStream]::new((Join-Path $reports 'running'), [IO.FileMode]::Create, [IO.FileAccess]::Write, [IO.FileShare]::None, 1, [IO.FileOptions]::DeleteOnClose) }
catch [IO.IOException] { Write-Error 'The guided test or another run of these tests is open. Wait until it is done.' -ErrorAction Continue; exit 2 }

try {
    Assert-DesktopIsFree
    if ($Sandbox) { Start-Sandbox }
    else {
        $state = Join-Path (Get-TempState) 'SimulatedState'
        if (Test-Path $state) { Get-ChildItem $state | Where-Object { $_.Name -like 'unfinished-save-*.json' -or $_.Name -eq 'games.json' } | Remove-Item }
    }
    Start-App '--simulate'
    $script:filesThere = Get-FilesThere
    Test-UI 'Shows the connection' {
        Wait-Value 'StatusTitle' 'Connected'
        Wait-Value 'StatusDetail' 'Simulated keyboard'
        Wait-Value 'FirmwareVersion' '2.0.70'
    }
    Test-UI 'Shows every profile name' {
        $tree = Invoke-WinApp @('ui', 'inspect', '-w', $script:hwnd, '--depth', '25', '--json') | ConvertFrom-Json
        $list = Find-Node @($tree.windows | ForEach-Object { $_.elements }) { param($n) $n.automationId -eq 'ProfileList' }
        $items = @(Find-Node @($list.children) { param($n) $n.type -eq 'ListItem' })
        if (($items.name -join '|') -ne 'Everyday, Active|Café 日本|Games') { throw "Found: $($items.name -join '|')" }
    }
    Test-UI 'Every control has its own AutomationId' {
        $tree = Invoke-WinApp @('ui', 'inspect', '-w', $script:hwnd, '--depth', '25', '--json') | ConvertFrom-Json
        $controls = @(Find-Node @($tree.windows | ForEach-Object { $_.elements }) {
            param($n) $n.type -match '^(Button|Edit|ComboBox|CheckBox)$' -and $n.name -notmatch 'Minimi[sz]e|Maximi[sz]e|Restore|^Close$|System'
        })
        if ($controls.Count -lt 62) { throw "Only $($controls.Count) controls were checked." }
        $missing = @($controls | Where-Object { -not $_.automationId })
        if ($missing.Count) { throw "Missing: $($missing.name -join ', ')" }
        if (@($controls.automationId | Sort-Object -Unique).Count -ne $controls.Count) { throw 'AutomationIds repeat.' }
    }
    Test-UI 'Lighting shows colours as text too' {
        Wait-Value 'ProfileTitle' 'Everyday'
        Wait-Value 'ProfileChanged' 'Last changed' -Contains
        Wait-Name 'Key26' 'W, #FF8000'
        Wait-Name 'Key20' 'Q, #2060FF'
        Save-Screenshot '01-lighting'
    }
    Test-UI 'Selecting a key shows its details' {
        Invoke-Ui @('invoke', 'Key26')
        Wait-Value 'DetailsTitle' 'W key'
        Invoke-Ui @('wait-for', 'Layer 1 (on top)', '-t', '3000')
    }
    Test-UI 'Key assignments' {
        Open-View 'AssignmentsView'
        Wait-Name 'Key57' 'Caps Lock, Esc / L Ctrl'
        Wait-Name 'Key14' 'K, Unknown'
        Invoke-Ui @('invoke', 'Key57')
        Wait-Value 'DetailsTitle' 'Caps Lock key'
        Invoke-Ui @('wait-for', '180 ms, or when another key is pressed', '-t', '3000')
        Save-Screenshot '02-assignments'
    }
    Test-UI 'Press distances' {
        Open-View 'PressView'
        Wait-Name 'Key4' 'A, 0.8 mm, RT 0.2, FlashTap'
        Invoke-Ui @('invoke', 'Key4')
        Wait-Value 'DetailsTitle' 'A key'
        Save-Screenshot '03-press'
    }
    Test-UI -RealInput 'Arrow keys move between keys' {
        Invoke-Ui @('send-keys', 'right', '--target', 'Key4', '--via', 'send-input')
        Invoke-Ui @('wait-for', 'Key22', '-p', 'HasKeyboardFocus', '--value', 'True', '-t', '3000')
        Invoke-Ui @('send-keys', 'space', '--via', 'send-input')
        Wait-Value 'DetailsTitle' 'S key'
    }
    Test-UI 'Only the unreadable part is missing' {
        Select-Profile 'Games'
        Wait-Value 'ProfileTitle' 'Games'
        Wait-Value 'ProfileChanged' 'No change time recorded'
        Invoke-Ui @('wait-for', 'File 28202 is another kind of file', '-t', '3000')
        Wait-Name 'Key4' 'A, ?, RT 0.2, FlashTap'
        Save-Screenshot '04-unreadable-part'
        Open-View 'LightingView'
        Wait-Name 'Key26' 'W, Unknown 1234'
        Wait-Name 'Key20' 'Q, #8000FF'
        Open-View 'AssignmentsView'
        Wait-Value 'AssignmentHelp' 'This profile can only be looked at.'
        Open-View 'LightingView'
    }
    Test-UI 'Long effect names' {
        Select-Profile 'Café 日本'
        Wait-Name 'Key30' '1, Colour wave'
        Save-Screenshot '05-long-names'
    }
    Test-UI 'Refresh reconnects' { Invoke-Ui @('invoke', 'RefreshButton'); Wait-Value 'StatusTitle' 'Connected' }
    Test-UI 'Back up shows progress' {
        Invoke-Ui @('invoke', 'BackUpButton')
        Invoke-Ui @('wait-for', 'BackupProgress', '-t', '3000')
        Save-Screenshot '06-backing-up'
    }
    Test-UI 'Back up shows the saved file' {
        Invoke-Ui @('wait-for', 'Backup saved', '-t', '30000')
        Invoke-Ui @('wait-for', 'BackupProgress', '--gone', '-t', '3000')
        Save-Screenshot '07-saved'
    }
    Test-UI 'The saved backup is complete' {
        $backup = Read-There (Get-SimulatedBackup) | ConvertFrom-Json
        if (@($backup.files.PSObject.Properties).Count -ne 51 -or @($backup.properties.PSObject.Properties).Count -ne 28) { throw 'Wrong contents.' }
    }
    Test-UI 'The backup is in the list' {
        Invoke-Ui @('invoke', 'BackupsButton')
        Invoke-Ui @('wait-for', 'BackupList', '-t', '5000')
        Invoke-Ui @('wait-for', 'Made by hand', '-t', '3000')
        Save-Screenshot '08-backups'
        Invoke-Ui @('invoke', 'OpenStoredButton')
        Wait-Value 'SourceTitle' 'Profiles in a backup'
        Invoke-Ui @('invoke', 'CloseBackupButton')
        Wait-Value 'SourceTitle' 'Profiles'
    }
    Test-UI 'A backup that does not name its layout lets you choose it' {
        $text = Read-There (Get-SimulatedBackup)
        $backup = $text | ConvertFrom-Json
        $layout = @($backup.properties.PSObject.Properties.Name | Where-Object { $_ -match '^(0x0*41|65)$' })
        if ($layout.Count -ne 1) { throw "Properties: $($backup.properties.PSObject.Properties.Name -join ', ')" }
        $backup.properties.PSObject.Properties.Remove($layout[0])
        $file = Join-Path $ArtifactDirectory 'no-layout.json'
        [IO.File]::WriteAllText($file, ($backup | ConvertTo-Json -Depth 20))
        Open-BackupFile (Copy-There $file)
        Wait-Value 'SourceTitle' 'Profiles in a backup'
        Invoke-Ui @('wait-for', 'Key100', '-t', '2000')
        Select-Choice 'LayoutChoice' 'ANSI (US) layout'
        Invoke-Ui @('wait-for', 'Key49', '-t', '3000')
        Invoke-Ui @('wait-for', 'Key100', '--gone', '-t', '3000')
        Save-Screenshot '08-ansi'
    }
    Test-UI 'Changes to a backup can only go to a file' {
        Open-View 'LightingView'
        Select-Profile 'Everyday'
        Invoke-Ui @('invoke', 'Key20')
        Invoke-Ui @('invoke', 'PaletteGreen')
        Wait-Name 'Key20' 'Q, #40FF00'
        Wait-Value 'SaveNote' 'Changes can be saved to a file.' -Contains
        Wait-Enabled 'SaveButton' $false
        Save-Screenshot '09-backup-edited'
    }
    Test-UI 'Closing an edited backup asks first' {
        Invoke-Ui @('invoke', 'CloseBackupButton')
        Invoke-Ui @('wait-for', 'CloseButton', '-t', '5000')
        Save-Screenshot '09-close-backup'
        Invoke-Ui @('invoke', 'CloseButton')
        Start-Sleep -Milliseconds 500
        Wait-Value 'SourceTitle' 'Profiles in a backup'
        Invoke-Ui @('invoke', 'CloseBackupButton')
        Invoke-Ui @('wait-for', 'PrimaryButton', '-t', '5000')
        Invoke-Ui @('invoke', 'PrimaryButton')
        Wait-Value 'SourceTitle' 'Profiles'
    }
    Test-UI -RealInput 'Ctrl+click adds a key' {
        Open-View 'LightingView'
        Select-Profile 'Everyday'
        Invoke-Ui @('focus', 'Key26')
        Invoke-Ui @('click', 'Key26')
        Wait-Value 'DetailsTitle' 'W key'
        # winapp's own '--modifiers ctrl' is so short that the app sees no Ctrl at all.
        $control = {
            param($flags)
            if (-not ('TomboTests.Keyboard' -as [type])) {
                Add-Type -Namespace TomboTests -Name Keyboard -MemberDefinition '[DllImport("user32.dll")] public static extern void keybd_event(byte key, byte scan, uint flags, UIntPtr extra);'
            }
            [TomboTests.Keyboard]::keybd_event(0x11, 0x1d, [uint32]$flags, [UIntPtr]::Zero)
        }
        try {
            Invoke-There $control '0'
            Start-Sleep -Milliseconds 200
            Invoke-Ui @('click', 'Key4')
            Start-Sleep -Milliseconds 200
        } finally { Invoke-There $control '2' }
        Wait-Value 'DetailsTitle' '2 keys'
    }
    Test-UI -RealInput 'Dragging selects keys' {
        Invoke-Ui @('drag', 'Key20', 'Key23')
        Wait-Value 'DetailsTitle' '5 keys'
        Save-Screenshot '10-drag'
    }
    Test-UI -RealInput 'Ctrl+A selects all keys, and Escape none' {
        Send-Keys 'ctrl+a' 'Key26'
        Wait-Value 'DetailsTitle' '62 keys'
        Send-Keys 'esc'
        Wait-Value 'DetailsTitle' 'Whole keyboard'
    }
    Test-UI 'The colour count follows, and a sixth colour stops saving' {
        Open-View 'LightingView'
        Select-Profile 'Everyday'
        Wait-Value 'ColourCount' '3 of 5 colours used'
        $colours = 'PaletteRed', 'PaletteOrange', 'PaletteYellow'
        $keys = 'Key8', 'Key21', 'Key20' # Key20 may still be selected, and choosing it first would take that away
        for ($i = 0; $i -lt 3; $i++) { Invoke-Ui @('invoke', $keys[$i]); Invoke-Ui @('invoke', $colours[$i]) }
        Wait-Value 'ColourCount' '6 of 5 colours used'
        Wait-Enabled 'SaveButton' $false
        Save-Screenshot '11-six-colours'
        Invoke-Ui @('invoke', 'UndoButton')
        Wait-Value 'ColourCount' '5 of 5 colours used'
        Wait-Enabled 'SaveButton' $true
    }
    Test-UI -RealInput 'Ctrl+Y and Ctrl+Z redo and undo' {
        Send-Keys 'ctrl+y' 'Key21'
        Wait-Value 'ColourCount' '6 of 5 colours used'
        Send-Keys 'ctrl+z' 'Key21'
        Wait-Value 'ColourCount' '5 of 5 colours used'
    }
    Test-UI 'Any colour can be picked' {
        Invoke-Ui @('invoke', 'Key28')
        Invoke-Ui @('invoke', 'OtherColour')
        Invoke-Ui @('wait-for', 'UseColourButton', '-t', '3000')
        Save-Screenshot '12-colour-picker'
        Invoke-Ui @('invoke', 'UseColourButton')
        Wait-Value 'SaveNote' 'not saved' -Contains
        Invoke-Ui @('invoke', 'UndoButton')
    }
    Test-UI 'An animated effect can be chosen' {
        Select-Choice 'LightingKind' 'Type ripple'
        Wait-Name 'Key26' 'W, Type ripple'
        Save-Screenshot '12-effect'
        Invoke-Ui @('invoke', 'UndoButton')
        Wait-Value 'ColourCount' '5 of 5 colours used'
    }
    Test-UI 'An effect on chosen keys leaves the others alone' {
        Invoke-MoreMenu 'DiscardButton'
        Wait-Value 'ColourCount' '3 of 5 colours used'
        Invoke-Ui @('invoke', 'Key26')
        Select-Choice 'KeyEffect' 'Colour pulse'
        Wait-Name 'Key26' 'W, Colour pulse'
        Wait-Value 'ColourCount' '4 of 5 colours and effects used'
        Wait-Value 'EffectTitle' 'Colour pulse on the selected key'
        Select-Choice 'EffectSpeed' 'Fast'
        Save-Screenshot '12-key-effect'
        Invoke-Ui @('invoke', 'Key4') # A keeps its colour
        Invoke-Ui @('wait-for', 'EffectTitle', '--gone', '-t', '3000')
        for ($i = 0; $i -lt 2; $i++) { Invoke-Ui @('invoke', 'UndoButton') }
        Wait-Value 'ColourCount' '3 of 5 colours used'
    }
    Test-UI 'One key can have a colour while an effect is on all others' {
        Select-Choice 'LightingKind' 'Rainbow wave'
        Wait-Value 'EffectTitle' 'Rainbow wave on all keys'
        Invoke-Ui @('invoke', 'Key26')
        Invoke-Ui @('invoke', 'PaletteRed')
        Wait-Value 'ColourCount' '2 of 5 colours and effects used'
        Wait-Name 'Key4' 'A, Rainbow wave'
        Save-Screenshot '12-effect-and-colour'
        for ($i = 0; $i -lt 2; $i++) { Invoke-Ui @('invoke', 'UndoButton') }
        Wait-Value 'ColourCount' '3 of 5 colours used'
        for ($i = 0; $i -lt 2; $i++) { Invoke-Ui @('invoke', ('Key20', 'Key8')[$i]); Invoke-Ui @('invoke', ('PaletteRed', 'PaletteOrange')[$i]) }
        Wait-Value 'ColourCount' '5 of 5 colours used'
    }
    Test-UI 'Discard can be undone' {
        Invoke-MoreMenu 'DiscardButton'
        Wait-Value 'ColourCount' '3 of 5 colours used'
        Invoke-Ui @('invoke', 'UndoButton')
        Wait-Value 'ColourCount' '5 of 5 colours used'
        Invoke-MoreMenu 'DiscardButton'
    }
    Test-UI 'Unknown actions keep the assignments as they are' {
        Open-View 'AssignmentsView'
        Invoke-Ui @('invoke', 'Key4')
        Wait-Value 'AssignmentHelp' 'key actions this app does not know' -Contains
    }
    Test-UI 'Assignments can be changed' {
        Select-Profile 'Café 日本'
        Invoke-Ui @('invoke', 'Key26')
        Select-Choice 'AssignmentKind' 'Tap and hold'
        Invoke-Ui @('wait-for', 'HoldMs', '-t', '3000')
        Save-Screenshot '12-tap-hold'
    }
    Test-UI 'Remap and Fn' {
        Select-Choice 'AssignmentKind' 'Sends something else'
        Select-Choice 'RemapSends' 'Esc'
        Wait-Name 'Key26' 'W, Esc'
        Save-Screenshot '13-remap'
        Invoke-Ui @('invoke', 'FnLayer')
        Wait-Name 'Key26' 'W with Fn, Profile 2, built in'
        Select-Choice 'WithFn' 'K'
        Wait-Name 'Key26' 'W with Fn, K, your own action'
        Wait-Value 'FnReplaced' 'will no longer switch to profile 2' -Contains
        Save-Screenshot '13-fn-own-action'
        Invoke-Ui @('invoke', 'FnTurnOff')
        Wait-Name 'Key26' 'W with Fn, turned off'
        Invoke-Ui @('invoke', 'FnReset')
        Wait-Name 'Key26' 'W with Fn, Profile 2, built in'
        Invoke-Ui @('invoke', 'Key10')
        Wait-Value 'AssignmentHelp' 'turn Game Mode on or off' -Contains
        Invoke-Ui @('invoke', 'Key10')
        Save-Screenshot '13-fn-layer'
        Invoke-Ui @('invoke', 'MainLayer')
        Invoke-Ui @('invoke', 'Key26')
        Wait-Name 'Key26' 'W, Esc'
    }
    Test-UI -RealInput 'Typing finds an item in a long list' {
        Select-Choice 'RemapSends' 'Volume up'
        Wait-Name 'Key26' 'W, Volume up'
        Invoke-Ui @('invoke', 'UndoButton')
        Wait-Name 'Key26' 'W, Esc'
    }
    Test-UI 'Tap Lock' {
        Invoke-Ui @('invoke', 'Key22')
        Wait-Value 'DetailsTitle' 'S key'
        Select-Choice 'AssignmentKind' 'Tap Lock'
        Wait-Name 'Key22' 'S, Tap lock'
        Save-Screenshot '13-tap-lock'
    }
    Test-UI 'A key can play a macro' {
        Invoke-Ui @('invoke', 'Key29')
        Wait-Value 'DetailsTitle' 'Z key'
        Select-Choice 'AssignmentKind' 'Macro'
        Wait-Name 'Key29' 'Z, Macro'
        Wait-Value 'MacroSteps' '50 ms' -Contains
        Save-Screenshot '13-macro'
    }
    Test-UI -RealInput 'A macro can be typed, and a wrong one is explained' {
        Invoke-Ui @('focus', 'MacroSteps')
        Send-Keys 'ctrl+a text=A\sdown' 'MacroSteps'
        Invoke-Ui @('focus', 'MacroWhileHeld')
        Invoke-Ui @('wait-for', 'EditProblem', '-t', '3000')
        Wait-Value 'MacroSteps' 'A down'
        Save-Screenshot '13-macro-refused'
        Invoke-Ui @('invoke', 'MacroWhileHeld')
        Invoke-Ui @('wait-for', 'EditProblem', '--gone', '-t', '3000')
        Wait-Value 'MacroSteps' '50 ms' -Contains
    }
    Test-UI -RealInput 'A macro can be recorded' {
        Invoke-Ui @('invoke', 'RecordMacro')
        Wait-Name 'RecordMacro' 'Stop recording'
        Send-XAndSpace
        Wait-Value 'MacroSteps' 'X down' -Contains
        Wait-Value 'MacroSteps' 'Space up' -Contains
        Save-Screenshot '13-recording'
        Invoke-Ui @('invoke', 'RecordMacro')
        Wait-Name 'RecordMacro' 'Record'
        Wait-Value 'MacroSteps' 'X down' -Contains
    }
    Test-UI 'A key can type text' {
        Invoke-Ui @('invoke', 'Key27')
        Wait-Value 'DetailsTitle' 'X key'
        Select-Choice 'AssignmentKind' 'Types text'
        Wait-Value 'TypedText' 'Hello'
        Save-Screenshot '13-text'
    }
    Test-UI 'A key can have several actions' {
        Invoke-Ui @('invoke', 'Key6')
        Wait-Value 'DetailsTitle' 'C key'
        Select-Choice 'AssignmentKind' 'Several actions'
        Invoke-Ui @('scroll-into-view', 'AddAction')
        Invoke-Ui @('invoke', 'AddAction')
        Select-Choice 'ActionSends2' 'K'
        Select-Choice 'ActionTo2' 'Deep release'
        Wait-Name 'Key6' 'C, 2 actions'
        Save-Screenshot '13-several-actions'
        Invoke-Ui @('scroll-into-view', 'ActionRemove2')
        Invoke-Ui @('invoke', 'ActionRemove2')
        Wait-Name 'Key6' 'C, 1 action'
        Save-Screenshot '13-one-action'
    }
    Test-UI 'Keyboard settings can be changed' {
        Invoke-Ui @('invoke', 'SettingsButton')
        Invoke-Ui @('wait-for', 'SettingsTitle', '-t', '3000')
        Save-Screenshot '21-settings'
        Invoke-Ui @('set-value', 'Brightness', '50')
        Wait-Value 'SettingsNote' '1 change not saved.'
        Invoke-Ui @('invoke', 'ScrollLockLight')
        Wait-Value 'SettingsNote' '2 changes not saved.'
        Invoke-Ui @('invoke', 'GameWinLock')
        Select-Choice 'GameFlashTapMode' 'Neither is sent'
        Invoke-Ui @('scroll-into-view', 'GameDistance')
        Invoke-Ui @('set-value', 'GameDistance', '1.2')
        Wait-Value 'SettingsNote' '6 changes not saved.'
        Save-Screenshot '21-settings-edited'
    }
    Test-UI -RealInput 'A number can be typed' {
        Invoke-Ui @('scroll-into-view', 'Brightness')
        foreach ($percent in 30, 50) {
            Invoke-Ui @('focus', 'InputBox', '--root', 'Brightness')
            Send-Keys "ctrl+a $percent enter"
            Invoke-Ui @('wait-for', 'InputBox', '--root', 'Brightness', '--value', "$percent", '-t', '5000')
        }
        Wait-Value 'SettingsNote' '6 changes not saved.'
    }
    Test-UI 'Settings are saved after asking' {
        Invoke-Ui @('invoke', 'SaveSettingsButton')
        Invoke-Ui @('wait-for', 'ChangeList', '-t', '3000')
        Invoke-Ui @('wait-for', 'UntriedNote', '--gone', '-t', '3000')
        Save-Screenshot '21-settings-dialog'
        Confirm-Save 'Settings saved'
        Wait-Enabled 'SaveSettingsButton' $false
        Save-Screenshot '21-settings-saved'
    }
    Test-UI 'The polling rate is saved and read again' {
        Select-Choice 'PollingRate' '8000 Hz'
        Invoke-Ui @('invoke', 'SaveSettingsButton')
        Invoke-Ui @('wait-for', 'ChangeList', '-t', '3000')
        Invoke-Ui @('wait-for', 'UntriedNote', '--gone', '-t', '3000')
        Confirm-Save 'Settings saved'
        Wait-Enabled 'SaveSettingsButton' $false
    }
    Test-UI 'The controller is turned on, with a warning' {
        Select-Choice 'ControllerType' 'Xbox controller'
        Wait-Value 'SettingsNote' '1 change not saved.'
        Invoke-Ui @('scroll-into-view', 'OtherKeysType')
        Save-Screenshot '22-controller-setting'
        Invoke-Ui @('invoke', 'SaveSettingsButton')
        Invoke-Ui @('wait-for', 'UntriedNote', '-t', '3000')
        Save-Screenshot '22-controller-dialog'
        Confirm-Save 'Settings saved'
        Wait-Enabled 'SaveSettingsButton' $false
    }
    Test-UI 'A profile is copied' {
        Select-Profile 'Everyday'
        Invoke-MoreMenu 'CopyProfileButton'
        Invoke-Ui @('wait-for', 'ChangeList', '-t', '3000')
        Invoke-Ui @('wait-for', 'UntriedNote', '--gone', '-t', '3000')
        Save-Screenshot '22-copy-dialog'
        Confirm-Save 'Profile created'
        Wait-Value 'ProfileTitle' 'Everyday 2'
        Save-Screenshot '22-copied'
    }
    Test-UI 'The profile in use is not deleted' {
        Select-Profile 'Everyday, Active'
        Invoke-MoreMenu 'DeleteProfileButton'
        Invoke-Ui @('wait-for', 'Not possible now', '--type', 'Text', '-t', '3000')
        Save-Screenshot '22-delete-refused'
        Invoke-Ui @('invoke', 'CloseButton')
    }
    Test-UI 'Another profile is chosen for the keyboard' {
        Select-Profile 'Everyday, Active'
        Wait-Enabled 'UseProfileButton' $false
        Wait-Enabled 'MoveUpButton' $false
        Select-Profile 'Games'
        Invoke-Ui @('invoke', 'UseProfileButton')
        Invoke-Ui @('wait-for', 'ChangeList', '-t', '3000')
        Save-Screenshot '31-use-dialog'
        Confirm-Save 'Profile switched'
        Invoke-Ui @('wait-for', 'Games, Active', '-t', '3000')
        Save-Screenshot '31-used'
    }
    Test-UI 'A profile moves and the same one stays in use' {
        Select-Profile 'Games, Active'
        Invoke-Ui @('invoke', 'MoveUpButton')
        Invoke-Ui @('wait-for', 'ChangeList', '-t', '3000')
        Save-Screenshot '32-move-dialog'
        Confirm-Save 'Profile moved'
        Wait-Value 'ProfileTitle' 'Games'
        Invoke-Ui @('wait-for', 'Games, Active', '-t', '3000')
        Save-Screenshot '32-moved'
        Invoke-Ui @('invoke', 'MoveDownButton')
        Confirm-Save 'Profile moved'
        Select-Profile 'Everyday'
        Invoke-Ui @('invoke', 'UseProfileButton')
        Confirm-Save 'Profile switched'
        Invoke-Ui @('wait-for', 'Everyday, Active', '-t', '3000')
    }
    Test-UI 'A profile is deleted after asking' {
        Select-Profile 'Everyday 2'
        Invoke-MoreMenu 'DeleteProfileButton'
        Invoke-Ui @('wait-for', 'ChangeList', '-t', '3000')
        Save-Screenshot '22-delete-dialog'
        Confirm-Save 'Profile deleted'
        Invoke-Ui @('wait-for', 'Everyday 2', '--type', 'ListItem', '--gone', '-t', '3000')
        Save-Screenshot '22-deleted'
    }
    Test-UI 'Choosing a profile leaves the settings' {
        Invoke-Ui @('invoke', 'SettingsButton')
        Invoke-Ui @('wait-for', 'SettingsTitle', '-t', '3000')
        Select-Profile 'Café 日本, Edited'
        Wait-Value 'ProfileTitle' 'Café 日本'
    }
    Test-UI -RealInput 'Clicking the profile that is already selected leaves the settings' {
        Invoke-Ui @('invoke', 'SettingsButton')
        Invoke-Ui @('wait-for', 'SettingsTitle', '-t', '3000')
        Invoke-Ui @('click', 'Café 日本, Edited', '--type', 'ListItem', '--root', 'ProfileList')
        Invoke-Ui @('wait-for', 'SettingsTitle', '--gone', '-t', '3000')
    }
    Test-UI 'A press distance can be changed' {
        Open-View 'PressView'
        Invoke-Ui @('invoke', 'Key20')
        Wait-Value 'DetailsTitle' 'Q key'
        Invoke-Ui @('set-value', 'PressDistance', '1.2')
        Wait-Name 'Key20' 'Q, 1.2 mm'
        Save-Screenshot '14-press-edited'
    }
    Test-UI -RealInput 'Press distances can be changed for several keys' {
        Invoke-Ui @('drag', 'Key20', 'Key8')
        Wait-Value 'DetailsTitle' '3 keys'
        Invoke-Ui @('focus', 'InputBox', '--root', 'PressDistance')
        Send-Keys 'ctrl+a 1.3 enter'
        Wait-Name 'Key20' 'Q, 1.3 mm'
        Wait-Name 'Key8' 'E, 1.3 mm'
        Invoke-Ui @('invoke', 'UndoButton')
        Wait-Name 'Key20' 'Q, 1.2 mm'
    }
    Test-UI 'Rapid Trigger' {
        Invoke-Ui @('invoke', 'Key8')
        Wait-Value 'DetailsTitle' 'E key'
        Invoke-Ui @('invoke', 'RapidTrigger')
        Wait-Enabled 'RapidPress' $true
        Invoke-Ui @('set-value', 'RapidPress', '0.5')
        Invoke-Ui @('wait-for', '0.5 mm', '-t', '3000')
        Save-Screenshot '14-rapid-trigger'
    }
    Test-UI 'FlashTap' {
        Invoke-Ui @('invoke', 'Key7')
        Invoke-Ui @('wait-for', 'On, paired with A', '-t', '3000')
        Invoke-Ui @('scroll-into-view', 'FlashTap')
        Invoke-Ui @('invoke', 'FlashTap')
        Invoke-Ui @('wait-for', 'Off, paired with A', '-t', '3000')
        Save-Screenshot '14-flashtap'
    }
    Test-UI 'Other settings are tried on a moving key' {
        Open-View 'LiveView'
        Invoke-Ui @('invoke', 'Key26')
        Invoke-Ui @('wait-for', 'LiveDepth', '-t', '3000')
        Invoke-Ui @('set-value', 'LivePress', '1')
        Invoke-Ui @('set-value', 'LiveDepth', '1.5')
        Wait-Value 'LiveStatus' '1.5 mm. Pressed.' -Contains
        Invoke-Ui @('set-value', 'LiveDepth', '0')
        Wait-Value 'LiveStatus' '0.0 mm. Not pressed. It is pressed at 1.0 mm.'
        Invoke-Ui @('invoke', 'LiveRapidTrigger')
        Select-Choice 'LiveSource' 'Small moves while it is down'
        Start-Sleep -Seconds 4
        Save-Screenshot '23-live'
        Invoke-Ui @('invoke', 'LiveUse')
        Wait-Enabled 'LiveUse' $false
        Invoke-Ui @('invoke', 'UndoButton')
        Wait-Enabled 'LiveUse' $true
    }
    Test-UI 'Both keys of a FlashTap pair are tried together' {
        Invoke-Ui @('invoke', 'Key4')
        Invoke-Ui @('wait-for', 'LivePairMode', '-t', '3000')
        Select-Choice 'LivePairMode' 'Neither is sent'
        Select-Choice 'LiveSource' 'A slow press'
        Start-Sleep -Seconds 5
        Save-Screenshot '23-live-pair'
        Select-Choice 'LiveSource' 'The keyboard'
        Wait-Value 'LiveSourceText' 'Press A and D on the keyboard.' -Contains
        Wait-Value 'LiveStatus' 'Pressed.' -Contains
        Save-Screenshot '23-live-keyboard'
        Select-Choice 'LiveSource' 'The slider'
    }
    Test-UI 'A key is put on the controller' {
        Open-View 'ControllerView'
        Invoke-Ui @('invoke', 'Key26')
        Select-Choice 'ControllerTarget' 'Left stick up'
        Wait-Name 'Key26' 'W, Left stick up'
        Wait-Value 'ControllerMode' 'The keyboard is a controller now.' -Contains
        Select-Choice 'ControllerCurve' 'Custom'
        Invoke-Ui @('invoke', 'AddPoint')
        Invoke-Ui @('wait-for', 'PointRemove2', '-t', '3000')
        Invoke-Ui @('scroll-into-view', 'AddPoint')
        Wait-Value 'ControllerDepth' 'mm down' -Contains
        Save-Screenshot '24-controller-curve'
        foreach ($i in 1..3) { Invoke-Ui @('invoke', 'UndoButton') }
        Wait-Name 'Key26' 'W'
        Invoke-Ui @('scroll-into-view', 'ControllerTarget')
        Save-Screenshot '24-controller'
    }
    Test-UI 'Rename' {
        Invoke-Ui @('invoke', 'RenameButton')
        Invoke-Ui @('wait-for', 'NameBox', '-t', '3000')
        Invoke-Ui @('set-value', 'NameBox', 'Renamed')
        Invoke-Ui @('invoke', 'UseNameButton')
        Wait-Value 'ProfileTitle' 'Renamed'
        Invoke-Ui @('wait-for', 'Renamed, Edited', '--type', 'ListItem', '-t', '3000')
    }
    Test-UI 'A profile file is saved and opened again' {
        $script:profileFile = Join-Path $script:filesThere 'profile.json'
        Invoke-MoreMenu 'SaveProfileButton'
        Complete-FileDialog $script:profileFile 'Save' '1001'
        Invoke-Ui @('wait-for', 'Profile file saved', '-t', '5000')
        $saved = Read-There $script:profileFile | ConvertFrom-Json
        if ($saved.format -ne 'tombo-profile' -or $saved.version -ne 1 -or $saved.name -ne 'Renamed') { throw 'Wrong contents.' }
        Invoke-MoreMenu 'DiscardButton'
        Wait-Value 'ProfileTitle' 'Café 日本'
        Invoke-MoreMenu 'OpenProfileButton'
        Complete-FileDialog $script:profileFile 'Open' '1148'
        Wait-Value 'ProfileTitle' 'Renamed'
    }
    Test-UI 'A Corsair profile file is saved and opened again' {
        $corsairFile = Join-Path $script:filesThere 'profile.cprofile'
        Invoke-MoreMenu 'SaveCorsairButton'
        Complete-FileDialog $corsairFile 'Save' '1001'
        Invoke-Ui @('wait-for', 'Corsair profile file saved', '-t', '5000')
        $saved = Read-There $corsairFile | ConvertFrom-Json
        if ($saved.pid -ne '2b31' -or $saved.profileName -ne 'Renamed') { throw 'Wrong contents.' }
        Invoke-MoreMenu 'DiscardButton'
        Invoke-MoreMenu 'OpenProfileButton'
        Complete-FileDialog $corsairFile 'Open' '1148'
        Wait-Value 'ProfileTitle' 'Renamed'
    }
    Test-UI 'Changes are listed before saving, and Cancel saves nothing' {
        Invoke-Ui @('invoke', 'SaveButton')
        Invoke-Ui @('wait-for', 'ChangeList', '-t', '3000')
        Invoke-Ui @('wait-for', 'UntriedNote', '--gone', '-t', '3000')
        Save-Screenshot '15-changes'
        Invoke-Ui @('invoke', 'CloseButton')
        Start-Sleep -Milliseconds 500
        Wait-Value 'SaveNote' 'not saved' -Contains
    }
    Test-UI 'Saving works and the keyboard then holds the new version' {
        Invoke-Ui @('invoke', 'SaveButton')
        Invoke-Ui @('wait-for', 'ChangeList', '-t', '3000')
        Invoke-Ui @('invoke', 'PrimaryButton')
        # The save only takes a few seconds, and each of these takes about one in the sandbox.
        Wait-Enabled 'RefreshButton' $false
        Save-Screenshot '16-saving'
        Invoke-Ui @('wait-for', 'Profile saved', '-t', '60000')
        Wait-Value 'ProfileTitle' 'Renamed'
        Wait-Enabled 'SaveButton' $false
        Wait-Enabled 'UndoButton' $false
        Invoke-Ui @('invoke', 'RefreshButton')
        Wait-Value 'StatusTitle' 'Connected'
        Wait-Value 'ProfileTitle' 'Renamed'
        Wait-Value 'ProfileChanged' 'Last changed' -Contains
        Save-Screenshot '17-saved-profile'
    }
    Test-UI 'After a cut-off save the old version can be put back' {
        # As if the last save had been cut off after the new version was in place.
        $state = Join-Path (Get-TempState) 'SimulatedState'
        $mark = @{ ProfileId = 28100; BackupPath = Get-SimulatedBackup; StartedAt = '2026-01-01T10:00:00+00:00' } | ConvertTo-Json
        Invoke-There { param($folder, $text) [IO.Directory]::CreateDirectory($folder) | Out-Null; [IO.File]::WriteAllText((Join-Path $folder 'unfinished-save-28100.json'), $text) } @($state, $mark)
        Invoke-Ui @('invoke', 'RefreshButton')
        Invoke-Ui @('wait-for', 'Renamed, Save cut off', '--type', 'ListItem', '-t', '5000')
        Save-Screenshot '17-cut-off'
        Invoke-Ui @('invoke', 'LoadOldButton')
        Invoke-Ui @('wait-for', 'ChangeList', '-t', '5000')
        Save-Screenshot '17-put-back'
        Invoke-Ui @('invoke', 'PrimaryButton')
        Invoke-Ui @('wait-for', 'BackupProgress', '-t', '3000')
        Wait-Enabled 'BackUpButton' $false
        Invoke-Ui @('wait-for', 'Profile saved', '-t', '60000')
        Wait-Value 'ProfileTitle' 'Café 日本'
        Invoke-Ui @('wait-for', 'LoadOldButton', '--gone', '-t', '3000')
        Save-Screenshot '17-restored'
    }
    Test-UI 'Small window' {
        Set-WindowSize 900 640
        foreach ($view in 'LightingView', 'AssignmentsView', 'PressView', 'LiveView', 'ControllerView') { Open-View $view; Start-Sleep -Milliseconds 300; Save-Screenshot "18-small-$view" }
        Open-View 'AssignmentsView'
        $tree = Invoke-WinApp @('ui', 'inspect', '-w', $script:hwnd, '--depth', '25', '--json') | ConvertFrom-Json
        $last, $layer = foreach ($id in 'ControllerView', 'MainLayer') { Find-Node @($tree.windows | ForEach-Object { $_.elements }) { param($n) $n.automationId -eq $id } | Select-Object -First 1 }
        if (-not $last -or -not $layer -or ($layer.y -lt $last.y + $last.height -and $layer.x -lt $last.x + $last.width)) { throw 'The choice of the layer covers a view.' }
        Invoke-Ui @('invoke', 'CloseResultButton')
        Invoke-Ui @('wait-for', 'BackupResult', '--gone', '-t', '3000')
        Save-Screenshot '18-small-closed'
        $tree = Invoke-WinApp @('ui', 'inspect', '-w', $script:hwnd, '--depth', '25', '--json') | ConvertFrom-Json
        $list = Find-Node @($tree.windows | ForEach-Object { $_.elements }) { param($n) $n.automationId -eq 'ProfileList' }
        $seen = @(Find-Node @($list.children) { param($n) $n.type -eq 'ListItem' -and -not $n.isOffscreen })
        Set-WindowSize 1260 860
        if ($seen.Count -lt 3) { throw "Only $($seen.Count) profiles are in view." }
    }
    Test-UI 'An update asks about unsaved changes before the app quits' {
        Open-View 'LightingView'
        Select-Profile 'Everyday'
        Invoke-Ui @('invoke', 'Key21')
        Invoke-Ui @('invoke', 'PaletteGreen')
        Wait-Value 'SaveNote' '1 change not saved.'
        foreach ($time in 1, 2) { # it can be asked again after a no
            Send-QuitSignal
            Invoke-Ui @('wait-for', 'CloseButton', '-t', '5000')
            Invoke-Ui @('invoke', 'CloseButton')
            Start-Sleep -Milliseconds 500
        }
        Wait-Value 'SaveNote' '1 change not saved.'
        Invoke-Ui @('invoke', 'UndoButton')
    }
    Test-UI 'Closing keeps the app in the tray' {
        Invoke-WinApp @('ui', 'invoke', 'Close', '--type', 'Button', '--root', 'AppWindow Custom Title Bar', '-w', $script:hwnd)
        Start-Sleep -Milliseconds 500
        if (-not (Test-AppRuns)) { throw 'The app quit.' }
        if (Get-AppWindow) { throw 'The window is still visible.' }
    }
    Test-UI -RealInput 'Clicking the tray icon opens the window' {
        Invoke-TrayIcon
        if (-not (Get-AppWindow)) { throw 'The window did not open.' }
    }
    Test-UI -RealInput 'Tray menu: Back up' {
        Invoke-TrayMenu 'Back up'
        Invoke-Ui @('wait-for', 'BackupProgress', '-t', '3000')
        Invoke-Ui @('wait-for', 'Backup saved', '-t', '30000')
    }
    Test-UI -RealInput 'Tray menu: Open' {
        Invoke-WinApp @('ui', 'invoke', 'Close', '--type', 'Button', '--root', 'AppWindow Custom Title Bar', '-w', $script:hwnd)
        Invoke-TrayMenu 'Open'
        Start-Sleep -Milliseconds 500
        if (-not (Get-AppWindow)) { throw 'The window did not open.' }
    }
    Test-UI -RealInput 'Tray menu: Quit asks about unsaved changes' {
        Open-View 'LightingView'
        Select-Profile 'Everyday'
        Invoke-Ui @('invoke', 'Key20')
        Invoke-Ui @('invoke', 'PaletteGreen')
        Invoke-TrayMenu 'Quit'
        Invoke-Ui @('wait-for', 'CloseButton', '-t', '5000')
        Save-Screenshot '19-quit'
        Invoke-Ui @('invoke', 'CloseButton')
        Start-Sleep -Milliseconds 500
        Wait-Value 'SaveNote' '1 change not saved.'
        Invoke-Ui @('invoke', 'UndoButton')
    }
    Test-UI -RealInput 'Tray menu: Quit during a backup ends the app' {
        Invoke-Ui @('invoke', 'BackUpButton')
        Invoke-TrayMenu 'Quit'
        Wait-AppExit
    }
    Stop-App

    Start-App '--simulate=missing'
    Test-UI 'Missing keyboard is explained' {
        Wait-Value 'StatusTitle' 'Not connected'
        Invoke-Ui @('wait-for', 'BackUpButton', '-p', 'IsEnabled', '--value', 'False', '-t', '3000')
        Save-Screenshot '24-not-connected'
    }
    Test-UI 'A saved backup opens without a keyboard' {
        Open-BackupFile (Get-SimulatedBackup)
        Wait-Value 'SourceTitle' 'Profiles in a backup'
        Wait-Value 'ProfileTitle' 'Everyday'
        Wait-Name 'Key26' 'W, #FF8000'
        Save-Screenshot '25-opened-backup'
    }
    Test-UI 'A damaged file is explained and changes nothing' {
        $bad = Join-Path $ArtifactDirectory 'not-a-backup.json'
        '{ "format": "something else" }' | Out-File $bad -Encoding ascii
        Open-BackupFile (Copy-There $bad)
        Invoke-Ui @('wait-for', 'This file is not a Tombo backup.', '-t', '5000')
        Wait-Value 'ProfileTitle' 'Everyday'
    }
    Test-UI 'Closing the backup goes back to the keyboard' {
        Invoke-Ui @('invoke', 'CloseBackupButton')
        Invoke-Ui @('wait-for', 'NoProfile', '-t', '3000')
    }
    Test-UI 'An update can make the app quit' {
        Send-QuitSignal
        Wait-AppExit
    }
    Stop-App

    Start-App '--simulate=freeze'
    Test-UI 'A keyboard that freezes during a save is explained' {
        Wait-Value 'ProfileTitle' 'Everyday'
        Select-Profile 'Café 日本'
        Open-View 'AssignmentsView'
        Invoke-Ui @('invoke', 'Key26')
        Select-Choice 'AssignmentKind' 'Tap and hold'
        Invoke-Ui @('invoke', 'SaveButton')
        Invoke-Ui @('wait-for', 'ChangeList', '-t', '3000')
        Invoke-Ui @('invoke', 'PrimaryButton')
        Invoke-Ui @('wait-for', 'The save was cut off', '-t', '60000')
        Wait-Value 'StatusTitle' 'The keyboard is stuck'
        Save-Screenshot '19-stuck'
    }
    Test-UI 'After a cut-off save the version from the backup is offered' {
        Invoke-Ui @('invoke', 'RefreshButton')
        Wait-Value 'StatusTitle' 'Connected'
        Invoke-Ui @('wait-for', 'The save was cut off', '--gone', '-t', '3000')
        Select-Profile 'Café 日本, Edited, Save cut off'
        Invoke-Ui @('wait-for', 'The last save did not finish', '-t', '3000')
        Save-Screenshot '20-unfinished'
        Invoke-Ui @('invoke', 'LoadOldButton')
        Invoke-Ui @('wait-for', 'LoadOldButton', '--gone', '-t', '3000')
    }
    Stop-App

    Start-App '--simulate=vanguard'
    Test-UI 'A Vanguard is shown with its own keys' {
        Wait-Value 'StatusTitle' 'Connected'
        Wait-Value 'StatusDetail' 'never tried on a real Vanguard Pro 96' -Contains
        Wait-Value 'ProfileTitle' 'Everyday'
        Invoke-Ui @('invoke', 'Key88') # Num Enter, two rows high
        Save-Screenshot '40-vanguard'
        Open-View 'PressView'
        Save-Screenshot '41-vanguard-press'
        Invoke-Ui @('wait-for', 'ControllerView', '--gone', '-t', '3000') # the app doesn't know how this one is a controller
        Open-View 'LightingView'
    }
    Test-UI 'Saving to a Vanguard warns first' {
        Select-Profile 'Café 日本'
        Invoke-Ui @('invoke', 'Key20')
        Invoke-Ui @('invoke', 'PaletteGreen')
        Invoke-Ui @('invoke', 'SaveButton')
        Invoke-Ui @('wait-for', 'Never tried on a real keyboard of this kind', '-t', '3000')
        Save-Screenshot '42-vanguard-warning'
        Confirm-Save 'Profile saved'
    }
    Stop-App

    Start-App '--simulate=replug'
    Test-UI 'A keyboard that is plugged in again is read without a refresh' {
        Wait-Value 'StatusTitle' 'Connected'
        Invoke-Ui @('wait-for', 'StatusTitle', '--value', 'Not connected', '-t', '20000')
        Invoke-Ui @('wait-for', 'StatusTitle', '--value', 'Connected', '-t', '20000')
        Wait-Value 'ProfileTitle' 'Everyday'
        Save-Screenshot '29-plugged-in-again'
    }
    Stop-App

    Start-App '--simulate=switching'
    Test-UI 'Active follows the profile that is chosen on the keyboard' {
        Invoke-Ui @('wait-for', 'Café 日本, Active', '-t', '20000')
        Invoke-Ui @('wait-for', 'Everyday, Active', '--gone', '-t', '3000')
        Wait-Value 'ProfileTitle' 'Everyday' # what is on show stays
        Save-Screenshot '30-switched'
    }
    Stop-App

    # Stands for a game: a small program that comes with Windows, also in the sandbox.
    $game = Invoke-There { Join-Path $env:SystemRoot 'System32\winver.exe' }
    Start-App '--simulate'
    Test-UI 'The list of games starts empty' {
        Wait-Value 'StatusTitle' 'Connected'
        Start-Game
        Invoke-Ui @('invoke', 'GamesButton')
        Invoke-Ui @('wait-for', 'NoGames', '-t', '5000')
        Wait-Enabled 'AddGameButton' $false
        Save-Screenshot '31-no-games'
    }
    Test-UI 'A game is chosen by its file or from the running programs' {
        Invoke-Ui @('invoke', 'GameFileButton')
        Complete-FileDialog (Join-Path (Split-Path $game) 'cmd.exe') 'Open' '1148'
        Wait-Value 'GameProgramPath' 'cmd.exe' -Contains
        Select-Choice 'GameProgram' 'winver'
        Wait-Value 'GameProgramPath' 'winver.exe' -Contains
        Invoke-Ui @('invoke', 'GameProfile')
        Start-Sleep -Milliseconds 400
        $tree = Invoke-WinApp @('ui', 'inspect', '-w', $script:hwnd, '--depth', '25', '--json') | ConvertFrom-Json
        $roots = @($tree.windows | ForEach-Object { $_.elements })
        $behind = @(Find-Node @(Find-Node $roots { param($n) $n.automationId -eq 'ProfileList' }) { param($n) $n.type -eq 'ListItem' }).selector
        $item = Find-Node $roots { param($n) $n.type -eq 'ListItem' -and $n.name -eq 'Games' } | Where-Object { $behind -notcontains $_.selector } | Select-Object -First 1
        Invoke-Ui @('invoke', $item.selector)
        Invoke-Ui @('invoke', 'AddGameButton')
        Invoke-Ui @('wait-for', 'winver, Games', '-t', '3000')
        Invoke-Ui @('invoke', 'StartWithWindows') # only pretended with the simulated keyboard
        Save-Screenshot '32-game-list'
        Invoke-Ui @('invoke', 'CloseButton')
        Start-Sleep -Milliseconds 500
    }
    Test-UI 'A game in front gets its profile, and the one from before comes back' {
        Invoke-Ui @('wait-for', 'Everyday, Active', '-t', '3000')
        Set-GameInFront
        Invoke-Ui @('wait-for', 'Games, Active', '-t', '10000')
        Save-Screenshot '33-in-a-game'
        Stop-Game
        Invoke-Ui @('wait-for', 'Everyday, Active', '-t', '15000')
        Invoke-Ui @('wait-for', 'Games, Active', '--gone', '-t', '3000')
    }
    Test-UI 'It also works from the tray, and stops when the list is turned off' {
        Invoke-WinApp @('ui', 'invoke', 'Close', '--type', 'Button', '--root', 'AppWindow Custom Title Bar', '-w', $script:hwnd)
        Start-Game
        Set-GameInFront
        Start-Sleep -Seconds 3
        Show-App
        Invoke-Ui @('wait-for', 'Games, Active', '-t', '2000')
        Stop-Game
        Invoke-Ui @('wait-for', 'Everyday, Active', '-t', '15000')
        Invoke-Ui @('invoke', 'GamesButton')
        Invoke-Ui @('wait-for', 'winver, Games', '-t', '5000')
        Invoke-Ui @('invoke', 'GamesOn')
        Invoke-Ui @('invoke', 'CloseButton')
        Start-Sleep -Milliseconds 500
        Start-Game
        Set-GameInFront
        Start-Sleep -Seconds 3
        Invoke-Ui @('wait-for', 'Games, Active', '--gone', '-t', '1000')
        Stop-Game
    }
    Stop-App
    Start-App '--simulate --tray' -IsHidden
    Test-UI 'Started by Windows, it only shows its icon, and starting it again opens the window' {
        Start-Sleep -Seconds 3
        if (-not (Test-AppRuns)) { throw 'The app quit.' }
        if (Get-AppWindow) { throw 'The window is visible.' }
        Show-App
        Wait-Value 'StatusTitle' 'Connected'
    }
    Test-UI 'The list of games is kept, and a game can be removed' {
        Invoke-Ui @('invoke', 'GamesButton')
        Invoke-Ui @('wait-for', 'winver, Games', '-t', '5000')
        Invoke-Ui @('invoke', 'winver, Games', '--type', 'ListItem')
        Invoke-Ui @('invoke', 'RemoveGameButton')
        Invoke-Ui @('wait-for', 'NoGames', '-t', '3000')
        Invoke-Ui @('invoke', 'GamesOn')
        Invoke-Ui @('invoke', 'CloseButton')
    }
    Test-UI -NeedsDotNet 'The command line tool lists what is wrong with a file' {
        $file = Join-Path $ArtifactDirectory 'suggestion-with-mistakes.json'
        '{ "format": "tombo-profile", "version": 2, "remap": { "Q": "Foo" }, "pressDistance": { "keys": { "W": 9 } } }' | Out-File $file -Encoding ascii
        $said = Invoke-Tool @('open', (Copy-There $file), '--simulate')
        foreach ($part in 'remap: Q: ', 'pressDistance: W: ', 'Nothing was opened', 'exit code 1') { if ($said -notlike "*$part*") { throw "`"$part`" is missing: $said" } }
    }
    Test-UI -NeedsDotNet 'A suggestion from the command line becomes a new profile after asking' {
        $file = Join-Path $ArtifactDirectory 'suggestion.json'
        '{ "format": "tombo-profile", "version": 2, "name": "Shooter", "note": "Movement keys react early. Everything else needs a full press, so that nothing happens by accident.",
           "sources": ["https://example.com/keyboard-settings"], "programs": ["' + $game.Replace('\', '\\') + '"],
           "pressDistance": { "default": 2.4, "keys": { "W": 1.2, "A": 1.2, "S": 1.2, "D": 1.2 } }, "rapidTrigger": { "W": { "press": 0.3, "release": 0.3 } },
           "macros": { "G": { "text": "good game" } }, "lighting": { "keys": { "W": "#ff8000", "A": "#ff8000", "S": "#ff8000", "D": "#ff8000" } } }' | Out-File $file -Encoding ascii
        $said = Invoke-Tool @('open', (Copy-There $file), '--simulate')
        if ($said -notlike '*exit code 0*') { throw $said }
        Invoke-Ui @('wait-for', 'SuggestionTarget', '-t', '10000')
        Wait-Value 'SuggestionNote' 'Movement keys react early' -Contains
        Save-Screenshot '35-suggestion'
        Invoke-Ui @('scroll-into-view', 'SuggestionHint')
        Start-Sleep -Milliseconds 400
        Save-Screenshot '36-suggestion-programs'
        Invoke-Ui @('invoke', 'PrimaryButton')
        Invoke-Ui @('wait-for', 'ChangeList', '-t', '5000')
        Save-Screenshot '37-suggestion-new-profile'
        Confirm-Save 'Profile created'
        Wait-Value 'ProfileTitle' 'Shooter'
        Invoke-Ui @('invoke', 'GamesButton')
        Invoke-Ui @('wait-for', 'winver, Shooter', '-t', '5000')
        Invoke-Ui @('invoke', 'CloseButton')
        Start-Sleep -Milliseconds 500
    }
    Stop-App
    Test-UI -NeedsDotNet 'A suggestion opens the app when it is closed, and goes into the editor of a profile that is there' {
        $file = Join-Path $ArtifactDirectory 'suggestion-for-editor.json'
        '{ "format": "tombo-profile", "version": 2, "name": "Cafe", "note": "Only the press distance changes.", "pressDistance": { "keys": { "W": 1.1 } } }' | Out-File $file -Encoding ascii
        $said = Invoke-Tool @('open', (Copy-There $file), '--simulate')
        if ($said -notlike '*exit code 0*') { throw $said }
        $name = ([xml](Get-Content (Join-Path $project 'Package.appxmanifest') -Raw)).Package.Identity.Name
        for ($i = 0; $i -lt 60; $i++) {
            # Only the checkout's copy, never an installed one.
            $script:appPid = [int](Invoke-There { param($package) $folder = (Get-AppxPackage $package).InstallLocation; "0$((Get-Process Tombo.App -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq "$folder\Tombo.App.exe" } | Select-Object -First 1).Id)" } $name)
            if ($script:appPid -and ($window = @(Get-AppWindow)[0])) { $script:hwnd = [string]$window.hwnd; break }
            Start-Sleep -Milliseconds 250
        }
        Invoke-Ui @('wait-for', 'SuggestionTarget', '-t', '15000')
        Invoke-Ui @('invoke', 'SuggestionTarget')
        Start-Sleep -Milliseconds 400
        foreach ($key in 'down', 'down', 'enter') { Send-Keys $key | Out-Null; Start-Sleep -Milliseconds 200 } # a new profile, Everyday, Café
        Wait-Value 'SuggestionHint' 'into the editor' -Contains
        Save-Screenshot '38-suggestion-for-editor'
        Invoke-Ui @('invoke', 'PrimaryButton')
        Invoke-Ui @('wait-for', 'SuggestionTarget', '--gone', '-t', '5000')
        Wait-Value 'ProfileTitle' 'Cafe'
        Wait-Enabled 'SaveButton' $true # nothing is saved before the person presses it
        Save-Screenshot '39-suggestion-in-editor'
    }
    Stop-App

    Start-App '--simulate=sixlayers'
    Test-UI 'A profile with six layers opens with a note' {
        Wait-Value 'StatusTitle' 'Connected'
        Wait-Value 'ProfileTitle' 'Everyday'
        Invoke-Ui @('wait-for', 'This profile has 6 lighting layers', '-t', '3000')
        Save-Screenshot '26-six-layers'
    }
    Test-UI 'Another profile can''t be saved while it is in use' {
        Select-Profile 'Café 日本'
        Open-View 'LightingView'
        Select-Choice 'LightingKind' 'Type ripple'
        Wait-Value 'SaveNote' 'The profile in use has more than 5 lighting layers' -Contains
        Wait-Enabled 'SaveButton' $false
        Save-Screenshot '27-in-use'
        Invoke-Ui @('invoke', 'UndoButton')
    }
    Test-UI 'Saving it with fewer layers warns first, and asks to unplug afterwards' {
        Select-Profile 'Everyday'
        Select-Choice 'LightingKind' 'Rainbow wave'
        Invoke-Ui @('invoke', 'SaveButton')
        Invoke-Ui @('wait-for', 'The keyboard may freeze during this save', '-t', '3000')
        Save-Screenshot '28-may-freeze'
        Invoke-Ui @('invoke', 'PrimaryButton')
        Invoke-Ui @('wait-for', 'Profile saved', '-t', '60000')
        Invoke-Ui @('wait-for', 'Unplug the keyboard and plug it in again', '-t', '3000')
        Save-Screenshot '29-unplug'
    }
    Stop-App

    foreach ($theme in 'light', 'dark') {
        Start-App "--simulate --theme=$theme"
        Test-UI "Screenshot: $theme theme" {
            Wait-Value 'ProfileTitle' 'Everyday'
            Invoke-Ui @('invoke', 'Key26')
            Wait-Value 'DetailsTitle' 'W key'
            Save-Screenshot "21-$theme"
            Open-View 'PressView'
            Save-Screenshot "22-$theme-press"
        }
        Stop-App
    }

    Start-App '--simulate=conflict'
    Test-UI 'Another program is reported' {
        Invoke-Ui @('wait-for', 'Another program may be using the keyboard', '-t', '5000')
        Wait-Value 'StatusTitle' 'Connected'
        Save-Screenshot '23-conflict'
    }
    Test-UI 'Nothing is saved while another program uses the keyboard' {
        Open-View 'LightingView'
        Invoke-Ui @('invoke', 'Key20')
        Invoke-Ui @('invoke', 'PaletteGreen')
        Invoke-Ui @('invoke', 'SaveButton')
        Invoke-Ui @('wait-for', 'ChangeList', '-t', '3000')
        Invoke-Ui @('invoke', 'PrimaryButton')
        Invoke-Ui @('wait-for', 'Not saved', '-t', '15000')
        Wait-Value 'SaveNote' '1 change not saved.'
        Save-Screenshot '30-not-saved'
    }
    Stop-App
} catch {
    $results.Add([ordered]@{ name = 'Running the tests'; status = 'FAIL'; detail = "$_ $($_.ScriptStackTrace)" })
} finally {
    if ($script:appPid -gt 0) { Stop-App }
    # With --on sandbox any command starts a sandbox when there is none, so nothing may be sent there after a refusal.
    if ($script:startedSandbox) { & wsb stop --id $script:sandboxId | Out-Null }
    elseif (-not $Sandbox) { & winapp ui yield | Out-Null }
    $only.Dispose()
}

$failed = @($results | Where-Object { $_.status -eq 'FAIL' })
$results | ForEach-Object { "$($_.status)  $($_.name)$(if ($_.detail) { "`n      $($_.detail)" })" }
$skipped = @($results | Where-Object { $_.status -eq 'SKIP' })
"Passed: $($results.Count - $failed.Count - $skipped.Count)  Failed: $($failed.Count)  Not checked: $($skipped.Count)  Screenshots: $ArtifactDirectory"
if ($failed.Count) { exit 1 }
