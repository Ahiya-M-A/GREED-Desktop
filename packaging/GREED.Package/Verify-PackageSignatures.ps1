[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string]$PackagePath,

    [Parameter(Mandatory = $true)]
    [string]$PayloadRoot,

    [string]$SignToolPath = 'signtool.exe'
)

$ErrorActionPreference = 'Stop'

if (-not (Test-Path -LiteralPath $PackagePath -PathType Leaf)) {
    throw "Package not found: $PackagePath"
}
if (-not (Test-Path -LiteralPath $PayloadRoot -PathType Container)) {
    throw "Published payload folder not found: $PayloadRoot"
}
if (-not (Get-Command $SignToolPath -ErrorAction SilentlyContinue)) {
    throw "SignTool was not found. Install the Windows SDK or pass -SignToolPath."
}

$executables = @(Get-ChildItem -LiteralPath $PayloadRoot -Recurse -File |
    Where-Object { $_.Extension -in '.exe', '.dll' })
if ($executables.Count -eq 0) {
    throw "No EXE or DLL payloads were found under $PayloadRoot."
}

$failures = [System.Collections.Generic.List[string]]::new()
foreach ($file in $executables) {
    $signature = Get-AuthenticodeSignature -LiteralPath $file.FullName
    if ($signature.Status -ne [System.Management.Automation.SignatureStatus]::Valid) {
        $failures.Add("PE signature status $($signature.Status): $($file.FullName)")
        continue
    }

    & $SignToolPath verify /pa /all /v $file.FullName | Out-Host
    if ($LASTEXITCODE -ne 0) {
        $failures.Add("SignTool verification failed (exit $LASTEXITCODE): $($file.FullName)")
    }
}

& $SignToolPath verify /pa /all /v (Resolve-Path -LiteralPath $PackagePath).Path | Out-Host
if ($LASTEXITCODE -ne 0) {
    $failures.Add("MSIX/MSIXBundle signature verification failed (exit $LASTEXITCODE): $PackagePath")
}

if ($failures.Count -gt 0) {
    $failures | ForEach-Object { Write-Host "FAIL: $_" }
    throw "Signature verification failed for $($failures.Count) item(s)."
}

Write-Host "Verified Authenticode signatures on $($executables.Count) PE file(s) and the package."
