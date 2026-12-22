# PostToolUse hook: validates the file Claude just edited. Exit 2 sends stderr back to Claude.
$ErrorActionPreference = 'Stop'
$reader = New-Object IO.StreamReader([Console]::OpenStandardInput(), [Text.Encoding]::UTF8)
$payload = $reader.ReadToEnd() | ConvertFrom-Json
$path = $payload.tool_input.file_path
if (-not $path -or -not (Test-Path -LiteralPath $path -PathType Leaf)) { exit 0 }

$root = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
$full = (Resolve-Path -LiteralPath $path).Path
if (-not $full.StartsWith($root + '\', [StringComparison]::OrdinalIgnoreCase)) { exit 0 }
$relative = $full.Substring($root.Length + 1)

try {
    switch -Regex ([IO.Path]::GetExtension($full)) {
        '^\.(xaml|csproj|props|targets|slnx)$' { $xml = New-Object Xml.XmlDocument; $xml.Load($full) }
        '^\.json$' { [IO.File]::ReadAllText($full) | ConvertFrom-Json | Out-Null }
    }
} catch {
    [Console]::Error.WriteLine("Invalid file ${relative}: $($_.Exception.Message)")
    exit 2
}

if ($relative -match '^themes\\([^\\]+)\\') {
    # -Partial: a package is written one file at a time, so missing files are fine here.
    $output = & (Join-Path $root 'scripts\check-themes.ps1') -Theme $Matches[1] -Partial
    if ($LASTEXITCODE -ne 0) {
        [Console]::Error.WriteLine(($output -join "`n"))
        exit 2
    }
}
exit 0
