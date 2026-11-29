#Requires -Version 5.1
$ErrorActionPreference = 'Stop'
$Root = Split-Path -Parent $PSScriptRoot
$Proj = Join-Path $Root 'ui/installer/VocalB1.Setup/VocalB1.Setup.csproj'
$OutDir = Join-Path $Root 'dist/setup'

dotnet publish $Proj -c Release -r win-x64 --self-contained=true -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=none -p:DebugSymbols=false -o $OutDir --disable-build-servers -m:1
if ($LASTEXITCODE -ne 0) { throw "dotnet publish VocalB1.Setup failed with exit code $LASTEXITCODE" }
Get-Item (Join-Path $OutDir 'VocalB1-beta-Setup.exe') | Select-Object FullName, Length
