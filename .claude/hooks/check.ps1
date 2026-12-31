# Stop hook: builds the app and runs the core, format and view model tests. Exit code 2 sends the errors back to Claude.
$hookInput = [Console]::In.ReadToEnd()
if ($hookInput -match '"stop_hook_active"\s*:\s*true') { exit 0 } # don't loop

$env:MSBUILDDISABLENODEREUSE = '1' # a leftover build process would keep this hook's output open
Set-Location (Join-Path $PSScriptRoot '..\..')

$output = & dotnet test tests\Clipper.Formats.Tests --nologo -v q
if ($LASTEXITCODE -eq 0) { $output = & dotnet test tests\Clipper.Core.Tests --nologo -v q }
if ($LASTEXITCODE -eq 0) { $output = & dotnet test tests\Clipper.ViewModels.Tests --nologo -v q }
if ($LASTEXITCODE -eq 0) { $output = & dotnet build src\Clipper.App --nologo -v q }
if ($LASTEXITCODE -ne 0) {
    [Console]::Error.WriteLine(($output | Select-Object -Last 40) -join "`n")
    exit 2
}
