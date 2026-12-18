<!-- lang:target -->
## Target Project (C# / .NET)

All generated API tests, models and helpers go into the BELLATRIX API test project named in `.bellatrix/config.json` (`domains.api.project`; `{project.dir}` = the folder of its `path`):

```
{project.dir}/
  Tests/{FeatureArea}/{FeatureArea}Tests.cs
  Models/{ModelName}.cs
  Helpers/Categories.cs
  ManualTestCaseAttribute.cs
  TestsInitialize.cs
  testFrameworkSettings.Debug.json
```

- **Namespaces**: `{project.rootNamespace}.Tests`, `.Models`, `.Helpers`
- **Build command**: `{project.buildCommand}`
- **Base class**: `APITest` from `Bellatrix.API.NUnit` or `Bellatrix.API.MSTest`, whichever the project references; the client is `App.GetApiClientService()`
- **Style**: file-scoped namespaces (`namespace X;`), always brace control flow, no `Thread.Sleep`

<!-- lang:traceability -->
### C#: `[ManualTestCase("TC-XXX")]` + a category

The TC-ID marker is the project's `[ManualTestCase("TC-XXX")]` attribute (`ManualTestCaseAttribute.cs`, definition in `bellatrix-api-project-structure`; create it once if it does not exist). It is NOT `[TestCase]` / `[DataRow]`, which parameterize.

```csharp
using System.Net;
using Bellatrix.Api;
using Microsoft.VisualStudio.TestTools.UnitTesting;           // NUnit: using NUnit.Framework;
using RestSharp;

/// <summary>
/// Automates SPECTRA TC-310: Get an album by id
/// Source: docs/albums.md
/// Criteria: AC-012
/// </summary>
[TestMethod]
[ManualTestCase("TC-310")]
[TestCategory("Smoke")]
public void GetAlbumById_ReturnsTheRequestedAlbum()
{
    var response = App.GetApiClientService().Get<Album>(new RestRequest("api/Albums/10"));

    response.AssertStatusCode(HttpStatusCode.OK);
    Assert.AreEqual(10, response.Data.AlbumId);
}
```

NUnit projects use `[Test]` + `[Category("Smoke")]` with the same `[ManualTestCase("TC-XXX")]`. **BANNED:** two `[ManualTestCase]` on one method; `[TestCase("TC-310")]` or `[DataRow("TC-310")]` as the marker.

<!-- lang:automated-by -->
**Before:**
```yaml
---
id: TC-310
priority: high
tags: [albums]
component: albums
source_refs: [docs/albums.md]
criteria: [AC-012]
---
```

**After:**
```yaml
---
id: TC-310
priority: high
tags: [albums]
component: albums
source_refs: [docs/albums.md]
criteria: [AC-012]
automated_by:
  - {project.dir}/Tests/Albums/AlbumsTests.cs
---
```

<!-- lang:scan-pattern -->
```json
{
  "coverage": {
    "scan_patterns": [
      "[ManualTestCase(\"{id}\")]"
    ]
  }
}
```

> **Important:** the marker is `[ManualTestCase("TC-XXX")]`, the metadata-only attribute in `{project.dir}/ManualTestCaseAttribute.cs`. Do not use `[TestCase("TC-XXX")]` / `[DataRow("TC-XXX")]` for traceability.

<!-- lang:build -->
```bash
{project.buildCommand}
```

Fix build errors until the build succeeds (missing `using Bellatrix.Api;`, `using RestSharp;`, `using System.Net;` for `HttpStatusCode`, a wrong base-class namespace). Then give the user — do not run it yourself unless asked, and then under the run rules:

```bash
dotnet test {project.path} --filter "FullyQualifiedName~GetAlbumById_ReturnsTheRequestedAlbum" --no-build
```

<!-- lang:summary -->
```
## Automation Summary

### SPECTRA Test Cases Automated
| TC-ID | Title | Test Method | File |
|-------|-------|-------------|------|
| TC-310 | Get an album by id | GetAlbumById_ReturnsTheRequestedAlbum | Tests/Albums/AlbumsTests.cs |

### Files Created/Modified
[CREATED] Tests/Albums/AlbumsTests.cs
[EDITED]  {testCasesDir}/albums/TC-310.md — added automated_by

### Build Status
dotnet build succeeded

### Run It
dotnet test {project.path} --filter "FullyQualifiedName~GetAlbumById_ReturnsTheRequestedAlbum"
```
