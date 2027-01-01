<#
.SYNOPSIS
Installs Tombo from the last commit, or updates it in place. Backups and settings of the app stay.
The first time, it also copies the backups, the list of games and the logs of Clipper Companion, which is what this app was called before.

.DESCRIPTION
Asks a running copy to quit first, as Quit in its tray menu does: a save is finished, and unsaved changes are asked about. It never ends the
app by force, because that could cut off a save to the keyboard. Nothing is uninstalled, also not Clipper Companion, and the app isn't started afterwards.

.PARAMETER Name
The package to update. Only tests use another one.

.PARAMETER Folder
Where the app runs from: AppPackages\Tombo in this checkout, unless given. Don't delete it.

.PARAMETER Simulated
Also asks a copy that runs with --simulate. Only for tests.

.PARAMETER QuitOnly
Only quits the app. Only for tests.
#>
[CmdletBinding()]
param(
    [string]$Name = 'Tombo',
    [string]$Folder,
    [switch]$Simulated,
    [switch]$QuitOnly
)

$ErrorActionPreference = 'Stop'
trap { Write-Host $_.Exception.Message -ForegroundColor Red; exit 1 }
$env:MSBUILDDISABLENODEREUSE = '1'
$root = Split-Path $PSScriptRoot
if (-not $Folder) { $Folder = Join-Path $root 'AppPackages\Tombo' }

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

function Get-Data($Package) { Join-Path $env:LOCALAPPDATA "Packages\$($Package.PackageFamilyName)\LocalState" }

function Get-Contents($Package) {
    if (-not $Package) { return @() }
    $data = Get-Data $Package
    if (-not (Test-Path $data)) { return @() }
    @(Get-ChildItem $data -Recurse -File | ForEach-Object { "$($_.FullName.Substring($data.Length)) $((Get-FileHash $_.FullName).Hash)" })
}

$package = Get-AppxPackage -Name $Name
if ($QuitOnly) {
    if ($package) { Stop-Running $package }
    return
}

# The app had another name before. Its data is only copied while this one has none, so that nothing is ever replaced.
$old = if ($Name -eq 'Tombo' -and -not (Get-Contents $package)) { Get-AppxPackage -Name 'ClipperCompanion' }
if ($old -and (Get-ChildItem (Join-Path (Get-Data $old) 'UnfinishedSaves') -File -ErrorAction SilentlyContinue)) {
    throw 'A save in Clipper Companion was cut off. Open it and put the old version back or save the profile again, then start this again. Nothing was changed.'
}

$work = Join-Path ([IO.Path]::GetTempPath()) "tombo-update-$([Guid]::NewGuid().ToString('N'))"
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

    # The checkout is "Tombo (dev)", so that trying it never replaces the installed app.
    $manifest = "$work\source\src\Tombo.App\Package.appxmanifest"
    $text = [IO.File]::ReadAllText($manifest)
    if (-not $text.Contains('Name="Tombo.Dev"') -or -not $text.Contains('Tombo (dev)') -or -not $text.Contains('tombo-dev.exe')) { throw 'The manifest has other names than expected.' }
    [IO.File]::WriteAllText($manifest, $text.Replace('Name="Tombo.Dev"', "Name=`"$Name`"").Replace('Tombo (dev)', 'Tombo').Replace('tombo-dev.exe', $(if ($Name -eq 'Tombo') { 'tombo.exe' } else { 'tombo-test.exe' })))

    dotnet build "$work\source\src\Tombo.App" --nologo -v q
    if ($LASTEXITCODE) { throw 'The build failed. Nothing was changed.' }
    $built = @(Get-ChildItem "$work\source\src\Tombo.App\bin\Debug" -Recurse -Filter Tombo.App.exe | Where-Object { Test-Path (Join-Path $_.DirectoryName 'Tombo.App.dll') })
    if ($built.Count -ne 1) { throw "Expected one built app and found $($built.Count). Nothing was changed." }

    foreach ($app in @($package) + @($old)) { if ($app) { Stop-Running $app } }
    $before = Get-Contents $(if ($old) { $old } else { $package })
    Write-Host 'Installing...'
    winapp run $built[0].DirectoryName --no-launch --output-appx-directory $Folder # never with --clean, which deletes the backups
    if ($LASTEXITCODE) { throw 'Installing failed. Start this again. The backups are still there: nothing deletes them.' }

    $package = Get-AppxPackage -Name $Name
    if (-not $package) { throw 'Windows doesn''t list the app.' }
    if ($old -and $before) {
        $data = Get-Data $package
        [void](New-Item -ItemType Directory -Force $data)
        Copy-Item (Join-Path (Get-Data $old) '*') $data -Recurse
    }
    $after = Get-Contents $package
    $missing = @($before | Where-Object { $after -notcontains $_ })
    if ($missing) { throw "These files of the app are gone or changed: $($missing -join ', ')" }
    if ($old) { Write-Host "Copied $($before.Count) files from Clipper Companion, and compared them. It is still installed. Don't run both at the same time." }
    Write-Host "Tombo is now at $commit.$(if ($before) { " All $($before.Count) files with its backups and settings are unchanged." })"
}
finally {
    Remove-Item $work -Recurse -Force
}
