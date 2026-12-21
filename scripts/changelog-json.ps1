# ConvertTo-AgentChangelog: CHANGELOG.md -> the website's src/data/agent-changelog.json (dot-source it, together with matrix-json.ps1
# for the JSON text). Used by scripts/export-website-data.ps1.
#
# The website shows a curated changelog: a summary per release, repository-internal entries left out, some entries shortened or merged
# and linked to its own pages. That curation is written in CHANGELOG.md itself as HTML comments, which GitHub does not show:
#
#   <!-- website:summary: TEXT -->   on a line of its own under the version heading: the summary of the release.
#   <!-- website:skip -->           at the end of a bullet: the website leaves the bullet out.
#   <!-- website:text: TEXT -->     at the end of a bullet: the website shows TEXT instead of the bullet. Several bullets that are one
#                                   entry on the website: TEXT on the first one, website:skip on the others.
#
# Inside a marker, write a hyphen that follows a hyphen as &#45; (so --flag is -&#45;flag): a comment must not contain two hyphens in a row.
# Items keep the order of CHANGELOG.md. A bullet without a marker is shown as written: its wrapped lines joined with one space, a relative
# link (docs/...) made a link to the file in the repository.
#
# Which versions are generated:
#   - a version section with at least one marker is generated from its bullets;
#   - a version section without a marker, that the existing website file already has, is copied from it unchanged;
#   - a version section without a marker, that the website file does not have, is generated from its bullets, but only once its tag
#     v<version> exists (a release is added to the website when it is released);
#   - [Unreleased] is never exported.

function ConvertTo-AgentChangelog {
    param(
        [Parameter(Mandatory = $true)][string]$Markdown,
        $Existing = $null,
        [string[]]$Tags = @()
    )

    $repoUrl = "https://github.com/AutomateThePlanet/BELLATRIX-Agent"
    $decode = { param($s) $s.Replace("&#45;", "-").Trim() }

    # --- Read the sections: version, date, summary marker, groups of bullets (wrapped lines joined).
    $sections = New-Object System.Collections.ArrayList
    $section = $null; $group = $null; $item = $null
    foreach ($line in ($Markdown -split "`r?`n")) {
        if ($line -match '^## \[(?<v>\d+\.\d+\.\d+)\] - (?<d>\d{4}-\d{2}-\d{2})\s*$') {
            $section = @{ Version = $Matches["v"]; Date = $Matches["d"]; Summary = $null; Marked = $false; Groups = (New-Object System.Collections.ArrayList) }
            [void]$sections.Add($section)
            $group = $null; $item = $null
            continue
        }
        if ($line -match '^## ') { $section = $null; $group = $null; $item = $null; continue }   # [Unreleased], or any other heading
        if ($null -eq $section) { continue }
        if ($line -match '^### (?<t>.+?)\s*$') {
            $group = @{ Type = $Matches["t"]; Items = (New-Object System.Collections.ArrayList) }
            [void]$section.Groups.Add($group)
            $item = $null
            continue
        }
        if ($line -match '^<!-- website:summary: (?<s>.*) -->\s*$') {
            $section.Summary = & $decode $Matches["s"]
            $section.Marked = $true
            continue
        }
        if ($null -eq $group) { continue }
        if ($line -match '^- (?<t>.*)$') {
            $item = @{ Text = $Matches["t"].Trim() }
            [void]$group.Items.Add($item)
        }
        elseif ($null -ne $item -and $line -match '^\s+\S') {
            $item.Text += " " + $line.Trim()
        }
        else {
            $item = $null
        }
    }

    # --- Apply the bullet markers.
    foreach ($s in $sections) {
        foreach ($g in $s.Groups) {
            $shown = New-Object System.Collections.ArrayList
            foreach ($i in $g.Items) {
                $text = $i.Text
                $skip = $text -match '<!-- website:skip -->'
                $override = [regex]::Match($text, '<!-- website:text: (?<t>.*?) -->')
                if ($skip -or $override.Success) { $s.Marked = $true }
                if ($skip) { continue }
                if ($override.Success) {
                    [void]$shown.Add((& $decode $override.Groups["t"].Value))
                    continue
                }
                $text = $text.Trim()
                $text = [regex]::Replace($text, '\]\((?!https?://|#|/|mailto:)([^)\s]+)\)', ("](" + $repoUrl + "/blob/main/" + '$1' + ")"))
                [void]$shown.Add($text)
            }
            $g.Shown = $shown
        }
    }

    # --- Build the releases.
    $existingReleases = @()
    if ($null -ne $Existing -and $null -ne $Existing.releases) { $existingReleases = @($Existing.releases) }
    $releases = New-Object System.Collections.ArrayList
    foreach ($s in $sections) {
        $old = $existingReleases | Where-Object { $_.version -eq $s.Version } | Select-Object -First 1
        if (-not $s.Marked -and $null -ne $old) {
            [void]$releases.Add($old)
            continue
        }
        if (-not $s.Marked -and ($Tags -notcontains ("v" + $s.Version))) {
            Write-Warning "CHANGELOG $($s.Version) has no website markers and no tag v$($s.Version): left out of the website changelog."
            continue
        }

        $entry = [ordered]@{ version = $s.Version; date = $s.Date }
        if ($null -ne $old -and $old.release) { $entry["release"] = $old.release }
        elseif ($Tags -contains ("v" + $s.Version)) { $entry["release"] = "$repoUrl/releases/tag/v$($s.Version)" }
        if ($s.Summary) { $entry["summary"] = $s.Summary }
        $groups = New-Object System.Collections.ArrayList
        foreach ($g in $s.Groups) {
            if ($g.Shown.Count -eq 0) { continue }
            [void]$groups.Add([pscustomobject][ordered]@{ type = $g.Type; items = [string[]]@($g.Shown) })
        }
        $entry["groups"] = $groups.ToArray()
        [void]$releases.Add([pscustomobject]$entry)
    }

    return [pscustomobject][ordered]@{
        '$comment' = "Written by BELLATRIX-Agent scripts/export-website-data.ps1 from CHANGELOG.md. A version with website markers in CHANGELOG.md is generated from it; older versions are kept as they were. Add a version only once it is released (tag + GitHub release). Rendered by src/pages/agent/changelog.astro."
        changelog  = "$repoUrl/blob/main/CHANGELOG.md"
        releases   = $releases.ToArray()
    }
}
