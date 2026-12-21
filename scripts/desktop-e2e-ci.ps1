<#
.SYNOPSIS
  Steps of .github/workflows/desktop-e2e.yml (windows-latest): prepare WinAppDriver, fetch the BELLATRIX demo apps, run the
  desktop locator E2E. Runs on the CI runner only; AGENTS.md rule 1 keeps agents from running it on a developer machine.

.DESCRIPTION
  -Action Prepare  Uses the WinAppDriver the runner image ships; installs the pinned v1.2.1 MSI (SHA-256 checked) only when it
                   is missing. Checks the Developer Mode registry value and sets it when missing. Stops with a clear message when
                   either is still unusable: it never falls back to another driver.
  -Action Apps     Downloads the Bellatrix.Desktop.DemoApps NuGet package (BELLATRIX EULA; downloaded at run time, never committed),
                   verifies its SHA-512, extracts the two sample .exe files and exports BELLATRIX_E2E_WPF_APP /
                   BELLATRIX_E2E_WINFORMS_APP. Also builds tests/fixtures/desktop-sample-app (BELLATRIX_E2E_SAMPLE_APP, and
                   tests/fixtures/desktop-verbs-app (BELLATRIX_E2E_VERBS_APP)).
                   The apps are started by WinAppDriver from the test, not here.
  -Action Run      Starts WinAppDriver on 127.0.0.1:4723, waits for /status, runs DesktopLocatorE2ETests, stops the driver.
  Needs BELLATRIX_E2E_EXE (the built bellatrix.exe) for -Action Run.
#>
param(
    [Parameter(Mandatory)][ValidateSet("Prepare", "Apps", "Run")][string]$Action
)
$ErrorActionPreference = "Stop"
$repo = Split-Path -Parent $PSScriptRoot
$out = Join-Path $repo "artifacts/desktop-e2e"
New-Item -ItemType Directory -Force -Path $out, (Join-Path $repo "artifacts/test-results") | Out-Null

# Pinned downloads. The MSI digest is the SHA-256 of the v1.2.1 release asset (the release publishes none).
$WadMsiUrl = "https://github.com/microsoft/WinAppDriver/releases/download/v1.2.1/WindowsApplicationDriver_1.2.1.msi"
$WadMsiSha256 = "a76a8f4e44b29bad331acf6b6c248fcc65324f502f28826ad2acd5f3c80857fe"
$DemoAppsUrl = "https://api.nuget.org/v3-flatcontainer/bellatrix.desktop.demoapps/1.3.1/bellatrix.desktop.demoapps.1.3.1.nupkg"
$DemoAppsSha512 = "1c137a5842e12ca98a792b3c764efbd0dee11abc6b2452959d6e445b5e849fb88dc7fa2cc8723af3c957d1f0b0a944cb1a78318f2fe9117519d7f46d2e539cff"
$WadExe = Join-Path ${env:ProgramFiles(x86)} "Windows Application Driver\WinAppDriver.exe"

function Get-Hash($path, $algorithm) { (Get-FileHash -Algorithm $algorithm -Path $path).Hash.ToLowerInvariant() }

