# Builds artifacts/installer/Setup.exe: one file with the app, .NET and the connector inside.
param([switch]$SkipConnector)
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$out = Join-Path $root 'artifacts\installer'
$app = Join-Path $out 'app'
$zip = Join-Path $out 'app.zip'
$setup = Join-Path $out 'Setup.exe'
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem

function New-Zip([string]$Folder, [string]$Target, [string]$Skip) {
    $archive = [IO.Compression.ZipFile]::Open($Target, 'Create')
    try {
        foreach ($file in Get-ChildItem -LiteralPath $Folder -Recurse -File) {
            $name = $file.FullName.Substring($Folder.Length + 1).Replace('\', '/')
            if ($Skip -and $name -match $Skip) { continue }
            [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, $file.FullName, $name, 'Optimal')
        }
    } finally { $archive.Dispose() }
}

try {
    if (-not (Test-Path -LiteralPath $compiler)) { throw 'the .NET Framework compiler of Windows is missing' }
    if (Test-Path -LiteralPath $out) { Remove-Item -LiteralPath $out -Recurse -Force }
    [void](New-Item -ItemType Directory -Force $out)

    if (-not $SkipConnector) {
        & "$PSScriptRoot\build-connector.ps1"
        if ($LASTEXITCODE -ne 0) { throw 'connector failed' }
    }
    $connector = Join-Path $root 'artifacts\connector\teleinsta-link.exe'
    if (-not (Test-Path -LiteralPath $connector)) { throw 'connector is not built' }

    dotnet publish "$root\src\Teleinsta.App" -c Release -r win-x64 --self-contained true -p:DebugType=none -p:SatelliteResourceLanguages=en -o $app --nologo -v quiet
    if ($LASTEXITCODE -ne 0) { throw 'publish failed' }
    foreach ($needed in 'Teleinsta.App.exe', 'connector\teleinsta-link.exe', 'connector\LICENSE.txt', 'themes\zalo\theme.json', 'themes\telegram\theme.json', 'themes\teams\theme.json', 'themes\slack\theme.json', 'themes\lark\theme.json', 'themes\whatsapp\theme.json') {
        if (-not (Test-Path -LiteralPath (Join-Path $app $needed))) { throw "missing in the package: $needed" }
    }
    # The connector's license asks for its source to go with it.
    New-Zip (Join-Path $root 'connector') (Join-Path $app 'connector\source.zip') '\.(exe|db|log|txt)$'

    New-Zip $app $zip ''
    & $compiler /nologo /target:winexe /platform:x64 /optimize+ /codepage:65001 "/out:$setup" "/win32icon:$root\src\Teleinsta.App\Assets\app.ico" "/resource:$zip,app.zip" `
        /r:System.dll /r:System.Core.dll /r:Microsoft.CSharp.dll /r:System.Windows.Forms.dll /r:System.IO.Compression.dll /r:System.IO.Compression.FileSystem.dll `
        "$PSScriptRoot\installer\Setup.cs"
    if ($LASTEXITCODE -ne 0) { throw 'installer failed' }
    Remove-Item -LiteralPath $zip -Force
    Write-Output ('OK   installer: {0} ({1:N0} MB)' -f $setup, ((Get-Item -LiteralPath $setup).Length / 1MB))
} catch { Write-Output "FAIL $($_.Exception.Message)"; exit 1 }
exit 0
