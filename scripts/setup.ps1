# Checks development prerequisites. Installs nothing.
$ErrorActionPreference = 'Stop'
$missing = $false

if (Get-Command git -ErrorAction SilentlyContinue) { Write-Output 'OK   git' }
else { Write-Output 'MISS git: https://git-scm.com/download/win'; $missing = $true }

$major = ([IO.File]::ReadAllText((Join-Path $PSScriptRoot '..\global.json')) | ConvertFrom-Json).sdk.version.Split('.')[0]
$sdks = @()
if (Get-Command dotnet -ErrorAction SilentlyContinue) { $sdks = @(dotnet --list-sdks | Where-Object { $_ -match "^$major\." }) }
if ($sdks.Count) { Write-Output "OK   .NET SDK $($sdks[-1].Split(' ')[0])" }
else { Write-Output "MISS .NET SDK ${major}: https://dotnet.microsoft.com/download/dotnet/$major.0"; $missing = $true }

if ((Get-Command go -ErrorAction SilentlyContinue) -or (Test-Path (Join-Path $env:ProgramFiles 'Go\bin\go.exe'))) { Write-Output 'OK   Go' }
else { Write-Output 'MISS Go: https://go.dev/dl/'; $missing = $true }

if ($missing) { exit 1 }
exit 0
