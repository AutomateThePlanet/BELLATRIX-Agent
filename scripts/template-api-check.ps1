<#
.SYNOPSIS
  Checks that every BELLATRIX API name the language templates use exists in the pinned framework sources.

.DESCRIPTION
  AGENTS.md rule 6. The templates under src/Bellatrix.Cli/Templates/lang/<language>/ are checked against the framework
  repository at the ref pinned in framework-pins.json (a 40-character commit SHA or a version tag): imports and
  namespaces, component types, attributes, base types, Type.Member (enums), app members and the Create*/Validate*/To*/Wait*
  families. Name level only (no overloads or signatures); see tools/Bellatrix.TemplateApiCheck.

  The framework repositories are only read, through git plumbing (ls-tree, cat-file): no checkout, no writes.
    - Local: pass -CSharpRepo / -JavaRepo / -TypeScriptRepo (or set BELLATRIX_REPO_CSHARP / _JAVA / _TYPESCRIPT) to existing
      clones that already have the pinned refs (git fetch --tags there first; this script never fetches into them).
    - Otherwise (CI): a fresh shallow clone of the public repository at the pinned ref goes to a temp folder that is
      removed at the end.

  Output: <OutDir>/report.json and report.md (default artifacts/template-api-check). Exit code 0 = clean, 1 = names missing
  at the pins (or a stale entry in framework-api-exceptions.json), 2 = setup error (pin file, ref, repository).

.PARAMETER RequireTags
  Fail unless every selected pin is a version tag. The release workflow passes it: a release is checked against framework
  releases. The rule is applied by the tool (--require-tags), after the pins are read: a pin marked "preview": true in
  framework-pins.json (a framework with no release tag yet, today TypeScript) may be a commit, and the log says so. C# and
  Java can not be marked preview.

.PARAMETER NoFail
  Report only: exit 0 even when names are missing (setup errors still exit 2).

.EXAMPLE
  powershell -File scripts/template-api-check.ps1 -CSharpRepo <clone> -JavaRepo <clone> -TypeScriptRepo <clone>
  pwsh scripts/template-api-check.ps1 -Language java
#>
param(
    [ValidateSet("all", "csharp", "java", "typescript")][string]$Language = "all",
    [string]$CSharpRepo = $env:BELLATRIX_REPO_CSHARP,
    [string]$JavaRepo = $env:BELLATRIX_REPO_JAVA,
    [string]$TypeScriptRepo = $env:BELLATRIX_REPO_TYPESCRIPT,
    [string]$OutDir,
    [switch]$RequireTags,
    [switch]$NoFail
)
$ErrorActionPreference = "Stop"
$repo = Split-Path -Parent $PSScriptRoot
if (-not $OutDir) { $OutDir = Join-Path $repo "artifacts/template-api-check" }

function Invoke-Git {
    param([string[]]$GitArgs)
    $previous = $ErrorActionPreference
    $ErrorActionPreference = "Continue"
    try {
        $output = & git @GitArgs 2>&1
        if ($LASTEXITCODE -ne 0) { throw "git $($GitArgs -join ' ') failed: $($output -join ' ')" }
        return $output
    } finally { $ErrorActionPreference = $previous }
}

$pinPath = Join-Path $repo "framework-pins.json"
$pins = (Get-Content -Raw -Encoding utf8 $pinPath | ConvertFrom-Json).frameworks
$languages = if ($Language -eq "all") { @("csharp", "java", "typescript") } else { @($Language) }
$local = @{ csharp = $CSharpRepo; java = $JavaRepo; typescript = $TypeScriptRepo }
$tagShape = '^v?\d+(\.\d+){1,3}$'
$cloneRoot = $null
$repoArgs = @()
$exit = 2
try {
    foreach ($lang in $languages) {
        $pin = $pins.$lang
        if (-not $pin) { throw "framework-pins.json has no entry for '$lang'." }
        $dir = $local[$lang]
        if ($dir) {
            if (-not (Test-Path $dir)) { throw "$lang repository '$dir' does not exist." }
            $null = Invoke-Git @("-C", $dir, "rev-parse", "--is-inside-work-tree")
            try { $null = Invoke-Git @("-C", $dir, "cat-file", "-e", "$($pin.ref)^{commit}") }
            catch { throw "$lang repository '$dir' does not have the pinned ref '$($pin.ref)'. Run: git -C <repository> fetch --tags origin" }
        } else {
            if (-not $cloneRoot) {
                $base = if ($env:RUNNER_TEMP) { $env:RUNNER_TEMP } else { [IO.Path]::GetTempPath() }
                $cloneRoot = Join-Path $base ("bellatrix-template-api-check-" + [guid]::NewGuid().ToString("N"))
                New-Item -ItemType Directory -Path $cloneRoot | Out-Null
            }
            $dir = Join-Path $cloneRoot $lang
            Write-Host "Fetching $($pin.repo) at $($pin.ref) (shallow) ..."
            $null = Invoke-Git @("init", "-q", $dir)
            $null = Invoke-Git @("-C", $dir, "remote", "add", "origin", $pin.repo)
            if ($pin.ref -match $tagShape) {
                $null = Invoke-Git @("-C", $dir, "fetch", "-q", "--depth", "1", "origin", "refs/tags/$($pin.ref):refs/tags/$($pin.ref)")
            } else {
                $null = Invoke-Git @("-C", $dir, "fetch", "-q", "--depth", "1", "origin", $pin.ref)
            }
        }
        $repoArgs += @("--repo", "$lang=$dir")
    }

    $toolArgs = @("--pins", $pinPath, "--templates", (Join-Path $repo "src/Bellatrix.Cli/Templates"),
        "--exceptions", (Join-Path $repo "framework-api-exceptions.json"), "--out", $OutDir, "--language", $Language) + $repoArgs
    if ($RequireTags) { $toolArgs += "--require-tags" }
    & dotnet run --project (Join-Path $repo "tools/Bellatrix.TemplateApiCheck") --configuration Release --no-launch-profile -- @toolArgs
    $exit = $LASTEXITCODE

    $summary = Join-Path $OutDir "report.md"
    if ($env:GITHUB_STEP_SUMMARY -and (Test-Path $summary)) { Get-Content -Raw -Encoding utf8 $summary | Add-Content -Encoding utf8 $env:GITHUB_STEP_SUMMARY }
} catch {
    Write-Host "template-api-check: $($_.Exception.Message)"
    $exit = 2
} finally {
    if ($cloneRoot -and (Test-Path $cloneRoot)) { Remove-Item -Recurse -Force $cloneRoot -ErrorAction SilentlyContinue }
}

if ($NoFail -and $exit -eq 1) { exit 0 }
exit $exit
