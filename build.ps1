# Crea dist\Streamturn.exe: un solo file per Windows 10/11 x64, con .NET incluso.
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot

dotnet test tests/Streamturn.Tests
if ($LASTEXITCODE -ne 0) { throw 'Test non riusciti: EXE non creato.' }

dotnet publish src/Streamturn -c Release -r win-x64 -o dist --self-contained true `
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
    -p:EnableCompressionInSingleFile=true -p:DebugType=none
if ($LASTEXITCODE -ne 0) { throw 'Compilazione non riuscita.' }

Get-Item dist\Streamturn.exe | Select-Object FullName, Length
