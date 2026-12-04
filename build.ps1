$ErrorActionPreference = 'Stop'
$projectRoot = $PSScriptRoot
$env:DOTNET_CLI_HOME = Join-Path $projectRoot '.dotnet'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$destination = Join-Path $projectRoot 'dist/ErosionBake'
dotnet publish (Join-Path $projectRoot 'ErosionBake/ErosionBake.csproj') -c Release --self-contained false -o $destination
if ($LASTEXITCODE -ne 0) { throw 'Build failed.' }
dotnet publish (Join-Path $projectRoot 'ErosionBake.Gui/ErosionBake.Gui.csproj') -c Release --self-contained false -o $destination
if ($LASTEXITCODE -ne 0) { throw 'GUI build failed.' }
dotnet (Join-Path $destination 'ErosionBake.dll') --self-test
if ($LASTEXITCODE -ne 0) { throw 'GUI self-tests failed.' }
& (Join-Path $destination 'erosion.exe') --self-test
if ($LASTEXITCODE -ne 0) { throw 'Self-tests failed.' }
Copy-Item -LiteralPath (Join-Path $projectRoot 'README.md') -Destination $destination
Copy-Item -LiteralPath (Join-Path $projectRoot 'THIRD_PARTY_NOTICES.txt') -Destination $destination
$source = Join-Path $destination 'Source/ErosionBake'
New-Item -ItemType Directory -Path $source -Force | Out-Null
Get-ChildItem -LiteralPath (Join-Path $projectRoot 'ErosionBake') -File |
    Where-Object { $_.Extension -in '.cs', '.csproj' } |
    Copy-Item -Destination $source
Copy-Item -LiteralPath (Join-Path $projectRoot 'NuGet.Config') -Destination (Join-Path $destination 'Source')
$guiSource = Join-Path $destination 'Source/ErosionBake.Gui'
New-Item -ItemType Directory -Path $guiSource -Force | Out-Null
Get-ChildItem -LiteralPath (Join-Path $projectRoot 'ErosionBake.Gui') -File |
    Where-Object { $_.Extension -in '.cs', '.csproj' } |
    Copy-Item -Destination $guiSource
& (Join-Path $destination 'erosion.exe') --demo (Join-Path $destination 'Examples')
if ($LASTEXITCODE -ne 0) { throw 'Demo failed.' }
$archive = Join-Path $projectRoot 'dist/ErosionBake-Windows.zip'
Compress-Archive -Path $destination -DestinationPath $archive -Force
Write-Output "Ready: $archive"
