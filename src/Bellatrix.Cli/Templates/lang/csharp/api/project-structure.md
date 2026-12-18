# {project.name} — Current API Test Project Structure (C#)

This is the authoritative as-is snapshot of what exists in the API test project. Use it to decide whether to CREATE a new file or EDIT an existing one. It is NOT aspirational: add an entry only after the file is on disk.

> **First use:** `{project.*}` are the values of `domains.api.project` in `.bellatrix/config.json`; keep them. Fill the tables from the actual tree of `{project.dir}` (search `Tests/**/*.cs`, `Models/*.cs`, `Helpers/*.cs`).
>
> **Maintenance rule:** whenever you add a test class, model, helper or settings file during a generation workflow, update the matching table here in the same change.

---

## Top-Level Layout

```
{project.dir}/
├─ {project.name}.csproj
├─ testFrameworkSettings.Debug.json   # apiSettings (+ loggingSettings, ...); one file per build configuration
├─ TestsInitialize.cs                 # assembly setup/cleanup; starts the API under test only if the project does
├─ ManualTestCaseAttribute.cs         # [ManualTestCase("TC-XXX")] for SPECTRA traceability
├─ Helpers/                           # Categories, GlobalConstants (token names, ports), fixture factory
├─ Models/                            # classes for request and response bodies
└─ Tests/{FeatureArea}/               # test classes grouped by feature area
```

### Key facts
- **Base URL:** `apiSettings.baseUrl` in `testFrameworkSettings.<Configuration>.json` (see `bellatrix-api-client-and-config`)
- **Test base class:** `APITest` (`Bellatrix.API.NUnit` or `Bellatrix.API.MSTest`: use the one the project already references)
- **Client:** `App.GetApiClientService()` returns the `ApiClientService`; a request is a RestSharp `RestRequest`; a response is `MeasuredResponse` / `MeasuredResponse<T>`
- **Build check:** `{project.buildCommand}`

### Required project wiring

```xml
<PropertyGroup>
  <!-- Match the TargetFramework of the Bellatrix.API you reference. -->
  <TargetFramework>net10.0</TargetFramework>
  <IsPackable>false</IsPackable>
</PropertyGroup>

<ItemGroup>
  <PackageReference Include="Microsoft.NET.Test.Sdk" Version="…" />
  <!-- one test framework: MSTest.TestAdapter + MSTest.TestFramework, or NUnit + NUnit3TestAdapter -->
  <PackageReference Include="RestSharp" Version="…" />
  <PackageReference Include="AutoFixture" Version="…" /> <!-- only if the project generates test data with it -->
  <!-- plus a reference to Bellatrix.API: NuGet package or ProjectReference to Bellatrix.API.csproj -->
</ItemGroup>

<ItemGroup>
  <None Update="testFrameworkSettings.$(Configuration).json">
    <CopyToOutputDirectory>Always</CopyToOutputDirectory>
  </None>
</ItemGroup>
```

### `TestsInitialize.cs`

The BELLATRIX API samples start the API under test once per run and stop it afterwards. Do this only when the project already does; if the API is a shared or remote service there is nothing to start.

```csharp
using System.Diagnostics;
using System.IO;
using Bellatrix.Utilities;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace {project.rootNamespace};

[TestClass]
public class TestsInitialize
{
    private static Process _testApiProcess;

    [AssemblyInitialize]
    public static void AssemblyInitialize(TestContext testContext)
    {
        string workingDir = Path.Combine(ProcessProvider.GetEntryProcessApplicationPath(), "Demos", "TestAPI");
        _testApiProcess = ProcessProvider.StartProcess("dotnet", workingDir, " run", true);
        ProcessProvider.WaitPortToGetBusy(60715, 180000);
    }

    [AssemblyCleanup]
    public static void AssemblyCleanUp()
    {
        ProcessProvider.CloseProcess(_testApiProcess);
    }
}
```

The port is the one in `apiSettings.baseUrl`. It must be free before a run (see the run rules at the top).

### `ManualTestCaseAttribute.cs` (create once, root namespace)

```csharp
using System;

namespace {project.rootNamespace};

/// <summary>
/// Links an automated test to a SPECTRA manual test case for traceability.
/// Pure metadata: it does not parameterize the test (unlike a data-driven attribute).
/// </summary>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = true)]
public sealed class ManualTestCaseAttribute : Attribute
{
    public string TestCaseId { get; }

    public ManualTestCaseAttribute(string testCaseId)
    {
        TestCaseId = testCaseId;
    }
}
```

---

## Current Files (keep in sync)

| Folder | Files | Purpose |
|--------|-------|---------|
| `Tests/` | _(list the test classes)_ | one class per feature area |
| `Models/` | _(list the models)_ | request/response bodies |
| `Helpers/` | _(list the helpers)_ | categories, constants, fixtures |

## CREATE vs EDIT

| Situation | Action |
|-----------|--------|
| A test class for the feature area exists | **EDIT**: append test methods |
| No test class for the feature area | **CREATE** `Tests/{FeatureArea}/{FeatureArea}Tests.cs` |
| A model for the body exists | **REUSE**; add missing properties |
| No model for the body | **CREATE** `Models/{Name}.cs` |
| `ManualTestCaseAttribute.cs` missing and a TC-ID test is requested | **CREATE** it once |
| `testFrameworkSettings.*.json` has no `apiSettings` | **EDIT**: add the section (see `bellatrix-api-client-and-config`) |
