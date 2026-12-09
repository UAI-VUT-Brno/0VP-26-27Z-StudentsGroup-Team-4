<#
.SYNOPSIS
  Verifies the whitespace-level rules of .editorconfig for tracked text files other than *.cs.
  `dotnet format --verify-no-changes` only validates C# files, so this covers the rest
  (Markdown, YAML, JSON, shell/PowerShell scripts, Dockerfile, nginx/TOML/props files, ...).
.DESCRIPTION
  Checked per file: UTF-8 without BOM, expected line endings (LF or CRLF as in .editorconfig),
  no mixed or lone CR line endings, final newline, no trailing whitespace.
  Exits with 1 when any violation is found. The same check runs in CI.
.EXAMPLE
  powershell -ExecutionPolicy Bypass -File scripts/verify-text-format.ps1
#>

$ErrorActionPreference = 'Stop'
Set-Location (Split-Path -Parent $PSScriptRoot)   # repository root

# Text files covered by the check (C# is validated by dotnet format; .sln is left to Visual Studio).
$textExtensions = @('.md', '.yml', '.yaml', '.json', '.sh', '.ps1', '.toml', '.conf', '.env',
    '.props', '.targets', '.csproj', '.http', '.txt')
$textNames = @('.editorconfig', '.gitignore', '.gitattributes', '.dockerignore', '.git-blame-ignore-revs')
# Verbatim recordings that are stored as they were produced.
$excludedPrefixes = @('docs/benchmark/transcripts/')

# Mirrors the LF rules of .editorconfig; everything else expects CRLF.
function Get-ExpectedEol {
    param([string]$Path)
    $name = [System.IO.Path]::GetFileName($Path)
    $ext = [System.IO.Path]::GetExtension($Path).ToLowerInvariant()
    if (@('.md', '.sh', '.conf', '.env') -contains $ext) { return 'LF' }
    if (@('Dockerfile', '.dockerignore', '.git-blame-ignore-revs', 'compose.yaml', 'docker-compose.yml') -contains $name) { return 'LF' }
    if ($name -like 'Dockerfile.*' -or $name -like 'compose.*.yaml' -or $name -like 'docker-compose.*.yml' -or $name -like '*.dockerignore') { return 'LF' }
    return 'CRLF'
}

function Test-IsCovered {
    param([string]$Path)
    foreach ($prefix in $excludedPrefixes) {
        if ($Path.StartsWith($prefix)) { return $false }
    }
    $name = [System.IO.Path]::GetFileName($Path)
    $ext = [System.IO.Path]::GetExtension($Path).ToLowerInvariant()
    if ($ext -eq '.cs') { return $false }
    return ($textExtensions -contains $ext) -or ($textNames -contains $name) -or
        $name -eq 'Dockerfile' -or $name -like 'Dockerfile.*' -or $name -like '*.dockerignore'
}

# Returns the list of rule violations of one file (empty list = OK).
function Test-TextFile {
    param([string]$Path)
    $problems = @()
    $bytes = [System.IO.File]::ReadAllBytes($Path)
    if ($bytes.Length -eq 0) { return $problems }

    if ($bytes.Length -ge 3 -and $bytes[0] -eq 0xEF -and $bytes[1] -eq 0xBB -and $bytes[2] -eq 0xBF) {
        $problems += 'BOM: file must be UTF-8 without BOM'
    }

    $strictUtf8 = New-Object System.Text.UTF8Encoding($false, $true)
    try { $text = $strictUtf8.GetString($bytes) }
    catch { return $problems + 'CHARSET: file is not valid UTF-8' }
    $text = $text.TrimStart([char]0xFEFF)

    $expected = Get-ExpectedEol -Path $Path
    $crlf = [regex]::Matches($text, "`r`n").Count
    $lfOnly = [regex]::Matches($text, "(?<!`r)`n").Count
    $crOnly = [regex]::Matches($text, "`r(?!`n)").Count
    $wrong = if ($expected -eq 'CRLF') { $lfOnly + $crOnly } else { $crlf + $crOnly }
    if ($wrong -gt 0) { $problems += "EOL: $wrong line(s) do not use $expected line endings" }

    if (-not $text.EndsWith("`n")) { $problems += 'FINAL NEWLINE: file must end with a newline' }

    $trailing = [regex]::Matches($text, "[ `t]+(?=`r?`n|\z)").Count
    if ($trailing -gt 0) { $problems += "WHITESPACE: $trailing line(s) with trailing whitespace" }

    return $problems
}

$files = @(git ls-files) | Where-Object { Test-IsCovered $_ }
if ($LASTEXITCODE -ne 0) { throw 'git ls-files failed (run the script inside the git repository).' }

$failedFiles = 0
foreach ($file in $files) {
    $problems = Test-TextFile -Path $file
    if ($problems.Count -eq 0) { continue }
    $failedFiles++
    foreach ($problem in $problems) {
        Write-Host "${file}: $problem" -ForegroundColor Red
        if ($env:GITHUB_ACTIONS -eq 'true') { Write-Host "::error file=$file::$problem" }
    }
}

if ($failedFiles -gt 0) {
    Write-Host "TEXT FORMAT CHECK: FAILED ($failedFiles file(s)). See .editorconfig for the rules." -ForegroundColor Red
    exit 1
}
Write-Host "TEXT FORMAT CHECK: OK ($(@($files).Count) files)" -ForegroundColor Green
