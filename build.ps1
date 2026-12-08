# Crea dist\JSoundManager.exe: un solo file per Windows 10/11 x64, con .NET incluso.
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot

dotnet test tests/JSoundManager.Tests
if ($LASTEXITCODE -ne 0) { throw 'Test non riusciti: EXE non creato.' }

dotnet publish src/JSoundManager -c Release -r win-x64 -o dist --self-contained true `
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
    -p:EnableCompressionInSingleFile=true -p:DebugType=none
if ($LASTEXITCODE -ne 0) { throw 'Compilazione non riuscita.' }

Get-Item dist\JSoundManager.exe | Select-Object FullName, Length
