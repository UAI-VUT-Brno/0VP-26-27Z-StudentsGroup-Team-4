<#
.SYNOPSIS
  Local security check of the project (the same checks run in CI).
.EXAMPLE
  powershell -ExecutionPolicy Bypass -File scripts/security-scan.ps1
#>

param(
    # Set in CI: a missing gitleaks is an error, not just a warning.
    [switch]$RequireGitleaks
)

$ErrorActionPreference = 'Stop'
Set-Location (Split-Path -Parent $PSScriptRoot)   # repository root
$failed = $false

Write-Host '==> [1/3] Vulnerable NuGet packages'

dotnet restore UAI.ZeroVP.sln
if ($LASTEXITCODE -ne 0) {
    Write-Host 'Restore failed (probably a vulnerable package, see the NU190x errors above).' -ForegroundColor Red
    $failed = $true
}
else {
    # JSON output does not depend on the SDK language, so it can be parsed reliably.
    $json = dotnet list UAI.ZeroVP.sln package --vulnerable --include-transitive --format json --output-version 1 |
        Out-String | ConvertFrom-Json

    $findings = foreach ($project in $json.projects) {
        foreach ($fw in $project.frameworks) {
            foreach ($pkg in (@($fw.topLevelPackages) + @($fw.transitivePackages))) {
                foreach ($v in $pkg.vulnerabilities) {
                    [pscustomobject]@{
                        Project  = Split-Path $project.path -Leaf
                        Package  = $pkg.id
                        Version  = $pkg.resolvedVersion
                        Severity = $v.severity
                        Advisory = $v.advisoryurl
                    }
                }
            }
        }
    }

    if ($findings) {
        $findings | Format-Table -AutoSize | Out-String | Write-Host
        $failed = $true
    }
    else {
        Write-Host 'OK: no known vulnerabilities.' -ForegroundColor Green
    }
}

Write-Host ''
Write-Host '==> [2/3] Static code analysis (Roslyn security analyzers)'

dotnet build UAI.ZeroVP.sln --configuration Release --nologo
if ($LASTEXITCODE -ne 0) {
    Write-Host 'Build failed (probably a finding of a security analyzer CA3xxx/CA5xxx, see the errors above).' -ForegroundColor Red
    $failed = $true
}
else {
    Write-Host 'OK: the analyzers found no security problems.' -ForegroundColor Green
}
Write-Host ''

Write-Host ""
Write-Host '==> [3/3] Secret detection (Gitleaks)'
$skipped = $false

if (Get-Command gitleaks -ErrorAction SilentlyContinue) {
    # gitleaks logs to stderr; in Windows PowerShell 5.1 that would throw with 'Stop'.
    $prevPref = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    $gitleaksOutput = gitleaks detect --source . --no-banner --verbose 2>&1
    $gitleaksExit = $LASTEXITCODE
    $ErrorActionPreference = $prevPref

    if ($gitleaksExit -ne 0) {
        $gitleaksOutput | ForEach-Object { Write-Host $_ }
        Write-Host 'Error: leaked secrets found!' -ForegroundColor Red
        $failed = $true
    }
    else {
        Write-Host 'OK: no secrets found.' -ForegroundColor Green
    }
}
elseif ($RequireGitleaks) {
    Write-Host "Error: 'gitleaks' is not installed and is required (-RequireGitleaks)." -ForegroundColor Red
    $failed = $true
}
else {
    Write-Host "Warning: 'gitleaks' is not installed, the secret check was SKIPPED." -ForegroundColor Yellow
    Write-Host '  Install: winget install gitleaks'
    $skipped = $true
}
Write-Host ''

if ($failed) {
    Write-Host 'SECURITY SCAN: FAILED' -ForegroundColor Red
    exit 1
}
if ($skipped) {
    Write-Host 'SECURITY SCAN: OK (but the secret check was skipped)' -ForegroundColor Yellow
    exit 0
}
Write-Host 'SECURITY SCAN: OK' -ForegroundColor Green

