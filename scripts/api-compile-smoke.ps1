<#
.SYNOPSIS
  Compile smoke for the api domain: code written from the api skills compiles against the pinned frameworks.

.DESCRIPTION
  For C# and Java this script
    1. shallow-clones the framework at the ref pinned in framework-pins.json (BELLATRIX, BELLATRIX-Java) into a temp folder
       (the framework is only read; nothing is written outside the temp folder, the OutDir and the build caches),
    2. builds what the test project needs (Java: mvn install of bellatrix.api and the modules it needs into a dedicated local
       Maven repository; C#: the project reference builds Bellatrix.API from source),
    3. creates a minimal API test project and runs "bellatrix init --domains api" in it (the real CLI, built from this repository),
    4. takes the code examples out of the emitted skill and agent files, writes them into the project and builds it with the
       build command that init recorded in .bellatrix/config.json. No test is run and no API is called.

  Which examples are compiled (rules; the report lists every block):
    complete   a block that declares a type (class, interface, enum, record, @interface). Compiled as its own file with the
               imports that the same skill file shows (its own and its other blocks). A block without a namespace/package gets
               a generated one. A block that has its own namespace/package gets nothing added: a missing import fails the build.
    method     a block of test methods without an enclosing type (a [TestMethod] / @Test recipe). Compiled inside a generated
               test class that derives from the api test base class (fully qualified) and has the field the neighbouring complete
               example defines (_apiClientService). It gets only the imports that its own skill file shows, plus the smoke
               project's Models namespace, so a missing import in the file fails the build.
    imports    a block of only using/import lines: not compiled alone, it feeds the imports of its skill file.
    fragment   everything else (statements without a method, comments, json, yaml, bash, the csproj snippet). Excluded: it refers
               to variables or members that the surrounding test defines, so it cannot compile alone.
    pom        (Java) the bellatrix.api dependency block: inserted into the smoke pom, so the snippet itself is resolved.
  Support files that the reader writes themselves are generated: the models Album and Genre (the recipes use them). The
  placeholders {project.rootNamespace}, {project.rootPath}, {project.name} and {project.dir} are replaced by the recorded values.

  Output: <OutDir>/report.md (also appended to the GitHub step summary) and <OutDir>/<language>-build.log.
  Exit code 0 = every selected example compiled, 1 = a build failed, 2 = setup error.

.PARAMETER Language
  csharp, java or all (default).

.PARAMETER OutDir
  Report folder (default artifacts/api-compile-smoke).

.PARAMETER MavenRepo
  Local Maven repository for the framework build and the smoke project (default <OutDir>/m2, or BELLATRIX_SMOKE_M2). It is
  separate from ~/.m2, so the BELLATRIX jars of the pinned ref never replace the ones your own projects use.

.PARAMETER Keep
  Keep the temp folder (framework clones and generated projects) and print its path.

.EXAMPLE
  powershell -File scripts/api-compile-smoke.ps1 -Language csharp
#>
param(
    [ValidateSet("all", "csharp", "java")][string]$Language = "all",
    [string]$OutDir,
    [string]$MavenRepo = $env:BELLATRIX_SMOKE_M2,
    [switch]$Keep
)
$ErrorActionPreference = "Stop"
$repo = Split-Path -Parent $PSScriptRoot
if (-not $OutDir) { $OutDir = Join-Path $repo "artifacts/api-compile-smoke" }
if (-not $MavenRepo) { $MavenRepo = Join-Path $OutDir "m2" }
$utf8 = New-Object System.Text.UTF8Encoding($false)
$LF = [string][char]10
$BT = [string][char]96
$tagShape = '^v?\d+(\.\d+){1,3}$'

function Write-Text([string]$Path, [string]$Text) {
    $dir = Split-Path -Parent $Path
    if (-not (Test-Path $dir)) { New-Item -ItemType Directory -Path $dir -Force | Out-Null }
    [IO.File]::WriteAllText($Path, $Text, $utf8)
}

# Runs a native command; returns its exit code and output lines (stderr merged, no terminating errors).
function Invoke-Native([string]$File, [string[]]$Arguments, [string]$Cwd, [string]$LogPath) {
    $previous = $ErrorActionPreference
    $ErrorActionPreference = "Continue"
    Push-Location $Cwd
    try {
        $lines = @(& $File @Arguments 2>&1 | ForEach-Object { "$_" })
        $code = $LASTEXITCODE
    } finally { Pop-Location; $ErrorActionPreference = $previous }
    if ($LogPath) { Add-Content -Path $LogPath -Value $lines -Encoding utf8 }
    return [pscustomobject]@{ Code = $code; Lines = $lines }
}

function Invoke-Git([string[]]$GitArgs) {
    $r = Invoke-Native "git" $GitArgs (Get-Location).Path $null
    if ($r.Code -ne 0) { throw "git $($GitArgs -join ' ') failed: $($r.Lines -join ' ')" }
}

function Get-Framework([string]$Lang, [string]$Root) {
    $pins = (Get-Content -Raw -Encoding utf8 (Join-Path $repo "framework-pins.json") | ConvertFrom-Json).frameworks
    $pin = $pins.$Lang
    if (-not $pin) { throw "framework-pins.json has no entry for '$Lang'." }
    $dir = Join-Path $Root "framework-$Lang"
    Write-Host "Fetching $($pin.repo) at $($pin.ref) (shallow) ..."
    Invoke-Git @("init", "-q", $dir)
    Invoke-Git @("-C", $dir, "remote", "add", "origin", $pin.repo)
    if ($pin.ref -match $tagShape) { Invoke-Git @("-C", $dir, "fetch", "-q", "--depth", "1", "origin", "refs/tags/$($pin.ref):refs/tags/$($pin.ref)") }
    else { Invoke-Git @("-C", $dir, "fetch", "-q", "--depth", "1", "origin", $pin.ref) }
    Invoke-Git @("-C", $dir, "checkout", "-q", "--detach", "FETCH_HEAD")
    return [pscustomobject]@{ Dir = $dir; Ref = $pin.ref; Repo = $pin.repo }
}

# ---------------------------------------------------------------- extraction

# \x60 is the backtick: the fence of a markdown code block.
$fenceRx = '^\s*\x60{3}(\S*)\s*$'

function Get-FencedBlocks([string]$Text) {
    $blocks = New-Object System.Collections.Generic.List[object]
    $lines = $Text -split "\r?\n"
    $open = $null
    for ($i = 0; $i -lt $lines.Count; $i++) {
        if ($lines[$i] -match $fenceRx) {
            if ($null -eq $open) { $open = @{ Lang = $Matches[1]; Line = $i + 1; Lines = (New-Object System.Collections.Generic.List[string]) } }
            else { $blocks.Add([pscustomobject]@{ Lang = $open.Lang; Line = $open.Line; Lines = $open.Lines.ToArray() }); $open = $null }
        } elseif ($null -ne $open) { $open.Lines.Add($lines[$i]) }
    }
    return $blocks.ToArray()
}

$spec = @{
    csharp = @{
        Fences  = @("csharp", "cs")
        Import  = '^\s*(?:global\s+)?using\s+(?:static\s+)?[\w.]+\s*;\s*(?://.*)?$'
        Type    = '(?m)^\s*(?:(?:public|internal|private|protected|sealed|static|abstract|partial|file)\s+)*(?:class|interface|enum|record|struct)\s+(?<n>\w+)'
        Method  = '(?m)^\s*public\s+(?:async\s+)?(?:void|Task(?:<[^>]*>)?)\s+\w+\s*\('
        Package = '^\s*namespace\s+[\w.]+\s*;\s*$'
    }
    java = @{
        Fences  = @("java")
        Import  = '^\s*import\s+(?:static\s+)?[\w.*]+\s*;\s*(?://.*)?$'
        Type    = '(?m)^\s*(?:(?:public|private|protected|final|abstract|static)\s+)*(?:class|interface|enum|record|@interface)\s+(?<n>\w+)'
        Method  = '(?m)^\s*public\s+(?:static\s+)?void\s+\w+\s*\('
        Package = '^\s*package\s+[\w.]+\s*;\s*$'
    }
}

# The emitted api skills and the api agent of one language: {Name, Blocks[]} (Name = skill topic or "generator").
function Get-ApiExamples([string]$Root, [string]$Lang, [hashtable]$Values) {
    $s = $spec[$Lang]
    $files = @(Get-ChildItem -Path (Join-Path $Root ".claude/skills") -Recurse -Filter "SKILL.md" | Where-Object { $_.Directory.Name -like "bellatrix-api-*" })
    $files += @(Get-ChildItem -Path (Join-Path $Root ".claude/agents") -Filter "bellatrix-api-*.md")
    if ($files.Count -ne 10) { throw "Expected 9 api skills and 1 api agent under $Root/.claude, found $($files.Count) files." }
    $result = @()
    foreach ($f in $files) {
        $isSkill = $f.Name -eq "SKILL.md"
        $name = if ($isSkill) { $f.Directory.Name -replace '^bellatrix-api-', '' } else { "generator" }
        $shown = if ($isSkill) { "$name/SKILL.md" } else { $f.Name }
        $text = [IO.File]::ReadAllText($f.FullName)
        foreach ($k in $Values.Keys) { $text = $text.Replace($k, $Values[$k]) }
        $blocks = @()
        foreach ($b in (Get-FencedBlocks $text)) {
            $fence = $b.Lang.ToLowerInvariant()
            $body = $b.Lines -join $LF
            $kind = "fragment"; $reason = ""
            if ($s.Fences -contains $fence) {
                $code = @($b.Lines | Where-Object { $_.Trim() -ne "" -and $_.Trim() -notmatch '^(//|\*|/\*)' })
                if ($code.Count -gt 0 -and @($code | Where-Object { $_ -notmatch $s.Import }).Count -eq 0) { $kind = "imports" }
                elseif ($body -match $s.Type) { $kind = "complete" }
                elseif ($body -match $s.Method) { $kind = "method" }
                else { $reason = "statements without an enclosing method or type" }
            } elseif ($Lang -eq "java" -and $fence -eq "xml" -and $body -match 'bellatrix\.api') { $kind = "pom" }
            elseif ($fence -in @("csharp", "cs", "java")) { $reason = "code of another language" }
            else { $reason = "not compiled code ($(if ($fence) { $fence } else { 'plain text' }))" }
            $blocks += [pscustomobject]@{ Name = $name; Line = $b.Line; Lang = $fence; Kind = $kind; Reason = $reason; Lines = $b.Lines; Source = "$($shown):$($b.Line)" }
        }
        $result += [pscustomobject]@{ Name = $name; Blocks = $blocks }
    }
    return $result
}

function Get-ImportLines($Blocks, [string]$Lang) {
    $s = $spec[$Lang]
    return @($Blocks | Where-Object { $s.Fences -contains $_.Lang } | ForEach-Object { $_.Lines } |
        Where-Object { $_ -match $s.Import } | ForEach-Object { ($_ -replace '\s*//.*$', '').Trim() } | Select-Object -Unique)
}

# Writes every complete and method example into the project; returns what was written (for the report).
function New-ExampleFiles([string]$Lang, $Examples, [string]$ProjectDir, [string]$Ns) {
    $s = $spec[$Lang]
    $written = @()
    $n = 0
    foreach ($ex in $Examples) {
        $fileImports = Get-ImportLines $ex.Blocks $Lang
        foreach ($b in @($ex.Blocks | Where-Object { $_.Kind -in @("complete", "method") })) {
            $n++
            $body = @($b.Lines | Where-Object { $_ -notmatch $s.Import })
            $bodyText = $body -join $LF
            if ($Lang -eq "csharp") {
                if ($b.Kind -eq "complete") {
                    $hasNs = @($body | Where-Object { $_ -match $s.Package }).Count -gt 0
                    $head = @($fileImports)
                    if (-not $hasNs) { $head += "using $Ns.Models;" }
                    $text = (@($head | Select-Object -Unique) -join $LF) + $LF + $LF
                    if (-not $hasNs) { $text += "namespace $Ns.Smoke.Ex$n;" + $LF + $LF }
                    $text += $bodyText + $LF
                } else {
                    # A method fragment is compiled in the test framework it is written for (NUnit when it uses NUnit attributes).
                    $nunit = $bodyText -match '\[(?:TestFixture|TestCase|Test|Category)\b|Assert\.That\b|\bIs\.EqualTo\b'
                    $other = if ($nunit) { 'Microsoft\.VisualStudio\.TestTools\.UnitTesting|Bellatrix\.API\.MSTest' } else { 'NUnit\.Framework|Bellatrix\.API\.NUnit' }
                    $head = @(@($fileImports | Where-Object { $_ -notmatch $other }) + @("using $Ns.Models;") + $(if ($nunit) { @("using NUnit.Framework;") } else { @("using Microsoft.VisualStudio.TestTools.UnitTesting;") }) | Select-Object -Unique)
                    $attr = if ($nunit) { "[NUnit.Framework.TestFixture]" } else { "[Microsoft.VisualStudio.TestTools.UnitTesting.TestClass]" }
                    $baseType = if ($nunit) { "Bellatrix.API.NUnit.APITest" } else { "Bellatrix.API.MSTest.APITest" }
                    $text = ($head -join $LF) + $LF + $LF + "namespace $Ns.Smoke.Ex$n;" + $LF + $LF + $attr + $LF + "public class Fragment$n : $baseType" + $LF + "{" + $LF + "    private Bellatrix.Api.ApiClientService _apiClientService;" + $LF + $LF + $bodyText + $LF + "}" + $LF
                }
                $path = Join-Path $ProjectDir ("Examples/Ex{0:D2}_{1}_L{2}.cs" -f $n, $ex.Name, $b.Line)
            } else {
                $pkgLine = @($b.Lines | Where-Object { $_ -match $s.Package }) | Select-Object -First 1
                $pkg = if ($pkgLine) { ([regex]::Match($pkgLine, 'package\s+([\w.]+)')).Groups[1].Value } else { "$Ns.smoke.ex$n" }
                $bodyText = (@($body | Where-Object { $_ -notmatch $s.Package })) -join $LF
                if ($b.Kind -eq "complete") {
                    $head = @($fileImports)
                    if (-not $pkgLine) { $head += "import $Ns.models.*;" }
                    $type = ([regex]::Match(($b.Lines -join $LF), $s.Type)).Groups["n"].Value
                    $text = "package $pkg;" + $LF + $LF + (($head | Select-Object -Unique) -join $LF) + $LF + $LF + $bodyText + $LF
                } else {
                    $type = "Fragment$n"
                    $head = @($fileImports) + @("import $Ns.models.*;") | Select-Object -Unique
                    $text = "package $pkg;" + $LF + $LF + ($head -join $LF) + $LF + $LF + "public class $type extends solutions.bellatrix.api.infrastructure.junit.ApiTest {" + $LF + $bodyText + $LF + "}" + $LF
                }
                $path = Join-Path $ProjectDir ("src/test/java/{0}/{1}.java" -f ($pkg -replace '\.', '/'), $type)
            }
            Write-Text $path $text
            $written += [pscustomobject]@{ Source = $b.Source; Kind = $b.Kind; File = $path.Substring($ProjectDir.Length).TrimStart('\', '/').Replace('\', '/') }
        }
    }
    return $written
}

# ---------------------------------------------------------------- projects

function New-CSharpProject([string]$Dir, [string]$Framework) {
    $testsCsproj = [IO.File]::ReadAllText((Join-Path $Framework "tests/Bellatrix.API.Tests/Bellatrix.API.Tests.csproj"))
    $pkgs = @()
    foreach ($id in @("Microsoft.NET.Test.Sdk", "MSTest.TestAdapter", "MSTest.TestFramework", "RestSharp", "AutoFixture")) {
        $m = [regex]::Match($testsCsproj, 'Include="' + [regex]::Escape($id) + '"\s+Version="([^"]+)"')
        if (-not $m.Success) { throw "The framework's tests/Bellatrix.API.Tests project has no PackageReference $id." }
        $pkgs += "    <PackageReference Include=""$id"" Version=""$($m.Groups[1].Value)"" />"
    }
    $ref = (Join-Path $Framework "src/Bellatrix.Api/Bellatrix.API.csproj")
    $xml = @(
        '<Project Sdk="Microsoft.NET.Sdk">',
        '  <PropertyGroup>',
        '    <TargetFramework>net10.0</TargetFramework>',
        '    <ImplicitUsings>enable</ImplicitUsings>',
        '    <RootNamespace>Example.ApiSmoke</RootNamespace>',
        '    <IsPackable>false</IsPackable>',
        '    <NoWarn>NU1701;NU1702;NU1705;NU1608;NU1902;MSTEST0001</NoWarn>',
        '  </PropertyGroup>',
        '  <ItemGroup>') + $pkgs + @(
        '  </ItemGroup>',
        '  <ItemGroup>',
        "    <ProjectReference Include=""$ref"" />",
        '  </ItemGroup>',
        '  <!-- MSTest adds an implicit using for its namespace; the examples import what they use, and the NUnit variants must not clash with it. -->',
        '  <Target Name="NoMsTestImplicitUsing" BeforeTargets="GenerateGlobalUsings">',
        '    <ItemGroup><Using Remove="Microsoft.VisualStudio.TestTools.UnitTesting" /></ItemGroup>',
        '  </Target>',
        '</Project>')
    Write-Text (Join-Path $Dir "Example.ApiSmoke.csproj") (($xml -join $LF) + $LF)
    $models = @(
        'namespace Example.ApiSmoke.Models;', '',
        'public class Album { public int AlbumId { get; set; } public string Title { get; set; } public int ArtistId { get; set; } }',
        'public class Genre { public int GenreId { get; set; } public string Name { get; set; } }')
    Write-Text (Join-Path $Dir "Models/Models.cs") (($models -join $LF) + $LF)
}

function New-JavaPom([string]$Dir, [string]$DependencyXml, [string]$Framework) {
    $rootPom = [IO.File]::ReadAllText((Join-Path $Framework "pom.xml"))
    $corePom = [IO.File]::ReadAllText((Join-Path $Framework "bellatrix.core/pom.xml"))
    $junit = [regex]::Match($rootPom + $corePom, '<junit\.version>([^<]+)</junit\.version>').Groups[1].Value
    $rest = [regex]::Match($rootPom + $corePom, '<rest\.assured\.version>([^<]+)</rest\.assured\.version>').Groups[1].Value
    if (-not $junit -or -not $rest) { throw "Could not read junit.version / rest.assured.version from the BELLATRIX-Java poms." }
    $pom = @(
        '<project xmlns="http://maven.apache.org/POM/4.0.0">',
        '  <modelVersion>4.0.0</modelVersion>',
        '  <groupId>com.example</groupId>',
        '  <artifactId>apismoke</artifactId>',
        '  <version>1.0</version>',
        '  <properties>',
        '    <maven.compiler.source>19</maven.compiler.source>',
        '    <maven.compiler.target>19</maven.compiler.target>',
        '    <project.build.sourceEncoding>UTF-8</project.build.sourceEncoding>',
        '  </properties>',
        '  <dependencies>',
        $DependencyXml,
        '    <dependency><groupId>org.junit.jupiter</groupId><artifactId>junit-jupiter-params</artifactId><version>' + $junit + '</version><scope>test</scope></dependency>',
        '    <dependency><groupId>io.rest-assured</groupId><artifactId>json-schema-validator</artifactId><version>' + $rest + '</version><scope>test</scope></dependency>',
        '  </dependencies>',
        '</project>')
    Write-Text (Join-Path $Dir "pom.xml") (($pom -join $LF) + $LF)
}

$javaDefaultDependency = @(
    '    <dependency>', '      <groupId>solutions.bellatrix</groupId>', '      <artifactId>bellatrix.api</artifactId>',
    '      <version>1.0</version>', '      <scope>test</scope>', '    </dependency>') -join $LF

function New-JavaSupport([string]$Dir) {
    $base = Join-Path $Dir "src/test/java/com/example/apismoke"
    Write-Text (Join-Path $base "Placeholder.java") ("package com.example.apismoke;" + $LF + $LF + "class Placeholder {" + $LF + "}" + $LF)
    Write-Text (Join-Path $base "models/Album.java") ((@(
        "package com.example.apismoke.models;", "",
        "public class Album {", "    private int albumId;", "    private String title;", "    private int artistId;",
        "    public int getAlbumId() { return albumId; }", "    public void setAlbumId(int albumId) { this.albumId = albumId; }",
        "    public String getTitle() { return title; }", "    public void setTitle(String title) { this.title = title; }",
        "    public int getArtistId() { return artistId; }", "    public void setArtistId(int artistId) { this.artistId = artistId; }",
        "}") -join $LF) + $LF)
    Write-Text (Join-Path $base "models/Genre.java") ((@(
        "package com.example.apismoke.models;", "",
        "public class Genre {", "    private int genreId;", "    private String name;",
        "    public int getGenreId() { return genreId; }", "    public void setGenreId(int genreId) { this.genreId = genreId; }",
        "    public String getName() { return name; }", "    public void setName(String name) { this.name = name; }",
        "}") -join $LF) + $LF)
}

# ---------------------------------------------------------------- run

$languages = if ($Language -eq "all") { @("csharp", "java") } else { @($Language) }
$root = Join-Path ([IO.Path]::GetTempPath()) ("bellatrix-api-smoke-" + [guid]::NewGuid().ToString("N"))
New-Item -ItemType Directory -Path $root | Out-Null
New-Item -ItemType Directory -Path $OutDir -Force | Out-Null
$report = New-Object System.Collections.Generic.List[string]
$report.Add("# API compile smoke"); $report.Add("")
$exit = 0
try {
    Write-Host "Building the bellatrix CLI ..."
    $cli = Invoke-Native "dotnet" @("build", (Join-Path $repo "src/Bellatrix.Cli/Bellatrix.Cli.csproj"), "--configuration", "Release", "--nologo", "-v", "q") $repo $null
    if ($cli.Code -ne 0) { throw "Building Bellatrix.Cli failed: $(($cli.Lines | Select-Object -Last 15) -join ' ')" }
    $dll = @(Get-ChildItem -Path (Join-Path $repo "src/Bellatrix.Cli/bin/Release") -Recurse -Filter "bellatrix.dll" | Sort-Object LastWriteTime -Descending)[0]
    if (-not $dll) { throw "bellatrix.dll not found under src/Bellatrix.Cli/bin/Release." }

    foreach ($lang in $languages) {
        $log = Join-Path $OutDir "$lang-build.log"
        if (Test-Path $log) { Remove-Item $log -Force }
        $fw = Get-Framework $lang $root
        $work = Join-Path $root $lang
        New-Item -ItemType Directory -Path $work | Out-Null
        $started = Get-Date

        if ($lang -eq "java") {
            New-Item -ItemType Directory -Path $MavenRepo -Force | Out-Null
            Write-Host "Building BELLATRIX-Java bellatrix.api and its modules (mvn install -DskipTests) ..."
            $mvn = Invoke-Native "mvn" @("-B", "-q", "install", "-DskipTests", "-pl", "bellatrix.api", "-am", "-Dmaven.repo.local=$MavenRepo") $fw.Dir $log
            if ($mvn.Code -ne 0) { throw "Building the BELLATRIX-Java framework failed (see $log)." }
            $proj = Join-Path $work "api-smoke"
            New-JavaPom $proj $javaDefaultDependency $fw.Dir
            New-JavaSupport $proj
        } else {
            $proj = Join-Path $work "ApiSmoke"
            New-CSharpProject $proj $fw.Dir
        }

        # The real init: it finds the project by its BELLATRIX api reference and records it in .bellatrix/config.json.
        $init = Invoke-Native "dotnet" @($dll.FullName, "init", "--agent", "claude", "--language", $lang, "--domains", "api", "--no-interaction", "--out", $work) $repo $null
        if ($init.Code -ne 0) { throw "bellatrix init failed for $($lang): $($init.Lines -join ' ')" }
        $config = Get-Content -Raw -Encoding utf8 (Join-Path $work ".bellatrix/config.json") | ConvertFrom-Json
        $recorded = $config.domains.api.project
        if (-not $recorded) { throw "init did not record an api project for $($lang): $($init.Lines -join ' ')" }
        $ns = $recorded.rootNamespace
        if (-not $ns) { throw "init recorded no rootNamespace for the $lang api project." }
        $values = @{
            '{project.rootNamespace}' = $ns; '{project.rootPath}' = ($ns -replace '\.', '/')
            '{project.name}' = $recorded.name; '{project.dir}' = (Split-Path -Parent $recorded.path).Replace('\', '/')
        }

        $examples = Get-ApiExamples $work $lang $values
        if ($lang -eq "java") {
            $pomBlock = @($examples | ForEach-Object { $_.Blocks } | Where-Object { $_.Kind -eq "pom" }) | Select-Object -First 1
            if (-not $pomBlock) { throw "The Java project-structure skill shows no bellatrix.api pom dependency." }
            New-JavaPom $proj (($pomBlock.Lines | ForEach-Object { "    $_" }) -join $LF) $fw.Dir
        }
        $written = New-ExampleFiles $lang $examples $proj $ns
        if ($written.Count -eq 0) { throw "No complete or method examples were found for $lang." }

        Write-Host "Building the $lang smoke project: $($recorded.buildCommand)"
        $parts = @($recorded.buildCommand -split '\s+' | Where-Object { $_ })
        $buildArgs = @($parts | Select-Object -Skip 1)
        if ($lang -eq "java") { $buildArgs += "-B"; $buildArgs += "-Dmaven.repo.local=$MavenRepo" }
        $build = Invoke-Native $parts[0] $buildArgs $work $log
        $seconds = [int]((Get-Date) - $started).TotalSeconds

        $report.Add("## $lang"); $report.Add("")
        $report.Add("Framework: $($fw.Repo) at $BT$($fw.Ref)$BT. Build command (recorded by init): $BT$($recorded.buildCommand)$BT. Duration: $seconds s.")
        $report.Add("")
        $report.Add($(if ($build.Code -eq 0) { "**Result: all $($written.Count) examples compiled.**" } else { "**Result: BUILD FAILED.**" }))
        $report.Add("")
        $report.Add("| Source (emitted skill:line) | Kind | Compiled as |"); $report.Add("|---|---|---|")
        foreach ($w in $written) { $report.Add("| $($w.Source) | $($w.Kind) | $BT$($w.File)$BT |") }
        $report.Add("")
        $excluded = @($examples | ForEach-Object { $_.Blocks } | Where-Object { $_.Kind -eq "fragment" -and $spec[$lang].Fences -contains $_.Lang })
        $report.Add("Excluded $lang fragments ($($excluded.Count)), statements without a type or a method that use variables the surrounding test defines: $((($excluded | ForEach-Object { $_.Source }) -join ', ')).")
        $report.Add("")
        if ($build.Code -ne 0) {
            $exit = 1
            $report.Add("<details><summary>Build errors</summary>"); $report.Add("")
            $report.Add('~~~')
            $errors = @($build.Lines | Where-Object { $_ -match 'error' } | Select-Object -Unique | Select-Object -First 60)
            if ($errors.Count -eq 0) { $errors = @($build.Lines | Select-Object -Last 60) }
            foreach ($e in $errors) { $report.Add($e) }
            $report.Add('~~~'); $report.Add(""); $report.Add("</details>"); $report.Add("")
            Write-Host "$lang smoke: build failed"
            $errors | Select-Object -First 40 | ForEach-Object { Write-Host $_ }
        } else {
            Write-Host "$lang smoke: $($written.Count) examples compiled ($seconds s)"
        }
    }
} catch {
    Write-Host "api-compile-smoke: $($_.Exception.Message)"
    $report.Add("**Setup error:** $($_.Exception.Message)")
    $exit = 2
} finally {
    Write-Text (Join-Path $OutDir "report.md") (($report -join $LF) + $LF)
    if ($env:GITHUB_STEP_SUMMARY) { Add-Content -Path $env:GITHUB_STEP_SUMMARY -Value ($report -join $LF) -Encoding utf8 }
    if ($Keep) { Write-Host "Kept: $root" }
    elseif (Test-Path $root) { Remove-Item -Recurse -Force $root -ErrorAction SilentlyContinue }
}
exit $exit
