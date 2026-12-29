# Downloads Corsair's firmware 2.0.70 for the tests that run it in an emulator. Building the app doesn't need it.
# It goes into tools/firmware/.cache, which git ignores. Never commit it.
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
$cache = Join-Path $PSScriptRoot '.cache'
$url = 'https://www.corsair.com/firmware-storage/firmware/public/fw/CLIPPERPROMINI60_2.0.70.zip'
$zipPath = Join-Path $cache 'CLIPPERPROMINI60_2.0.70.zip'
$name = 'CLIPPERPROMINI60_App_v2.0.70.bin'
$firmware = Join-Path $cache $name
$hash = '1d9c26aa9f969ee08397d30f40e25ccbc10618a6aec0fb6f89b3d41462a0b142'

function Test-Firmware { (Test-Path $firmware) -and (Get-FileHash $firmware -Algorithm SHA256).Hash -eq $hash }

if (Test-Firmware) { "The firmware is already in $cache."; exit 0 }

New-Item -ItemType Directory -Force $cache | Out-Null
if (-not (Test-Path $zipPath)) {
    try { Invoke-WebRequest $url -OutFile $zipPath -UseBasicParsing -UserAgent 'clipper-companion-tests' }
    catch {
        Remove-Item $zipPath -ErrorAction SilentlyContinue
        Write-Error "Corsair's server refused the download ($($_.Exception.Message)). Open $url in a browser, save the file as $zipPath and run this again." -ErrorAction Continue
        exit 1
    }
}

try {
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $zip = [IO.Compression.ZipFile]::OpenRead($zipPath)
    try {
        $entry = $zip.Entries | Where-Object FullName -eq $name
        if (-not $entry) { throw "The download does not hold $name." }
        [IO.Compression.ZipFileExtensions]::ExtractToFile($entry, $firmware, $true)
    }
    finally { $zip.Dispose() }
    if (-not (Test-Firmware)) { throw 'The download is not firmware 2.0.70 as it was tested.' }
}
catch {
    Remove-Item $zipPath, $firmware -ErrorAction SilentlyContinue
    Write-Error $_ -ErrorAction Continue
    exit 1
}

"The firmware is in $cache."
