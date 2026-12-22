# Tests for scripts/check-themes.ps1, using throwaway packages in the temp folder.
$ErrorActionPreference = 'Stop'
$checker = (Resolve-Path (Join-Path $PSScriptRoot '..\..\scripts\check-themes.ps1')).Path
$temp = Join-Path ([IO.Path]::GetTempPath()) ('teleinsta-' + [guid]::NewGuid())
$xaml = '<ResourceDictionary xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"/>'
$script:failures = 0

function Test-Case([string]$Name, [int]$Expected, [string]$Pattern, [scriptblock]$Change, [switch]$Partial) {
    $root = Join-Path $temp ([guid]::NewGuid())
    $dir = Join-Path $root 'demo'
    New-Item -ItemType Directory -Path (Join-Path $dir 'assets') -Force | Out-Null
    foreach ($file in 'Layout', 'Colors', 'Strings') { [IO.File]::WriteAllText("$dir\$file.xaml", $xaml) }
    [IO.File]::WriteAllText("$dir\assets\app.ico", '')
    [IO.File]::WriteAllText("$dir\theme.json", '{"id":"demo","name":"Demo","contractVersion":1,"windowTitle":"Demo","icon":"assets/app.ico","notificationStyle":"demo"}')
    & $Change $dir
    $output = (& $checker -Root $root -Partial:$Partial) -join "`n"
    $code = $LASTEXITCODE
    if ($code -eq $Expected -and $output -match $Pattern) { Write-Output "OK   $Name" }
    else { Write-Output "FAIL $Name (exit $code): $output"; $script:failures++ }
}

try {
    Test-Case 'valid package passes' 0 '1 package' { }
    Test-Case 'missing file fails' 1 'missing Colors.xaml' { param($d) Remove-Item "$d\Colors.xaml" }
    Test-Case 'missing file allowed while partial' 0 'OK' { param($d) Remove-Item "$d\Colors.xaml" } -Partial
    Test-Case 'source name in text fails' 1 'reveals' { param($d) [IO.File]::WriteAllText("$d\Strings.xaml", $xaml.Replace('/>', '><!-- Instagram --></ResourceDictionary>')) }
    Test-Case 'source name in file name fails' 1 'file name reveals' { param($d) [IO.File]::WriteAllText("$d\assets\messenger.png", '') }
    Test-Case 'ordinary word metadata passes' 0 'OK' { param($d) [IO.File]::WriteAllText("$d\Strings.xaml", $xaml.Replace('/>', '><!-- metadata --></ResourceDictionary>')) }
    Test-Case 'code file fails' 1 'file type not allowed' { param($d) [IO.File]::WriteAllText("$d\Hack.cs", '') }
    Test-Case 'x:Class fails' 1 'contains code' { param($d) [IO.File]::WriteAllText("$d\Layout.xaml", $xaml.Replace('/>', ' x:Class="A.B"/>')) }
    Test-Case 'foreign namespace fails' 1 'namespace not allowed' { param($d) [IO.File]::WriteAllText("$d\Layout.xaml", $xaml.Replace('/>', ' xmlns:p="clr-namespace:System.Diagnostics;assembly=System"/>')) }
    Test-Case 'app namespace passes' 0 'OK' { param($d) [IO.File]::WriteAllText("$d\Layout.xaml", $xaml.Replace('/>', ' xmlns:a="clr-namespace:Teleinsta.App.Controls;assembly=Teleinsta.App"/>')) }
    Test-Case 'broken XAML fails' 1 'invalid XAML' { param($d) [IO.File]::WriteAllText("$d\Layout.xaml", '<Grid>') }
    Test-Case 'wrong id fails' 1 'id must match' { param($d) $p = "$d\theme.json"; [IO.File]::WriteAllText($p, [IO.File]::ReadAllText($p).Replace('"id":"demo"', '"id":"other"')) }
} finally {
    if (Test-Path -LiteralPath $temp) { Remove-Item -LiteralPath $temp -Recurse -Force }
}
if ($script:failures) { exit 1 }
exit 0
