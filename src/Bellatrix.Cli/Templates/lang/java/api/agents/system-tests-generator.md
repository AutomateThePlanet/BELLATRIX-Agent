<!-- lang:target-project -->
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
- **SPECTRA traceability annotation**: `@ManualTestCase("TC-XXX")` from `common/ManualTestCase.java` (BELLATRIX-Java has no built-in string version; create it once, definition in `bellatrix-api-project-structure`)

Usage (one per method; stacking two does not compile):

```java
import static org.hamcrest.Matchers.equalTo;
import org.junit.jupiter.api.Tag;
import org.junit.jupiter.api.Test;
import {project.rootNamespace}.common.ManualTestCase;

@Test
@ManualTestCase("TC-310")
@Tag("Smoke")
public void getAlbumById_ReturnsTheRequestedAlbum() {
    givenRequest().get("/albums/10").then().statusCode(200).body("albumId", equalTo(10));
}
```

<!-- lang:critical-rules -->
## Critical Rules (Java)

- **Request and response:** `givenRequest()` returns the prepared REST Assured `RequestSpecification`; `.get/.post/.put/.delete(path)` returns a `Response`; validate with `.then()` and Hamcrest (`import static org.hamcrest.Matchers.*;`). Never create a bare `RestAssured.given()` in a test (it skips the base URI, headers and logging)
- **There is no assertion DSL, BDD-logging plugin, JSON-schema helper, retry or authentication attribute in `bellatrix.api`**: do not write `assertStatusCode`, `assertContentContains` or similar. JSON schema needs `io.restassured:json-schema-validator` (only with the user's agreement); authentication goes on the request (`.auth().oauth2(token)`, `.header("Authorization", …)`), secrets from the environment
- **Hooks:** `configure()`, `beforeAll()`, `beforeEach()`, `afterEach()`, `afterClass()` (JUnit) / `afterAll()` (TestNG); an overridden `beforeEach()` / `afterEach()` calls `super` first; no `Thread.sleep`
- **Packages:** the `package` line matches the folder; test classes in `tests/<featurearea>`, models in `models` (plain classes with getters/setters)
- **SPECTRA traceability:** `@ManualTestCase("TC-XXX")` (NOT `@ParameterizedTest` / `@DataProvider`) on every automated SPECTRA case, plus `@Tag("Smoke")` for high priority / `@Tag("Regression")` otherwise; update the SPECTRA file's `automated_by` with `{project.dir}/src/test/java/{project.rootPath}/tests/<featurearea>/{FeatureArea}Tests.java`
- **Build-only:** `{project.buildCommand}` until it succeeds. Do not run `mvn test` unless the user asks; then run one targeted test under the run rules: `mvn test -Dtest={TestClass}#{testMethod}`
