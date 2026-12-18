# {project.name} — Current API Test Project Structure (Java)

This is the authoritative as-is snapshot of what exists in the API test project. Use it to decide whether to CREATE a new file or EDIT an existing one. It is NOT aspirational: add an entry only after the file is on disk.

> **First use:** `{project.*}` are the values of `domains.api.project` in `.bellatrix/config.json` (folder `{project.dir}`, root package `{project.rootNamespace}`). Fill the tables from the actual tree of `{project.dir}`.
>
> **Maintenance rule:** whenever you add a test class, model or helper during a generation workflow, update the matching table here in the same change.

**What `bellatrix.api` is (be honest about it in everything you write):** a thin layer over REST Assured: an `ApiTest` base class that builds a ready `RequestSpecification` (JSON content type, relaxed HTTPS, base URI/path and default headers from `apiSettings`) and logs request and response when a validation fails. It has **no** BDD-logging plugin, **no** assertion DSL, **no** JSON-schema helper, **no** retry or authentication attributes: assertions are REST Assured's `then()` validations (and the test framework's asserts).

---

## Top-Level Layout

```
{project.dir}/
├─ pom.xml                                        # solutions.bellatrix:bellatrix.api:1.0, JUnit 5 (or TestNG)
├─ src/main/resources/
│  ├─ application.properties                      # environment=dev
│  └─ testFrameworkSettings.dev.json              # apiSettings
└─ src/test/java/{project.rootPath}/
   ├─ tests/{featurearea}/{FeatureArea}Tests.java # test classes grouped by feature area
   ├─ models/{ModelName}.java                     # request/response body classes
   └─ common/ManualTestCase.java                  # @ManualTestCase("TC-XXX") for SPECTRA traceability
```

### Key facts
- **Base URI:** `apiSettings.baseUri` (+ optional `basePath`) in `testFrameworkSettings.<environment>.json` (see `bellatrix-api-client-and-config`)
- **Test base class:** `solutions.bellatrix.api.infrastructure.junit.ApiTest` (or `…infrastructure.testng.ApiTest` if the project already uses TestNG)
- **Request:** `givenRequest()` returns the prepared REST Assured `RequestSpecification`; a call is `givenRequest().get("/albums/10")` and returns a `Response`
- **Build check:** `{project.buildCommand}` from the repository root (compile only; never `mvn test` unless the user asks, and then under the run rules)

### Dependency and JDK

BELLATRIX-Java is not on Maven Central: `solutions.bellatrix:bellatrix.api:1.0` must be installed into the local repository from the BELLATRIX-Java source (`mvn install -DskipTests -pl bellatrix.api -am`). The framework targets a recent JDK (the web projects use Java 19), so Maven must run on that JDK or later (`mvn -v` shows it).

```xml
<dependency>
  <groupId>solutions.bellatrix</groupId>
  <artifactId>bellatrix.api</artifactId>
  <version>1.0</version>
  <scope>test</scope>
</dependency>
```

REST Assured and Hamcrest normally arrive transitively; if the compiler cannot find `io.restassured` or `org.hamcrest`, add `io.restassured:rest-assured` / `org.hamcrest:hamcrest` with test scope. JSON-schema validation needs `io.restassured:json-schema-validator`, which BELLATRIX does not bring: add it only when a test case needs a schema check and the user agrees to the new dependency.

### `ManualTestCase.java` (create once)

```java
package {project.rootNamespace}.common;

import java.lang.annotation.ElementType;
import java.lang.annotation.Retention;
import java.lang.annotation.RetentionPolicy;
import java.lang.annotation.Target;

/**
 * Links an automated test to a SPECTRA manual test case for traceability.
 * Pure metadata (not JUnit's @ParameterizedTest); SPECTRA's coverage scanner matches @ManualTestCase("TC-XXX").
 * Deliberately NOT @Repeatable: one SPECTRA test case per test method.
 */
@Retention(RetentionPolicy.RUNTIME)
@Target(ElementType.METHOD)
public @interface ManualTestCase {
    String value();
}
```

---

## Current Files (keep in sync)

| Folder | Files | Purpose |
|--------|-------|---------|
| `tests/` | _(list the test classes)_ | one class per feature area |
| `models/` | _(list the models)_ | request/response bodies |
| `common/` | `ManualTestCase.java` | traceability annotation |

## CREATE vs EDIT

| Situation | Action |
|-----------|--------|
| A test class for the feature area exists | **EDIT**: append test methods |
| No test class for the feature area | **CREATE** `tests/{featurearea}/{FeatureArea}Tests.java` (the `package` line matches the folder) |
| A model for the body exists | **REUSE**; add missing fields |
| No model for the body | **CREATE** `models/{Name}.java` |
| `common/ManualTestCase.java` missing and a TC-ID test is requested | **CREATE** it once |
| `testFrameworkSettings.*.json` has no `apiSettings` | **EDIT**: add the section (see `bellatrix-api-client-and-config`) |
