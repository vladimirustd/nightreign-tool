# Builds "Nightreign Tool.exe" (one file; needs the .NET 10 desktop runtime; without debug data, which would hold this computer's folder paths) into the folder above this one, with README.md and LICENSE beside it.
#   publish.ps1 [-Sdk folder of a .NET 10 SDK, else the installed one] [-Out folder for temporary files] [-To folder for the program]
param([string]$Sdk, [string]$Out = "$env:TEMP\nightreign-tool", [string]$To = (Split-Path $PSScriptRoot))
$ErrorActionPreference = 'Stop'
$dotnet = if ($Sdk) { (Resolve-Path "$Sdk\dotnet.exe").Path } else { (Get-Command dotnet).Source }
if ($Sdk) { $env:DOTNET_ROOT = Split-Path $dotnet }
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'; $env:DOTNET_NOLOGO = '1'; $env:MSBUILDDISABLENODEREUSE = '1'
$env:NRT_OUT = $Out
& $dotnet publish "$PSScriptRoot\NightreignTool\NightreignTool.csproj" -c Release -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=none -p:DebugSymbols=false -o "$Out\publish"
if ($LASTEXITCODE) { throw 'the program did not build' }
Copy-Item "$Out\publish\Nightreign Tool.exe" "$To\Nightreign Tool.exe" -Force
Copy-Item "$PSScriptRoot\README.md" "$To\README.md" -Force
Copy-Item "$PSScriptRoot\LICENSE" "$To\LICENSE" -Force # the license wants to be in every copy
Get-Item "$To\Nightreign Tool.exe" | Select-Object Name, Length, LastWriteTime
(Get-FileHash "$To\Nightreign Tool.exe" -Algorithm SHA256).Hash.ToLower()
