# Builds connector/ into artifacts/connector/teleinsta-link.exe. The app copies it from there.
param([switch]$Test)
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$go = Get-Command go -ErrorAction SilentlyContinue
if ($go) { $go = $go.Source } else { $go = Join-Path $env:ProgramFiles 'Go\bin\go.exe' }
if (-not (Test-Path -LiteralPath $go)) { Write-Output 'MISS Go: https://go.dev/dl/'; exit 1 }

# Antivirus sometimes holds a file Go has just written, so that one failure is tried again.
function Invoke-Go([string[]]$Arguments) {
    for ($try = 1; $try -le 4; $try++) {
        $ErrorActionPreference = 'Continue'
        $text = & $go @Arguments 2>&1 | ForEach-Object { "$_" } | Out-String
        $code = $LASTEXITCODE
        $ErrorActionPreference = 'Stop'
        if ($code -eq 0 -or $text -notmatch 'being used by another process') { break }
        Start-Sleep -Seconds 1
    }
    if ($text.Trim()) { Write-Output $text.Trim() }
    if ($code -ne 0) { throw "go $($Arguments[0]) failed" }
}

$env:CGO_ENABLED = '0'
Push-Location (Join-Path $root 'connector')
try {
    if ($Test) {
        Invoke-Go @('vet', '.')
        Invoke-Go @('test', '-count=1', '.')
    }
    $output = Join-Path $root 'artifacts\connector\teleinsta-link.exe'
    Invoke-Go @('build', '-trimpath', '-ldflags=-s -w -H=windowsgui', '-o', $output, '.')
    Copy-Item -LiteralPath 'LICENSE' -Destination (Join-Path $root 'artifacts\connector\LICENSE.txt') -Force
    Write-Output ('OK   connector: {0:N1} MB' -f ((Get-Item -LiteralPath $output).Length / 1MB))
} catch { Write-Output "FAIL $($_.Exception.Message)"; exit 1 } finally { Pop-Location }
exit 0
