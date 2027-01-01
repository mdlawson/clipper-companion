<#
.SYNOPSIS
Installs Clipper Companion from the last commit, or updates it in place. Backups and settings of the app stay.

.DESCRIPTION
Asks a running copy to quit first, as Quit in its tray menu does: a save is finished, and unsaved changes are asked about. It never ends the
app by force, because that could cut off a save to the keyboard. Nothing is uninstalled, and the app isn't started afterwards.

.PARAMETER Name
The package to update. Only tests use another one.

.PARAMETER Folder
Where the app runs from: AppPackages\installed in this checkout, unless given. Don't delete it.

.PARAMETER Simulated
Also asks a copy that runs with --simulate. Only for tests.

.PARAMETER QuitOnly
Only quits the app. Only for tests.
#>
[CmdletBinding()]
param(
    [string]$Name = 'ClipperCompanion',
    [string]$Folder,
    [switch]$Simulated,
    [switch]$QuitOnly
)

$ErrorActionPreference = 'Stop'
trap { Write-Host $_.Exception.Message -ForegroundColor Red; exit 1 }
$env:MSBUILDDISABLENODEREUSE = '1'
$root = Split-Path $PSScriptRoot
if (-not $Folder) { $Folder = Join-Path $root 'AppPackages\installed' }

function Get-Running([string]$Location) {
    @(Get-Process | Where-Object { $_.Path -and $_.Path.StartsWith("$Location\", [StringComparison]::OrdinalIgnoreCase) })
}

function Stop-Running($Package) {
    $running = Get-Running $Package.InstallLocation
    if (-not $running) { return }

    $isAsked = $false
    foreach ($suffix in @('') + @(if ($Simulated) { '.Simulated' })) {
        $signal = $null
        if ([Threading.EventWaitHandle]::TryOpenExisting("Local\$($Package.PackageFamilyName).Quit$suffix", [ref]$signal)) {
            [void]$signal.Set()
            $signal.Dispose()
            $isAsked = $true
        }
    }

    if (-not $isAsked) { throw 'This version of the app can''t be asked to quit. Choose Quit in the menu of its icon in the system tray, then start this again. Nothing was changed.' }
    Write-Host 'Asked the app to quit. If it has unsaved changes, answer its question.'
    $end = (Get-Date).AddMinutes(2)
    while (Get-Running $Package.InstallLocation) {
        if ((Get-Date) -gt $end) { throw 'The app is still open. Quit it, then start this again. Nothing was changed.' }
        Start-Sleep -Milliseconds 250
    }

    Write-Host 'The app has quit.'
}

function Get-Contents($Package) {
    if (-not $Package) { return @() }
    $data = Join-Path $env:LOCALAPPDATA "Packages\$($Package.PackageFamilyName)\LocalState"
    if (-not (Test-Path $data)) { return @() }
    @(Get-ChildItem $data -Recurse -File | ForEach-Object { "$($_.FullName.Substring($data.Length)) $((Get-FileHash $_.FullName).Hash)" })
}

$package = Get-AppxPackage -Name $Name
if ($QuitOnly) {
    if ($package) { Stop-Running $package }
    return
}

$work = Join-Path ([IO.Path]::GetTempPath()) "clipper-update-$([Guid]::NewGuid().ToString('N'))"
[void](New-Item -ItemType Directory $work)
try {
    # Built before anything of the installed app is touched, and from the last commit, not from unfinished work.
    $commit = git -C $root rev-parse --short HEAD
    if ($LASTEXITCODE) { throw 'Git can''t read this folder.' }
    if (git -C $root status --porcelain) { Write-Host "Changes that aren't committed are left out." }
    Write-Host "Building $commit..."
    git -C $root archive --format=zip "--output=$work\source.zip" HEAD
    if ($LASTEXITCODE) { throw 'Git can''t export the last commit.' }
    Expand-Archive "$work\source.zip" "$work\source"

    # The checkout is "Clipper Companion (dev)", so that trying it never replaces the installed app.
    $manifest = "$work\source\src\Clipper.App\Package.appxmanifest"
    $text = [IO.File]::ReadAllText($manifest)
    if (-not $text.Contains('Name="ClipperCompanion.Dev"') -or -not $text.Contains('Clipper Companion (dev)') -or -not $text.Contains('clipper-profile-dev.exe')) { throw 'The manifest has other names than expected.' }
    [IO.File]::WriteAllText($manifest, $text.Replace('Name="ClipperCompanion.Dev"', "Name=`"$Name`"").Replace('Clipper Companion (dev)', 'Clipper Companion').Replace('clipper-profile-dev.exe', $(if ($Name -eq 'ClipperCompanion') { 'clipper-profile.exe' } else { 'clipper-profile-test.exe' })))

    dotnet build "$work\source\src\Clipper.App" --nologo -v q
    if ($LASTEXITCODE) { throw 'The build failed. Nothing was changed.' }
    $built = @(Get-ChildItem "$work\source\src\Clipper.App\bin\Debug" -Recurse -Filter Clipper.App.exe | Where-Object { Test-Path (Join-Path $_.DirectoryName 'Clipper.App.dll') })
    if ($built.Count -ne 1) { throw "Expected one built app and found $($built.Count). Nothing was changed." }

    if ($package) { Stop-Running $package }
    $before = Get-Contents $package
    Write-Host 'Installing...'
    winapp run $built[0].DirectoryName --no-launch --output-appx-directory $Folder # never with --clean, which deletes the backups
    if ($LASTEXITCODE) { throw 'Installing failed. Start this again. The backups are still there: nothing deletes them.' }

    $package = Get-AppxPackage -Name $Name
    if (-not $package) { throw 'Windows doesn''t list the app.' }
    $after = Get-Contents $package
    $missing = @($before | Where-Object { $after -notcontains $_ })
    if ($missing) { throw "These files of the app are gone or changed: $($missing -join ', ')" }
    Write-Host "Clipper Companion is now at $commit.$(if ($before) { " All $($before.Count) files with its backups and settings are unchanged." })"
}
finally {
    Remove-Item $work -Recurse -Force
}
