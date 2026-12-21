<#
.SYNOPSIS
  Copies the generated CLI data into the website's docs section. Never hand-edit the copies.

.DESCRIPTION
  Writes, into <Website>/src/data/:
    bellatrix-cli-help.json  = the output of `bellatrix help --json` of the installed (released) CLI
    agent-changelog.json     = CHANGELOG.md in the website's format (scripts/changelog-json.ps1): a version with website markers
                               (<!-- website:summary/skip/text -->) is generated, older versions are kept as they are in the file
    support-matrix.json      = the public fields of docs/support-matrix.json (languages, domains, agents, support,
                               footnotes). The `internal` verification tracking is not exported.
  The website's /agent/ pages render the CLI reference, the per-agent init layouts, what is supported and the changelog from
  these three files. Run it after each release (the CLI version must match this repo's csproj), then rebuild the site.

.EXAMPLE
  powershell -File scripts/export-website-data.ps1 -Website <path-to-website-repo>
  powershell -File scripts/export-website-data.ps1 -Website <path-to-website-repo> -Exe .\src\Bellatrix.Cli\bin\Release\net10.0\bellatrix.exe
#>
param(
    [Parameter(Mandatory = $true)][string]$Website,
    [string]$Exe = "bellatrix"
)
$ErrorActionPreference = "Stop"
$repo = Split-Path -Parent $PSScriptRoot
$utf8 = New-Object System.Text.UTF8Encoding($false)
$dataDir = Join-Path $Website "src\data"
if (-not (Test-Path $dataDir)) { throw "Website data folder not found: $dataDir" }

$csproj = [IO.File]::ReadAllText((Join-Path $repo "src\Bellatrix.Cli\Bellatrix.Cli.csproj"), $utf8)
$expected = [regex]::Match($csproj, "<Version>([^<]+)</Version>").Groups[1].Value
$help = [string](& $Exe help --json)
if ($LASTEXITCODE -ne 0) { throw "'$Exe help --json' failed." }
$version = ($help | ConvertFrom-Json).version
if ($version -ne $expected) { throw "'$Exe' is $version but this repo is ${expected}: install the released CLI first (dotnet tool update -g Bellatrix.Cli)." }

[IO.File]::WriteAllText((Join-Path $dataDir "bellatrix-cli-help.json"), $help.Trim() + "`n", $utf8)

. (Join-Path $PSScriptRoot "matrix-json.ps1")
$matrix = [IO.File]::ReadAllText((Join-Path $repo "docs\support-matrix.json"), $utf8) | ConvertFrom-Json
$public = [pscustomobject][ordered]@{
    '$comment'    = "Public fields of BELLATRIX-Agent docs/support-matrix.json, written by its scripts/export-website-data.ps1. Never hand-edit."
    schemaVersion = $matrix.schemaVersion
    updated       = $matrix.updated
    languages     = $matrix.languages
    domains       = $matrix.domains
    agents        = $matrix.agents
    support       = $matrix.support
    footnotes     = $matrix.footnotes
}
[IO.File]::WriteAllText((Join-Path $dataDir "support-matrix.json"), (ConvertTo-MatrixJson $public) + "`n", $utf8)
. (Join-Path $PSScriptRoot "changelog-json.ps1")
$changelogPath = Join-Path $dataDir "agent-changelog.json"
$existing = $null
if (Test-Path $changelogPath) { $existing = [IO.File]::ReadAllText($changelogPath, $utf8) | ConvertFrom-Json }
$tags = @()
try { $tags = @(& git -C $repo tag --list "v*") } catch { Write-Warning "git is not available: no tag is known, so a version without website markers is only taken from the existing file." }
$changelog = ConvertTo-AgentChangelog -Markdown ([IO.File]::ReadAllText((Join-Path $repo "CHANGELOG.md"), $utf8)) -Existing $existing -Tags $tags
[IO.File]::WriteAllText($changelogPath, (ConvertTo-MatrixJson $changelog) + "`n", $utf8)
Write-Host "Exported bellatrix $version help + support matrix + changelog to $dataDir"
