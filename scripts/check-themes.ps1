# Validates theme packages: structure, no executable code, no text revealing the real chat source.
param(
    [string]$Root = (Join-Path $PSScriptRoot '..\themes'),
    [string]$Theme,
    [switch]$Partial
)
$ErrorActionPreference = 'Stop'

$required = 'theme.json', 'Layout.xaml', 'Colors.xaml', 'Strings.xaml'
$allowedExtensions = '.xaml', '.json', '.png', '.jpg', '.jpeg', '.ico', '.ttf', '.otf', '.md'
$sourceNames = '(?i)instagram|messenger|facebook|beeper|\b(meta|threads)\b'
$codeInXaml = 'x:Class\b|x:Code\b|ObjectDataProvider|XamlReader'
$allowedClr = '^clr-namespace:(Teleinsta\.[\w.]+(;assembly=Teleinsta\.[\w.]+)?|System;assembly=(mscorlib|System\.Runtime|System\.Private\.CoreLib))$'
$problems = New-Object Collections.Generic.List[string]

if (-not (Test-Path -LiteralPath $Root)) { Write-Output 'SKIP themes: no themes folder yet'; exit 0 }
$packages = @(Get-ChildItem -LiteralPath $Root -Directory | Where-Object { -not $Theme -or $_.Name -eq $Theme })
if ($Theme -and $packages.Count -eq 0) { Write-Output "FAIL theme '$Theme' not found"; exit 1 }

foreach ($package in $packages) {
    $id = $package.Name
    if ($id -cnotmatch '^[a-z0-9]+(-[a-z0-9]+)*$') { $problems.Add("${id}: folder name must be lowercase letters, digits and '-'") }

    if (-not $Partial) {
        foreach ($name in $required) {
            if (-not (Test-Path -LiteralPath (Join-Path $package.FullName $name))) { $problems.Add("${id}: missing $name") }
        }
    }

    foreach ($file in Get-ChildItem -LiteralPath $package.FullName -Recurse -File) {
        $label = "$id/" + $file.FullName.Substring($package.FullName.Length + 1).Replace('\', '/')
        if ($allowedExtensions -notcontains $file.Extension) { $problems.Add("${label}: file type not allowed"); continue }
        if ($file.Name -match $sourceNames) { $problems.Add("${label}: file name reveals the chat source") }
        if ($file.Extension -notin '.xaml', '.json') { continue }

        $text = [IO.File]::ReadAllText($file.FullName)
        $hit = [regex]::Match($text, $sourceNames)
        if ($hit.Success) { $problems.Add("${label}: contains '$($hit.Value)', which reveals the chat source") }

        if ($file.Extension -eq '.xaml') {
            try { $xml = New-Object Xml.XmlDocument; $xml.LoadXml($text) }
            catch { $problems.Add("${label}: invalid XAML: $($_.Exception.Message)") }
            if ($text -match $codeInXaml) { $problems.Add("${label}: contains code, not allowed: $($Matches[0])") }
            foreach ($clr in [regex]::Matches($text, 'clr-namespace:[^"'']+')) {
                if ($clr.Value -notmatch $allowedClr) { $problems.Add("${label}: namespace not allowed: $($clr.Value)") }
            }
        }
    }

    $manifestPath = Join-Path $package.FullName 'theme.json'
    if (Test-Path -LiteralPath $manifestPath) {
        try { $manifest = [IO.File]::ReadAllText($manifestPath) | ConvertFrom-Json }
        catch { $problems.Add("$id/theme.json: invalid JSON"); continue }
        foreach ($field in 'id', 'name', 'contractVersion', 'windowTitle', 'icon', 'notificationStyle') {
            if (-not $manifest.$field) { $problems.Add("$id/theme.json: missing '$field'") }
        }
        if ($manifest.id -and $manifest.id -cne $id) { $problems.Add("$id/theme.json: id must match the folder name") }
        if (-not $Partial -and $manifest.icon -and -not (Test-Path -LiteralPath (Join-Path $package.FullName $manifest.icon))) {
            $problems.Add("$id/theme.json: icon file not found")
        }
    }
}

if ($problems.Count) { $problems | ForEach-Object { Write-Output "FAIL $_" }; exit 1 }
Write-Output "OK   themes: $($packages.Count) package(s)"
exit 0
