param(
    [int]$Port = 8080,
    [switch]$CompileOnly
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$backendDir = Join-Path $root "backend"

$sourceFiles = @(
    (Join-Path $backendDir "Models.cs"),
    (Join-Path $backendDir "Security.cs"),
    (Join-Path $backendDir "AiMatchingEngine.cs"),
    (Join-Path $backendDir "Database.cs"),
    (Join-Path $backendDir "Server.cs")
)

$usings = New-Object System.Collections.Generic.HashSet[string]
$bodies = New-Object System.Collections.Generic.List[string]

foreach ($file in $sourceFiles) {
    $lines = Get-Content -Path $file -Encoding UTF8
    $bodyLines = New-Object System.Collections.Generic.List[string]
    foreach ($line in $lines) {
        if ($line -match '^\s*using\s+[A-Za-z0-9_.]+\s*;\s*$') {
            [void]$usings.Add($line.Trim())
        } else {
            $bodyLines.Add($line)
        }
    }
    $bodies.Add(($bodyLines -join "`r`n"))
}

$combinedSource = (($usings | Sort-Object) -join "`r`n") + "`r`n`r`n" + ($bodies -join "`r`n")

Write-Host "Loading CampusFind AI backend..." -ForegroundColor Cyan
Add-Type -TypeDefinition $combinedSource -ReferencedAssemblies @(
    "System.Web.Extensions",
    "System.Core",
    "System.Net"
)
Write-Host "Backend ready." -ForegroundColor Green

if (-not $CompileOnly) {
    Write-Host "Starting CampusFind AI on http://localhost:$Port ..." -ForegroundColor Cyan
    [CampusFind.Program]::Main(@("--port=$Port", "--root=$root"))
}
