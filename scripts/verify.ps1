# Runs every project check. Exit 0 only if nothing failed; skipped steps are printed as SKIP.
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$script:failed = @()

function Invoke-Step([string]$Name, [scriptblock]$Action) {
    Write-Output "== $Name"
    $global:LASTEXITCODE = 0
    try { & $Action } catch { Write-Output "FAIL $($_.Exception.Message)"; $global:LASTEXITCODE = 1 }
    if ($global:LASTEXITCODE -ne 0) { $script:failed += $Name }
}

Push-Location $root
try {
    Invoke-Step 'script tests' { & "$root\tests\scripts\check-themes.tests.ps1" }
    Invoke-Step 'themes' { & "$root\scripts\check-themes.ps1" }

    Invoke-Step 'connector' { & "$root\scripts\build-connector.ps1" -Test }

    $solution = Get-ChildItem -LiteralPath $root -File | Where-Object { $_.Extension -in '.sln', '.slnx' } | Select-Object -First 1
    if ($solution) {
        Invoke-Step 'format' { dotnet format $solution.FullName --verify-no-changes }
        Invoke-Step 'build' { dotnet build $solution.FullName -c Release }
        Invoke-Step 'test' { dotnet test $solution.FullName -c Release --no-build }
    } else {
        Write-Output 'SKIP format, build, test: no solution yet'
    }
} finally { Pop-Location }

if ($script:failed.Count) { Write-Output "`nFAILED: $($script:failed -join ', ')"; exit 1 }
Write-Output "`nPASSED"
exit 0
