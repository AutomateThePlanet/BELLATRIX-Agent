<!-- lang:target -->
## Target Project (Java / Maven)

All generated API tests and models go into the BELLATRIX-Java API test project named in `.bellatrix/config.json` (`domains.api.project`: folder `{project.dir}`, root package `{project.rootNamespace}`):

```
{project.dir}/
  pom.xml                                   # solutions.bellatrix:bellatrix.api:1.0, JUnit 5
  src/main/resources/
    application.properties                  # environment=dev
    testFrameworkSettings.dev.json          # apiSettings
  src/test/java/{project.rootPath}/
    tests/{featurearea}/{FeatureArea}Tests.java
    models/{ModelName}.java
    common/ManualTestCase.java
```

- **Packages**: `{project.rootNamespace}.tests.<featurearea>`, `.models`, `.common`; the `package` line always matches the folder
- **Build command**: `{project.buildCommand}` (from the repository root; compile only)
- **Base class**: `ApiTest` (`solutions.bellatrix.api.infrastructure.junit`; `…infrastructure.testng` only if the project already uses TestNG); requests: `givenRequest()` (REST Assured); assertions: REST Assured `then()` + Hamcrest
- **Honest scope**: no BDD logging, assertion DSL, JSON-schema helper, retry or auth attributes exist in `bellatrix.api` (see `bellatrix-api-project-structure`)

<!-- lang:traceability -->
### Java: `@ManualTestCase("TC-XXX")` + a tag

The TC-ID marker is the project's `@ManualTestCase("TC-XXX")` annotation (`common/ManualTestCase.java`, definition in `bellatrix-api-project-structure`; BELLATRIX-Java has no built-in string version, create it once if it does not exist). It is NOT `@ParameterizedTest` / `@DataProvider`, which parameterize.

```java
import static org.hamcrest.Matchers.equalTo;
import org.junit.jupiter.api.Tag;
import org.junit.jupiter.api.Test;
import {project.rootNamespace}.common.ManualTestCase;

/**
 * Automates SPECTRA TC-310: Get an album by id
 * Source: docs/albums.md
 * Criteria: AC-012
 */
@Test
@ManualTestCase("TC-310")
@Tag("Smoke")
public void getAlbumById_ReturnsTheRequestedAlbum() {
    givenRequest()
            .get("/albums/10")
            .then()
            .statusCode(200)
            .body("albumId", equalTo(10));
}
```

**BANNED:** two `@ManualTestCase` on one method (it does not compile, it is not repeatable); `@ParameterizedTest` / `@DataProvider` as the marker.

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
  - {project.dir}/src/test/java/{project.rootPath}/tests/albums/AlbumsTests.java
---
```

<!-- lang:scan-pattern -->
```json
{
  "coverage": {
    "scan_patterns": [
      "@ManualTestCase(\"{id}\")"
    ]
  }
}
```

> **Important:** the marker is `@ManualTestCase("TC-XXX")`, the metadata-only annotation in `src/test/java/{project.rootPath}/common/ManualTestCase.java`. Do not use `@ParameterizedTest` / `@DataProvider` for traceability. The C# pattern `[ManualTestCase("{id}")]` does not match Java code.

<!-- lang:build -->
From the repository root (compile only; never `mvn test` / `mvn verify` unless the user asks):

```bash
{project.buildCommand}
```

Fix build errors until the build succeeds (a missing import such as `io.restassured.http.ContentType` or the static `org.hamcrest.Matchers.*`, a missing `ManualTestCase`, a `package` line that does not match the folder, a missing Jackson/Gson for `.as(...)`). Then give the user — do not run it yourself unless asked, and then under the run rules:

```bash
mvn test -Dtest=AlbumsTests#getAlbumById_ReturnsTheRequestedAlbum
```

<!-- lang:summary -->
```
## Automation Summary

### SPECTRA Test Cases Automated
| TC-ID | Title | Test Method | File |
|-------|-------|-------------|------|
| TC-310 | Get an album by id | getAlbumById_ReturnsTheRequestedAlbum | tests/albums/AlbumsTests.java |

### Files Created/Modified
[CREATED] src/test/java/{project.rootPath}/tests/albums/AlbumsTests.java
[EDITED]  {testCasesDir}/albums/TC-310.md — added automated_by

### Build Status
{project.buildCommand} succeeded

### Run It
mvn test -Dtest=AlbumsTests#getAlbumById_ReturnsTheRequestedAlbum
```