switch ($Action) {
    "Prepare" {
        if (Test-Path $WadExe) {
            Write-Host "WinAppDriver found on the runner: $((Get-Item $WadExe).VersionInfo.FileVersion)"
        } else {
            Write-Host "WinAppDriver is not on the runner; installing the pinned v1.2.1 MSI."
            $msi = Join-Path $env:RUNNER_TEMP "WindowsApplicationDriver_1.2.1.msi"
            Invoke-WebRequest -Uri $WadMsiUrl -OutFile $msi
            $actual = Get-Hash $msi SHA256
            if ($actual -ne $WadMsiSha256) { throw "WinAppDriver MSI SHA-256 mismatch: expected $WadMsiSha256, got $actual" }
            $p = Start-Process msiexec.exe -ArgumentList @("/i", "`"$msi`"", "/qn", "/norestart", "/l*v", "`"$out\wad-msi.log`"") -Wait -PassThru
            if ($p.ExitCode -ne 0) { throw "STOP: the WinAppDriver MSI install failed (exit $($p.ExitCode)); see wad-msi.log. No other driver is tried." }
            if (-not (Test-Path $WadExe)) { throw "STOP: WinAppDriver.exe is still missing after the MSI install. No other driver is tried." }
            Write-Host "Installed WinAppDriver $((Get-Item $WadExe).VersionInfo.FileVersion)"
        }

        $key = "HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\AppModelUnlock"
        $name = "AllowDevelopmentWithoutDevLicense"
        $value = (Get-ItemProperty -Path $key -Name $name -ErrorAction SilentlyContinue).$name
        if ($value -ne 1) {
            Write-Host "Developer Mode is off ($name = '$value'); enabling it."
            if (-not (Test-Path $key)) { New-Item -Path $key -Force | Out-Null }
            Set-ItemProperty -Path $key -Name $name -Type DWord -Value 1
            $value = (Get-ItemProperty -Path $key -Name $name).$name
        }
        if ($value -ne 1) { throw "STOP: Developer Mode could not be enabled ($name = '$value'). No other driver is tried." }
        Write-Host "Developer Mode: on"
    }

    "Apps" {
        $nupkg = Join-Path $env:RUNNER_TEMP "demoapps.nupkg"
        Invoke-WebRequest -Uri $DemoAppsUrl -OutFile $nupkg
        $actual = Get-Hash $nupkg SHA512
        if ($actual -ne $DemoAppsSha512) { throw "Bellatrix.Desktop.DemoApps SHA-512 mismatch: expected $DemoAppsSha512, got $actual" }

        $dest = Join-Path $env:RUNNER_TEMP "desktop-apps"
        New-Item -ItemType Directory -Force -Path $dest | Out-Null
        Add-Type -AssemblyName System.IO.Compression.FileSystem
        $zip = [IO.Compression.ZipFile]::OpenRead($nupkg)
        try {
            foreach ($entry in @("demos/Wpf/WPFSampleApp.exe", "demos/WinForms/WindowsFormsSampleApp.exe")) {
                $e = $zip.GetEntry($entry)
                if (-not $e) { throw "$entry is not in the package" }
                [IO.Compression.ZipFileExtensions]::ExtractToFile($e, (Join-Path $dest (Split-Path $entry -Leaf)), $true)
            }
        } finally { $zip.Dispose() }
        "BELLATRIX_E2E_WPF_APP=$(Join-Path $dest 'WPFSampleApp.exe')" | Out-File -Append -Encoding utf8 $env:GITHUB_ENV
        "BELLATRIX_E2E_WINFORMS_APP=$(Join-Path $dest 'WindowsFormsSampleApp.exe')" | Out-File -Append -Encoding utf8 $env:GITHUB_ENV
        Write-Host "Sample apps extracted to $dest"

        # The in-repo sample: the locator cases (class only, scoped control type, generated id) the demo apps do not have.
        $sample = Join-Path $dest "sample"
        & dotnet build (Join-Path $repo "tests/fixtures/desktop-sample-app/BellatrixSampleApp.csproj") --configuration Release --output $sample
        if ($LASTEXITCODE -ne 0) { throw "The in-repo sample app did not build." }
        "BELLATRIX_E2E_SAMPLE_APP=$(Join-Path $sample 'BellatrixSampleApp.exe')" | Out-File -Append -Encoding utf8 $env:GITHUB_ENV
        Write-Host "Sample app built to $sample"

        # The verbs window: one control and one visible effect per desktop element verb (DesktopVerbsE2ETests).
        $verbs = Join-Path $dest "verbs"
        & dotnet build (Join-Path $repo "tests/fixtures/desktop-verbs-app/BellatrixVerbsApp.csproj") --configuration Release --output $verbs
        if ($LASTEXITCODE -ne 0) { throw "The in-repo verbs app did not build." }
        "BELLATRIX_E2E_VERBS_APP=$(Join-Path $verbs 'BellatrixVerbsApp.exe')" | Out-File -Append -Encoding utf8 $env:GITHUB_ENV
        Write-Host "Verbs app built to $verbs"
    }

    "Run" {
        $wad = Start-Process -FilePath $WadExe -ArgumentList @("127.0.0.1", "4723") -PassThru -RedirectStandardOutput (Join-Path $out "winappdriver.log") -RedirectStandardError (Join-Path $out "winappdriver.err.log")
        try {
            $ready = $false
            foreach ($i in 1..30) {
                try { Invoke-RestMethod -Uri "http://127.0.0.1:4723/status" -TimeoutSec 2 | ConvertTo-Json -Depth 5 | Out-File (Join-Path $out "wad-status.json"); $ready = $true; break } catch { Start-Sleep -Seconds 2 }
            }
            if (-not $ready) { throw "WinAppDriver did not answer /status on 127.0.0.1:4723 within 60 s" }

            $env:BELLATRIX_E2E_ARTIFACTS = Join-Path $out "recordings"
            & dotnet test (Join-Path $repo "tests/Bellatrix.Cli.E2E") --configuration Release --no-build `
                --filter "FullyQualifiedName~DesktopLocatorE2ETests|FullyQualifiedName~DesktopVerbsE2ETests|FullyQualifiedName~DesktopWireProbeE2ETests" `
                --logger "trx;LogFileName=desktop.trx" --results-directory (Join-Path $repo "artifacts/test-results")
            exit $LASTEXITCODE
        } finally {
            if ($wad -and -not $wad.HasExited) { Stop-Process -Id $wad.Id -Force -ErrorAction SilentlyContinue }
        }
    }
}
