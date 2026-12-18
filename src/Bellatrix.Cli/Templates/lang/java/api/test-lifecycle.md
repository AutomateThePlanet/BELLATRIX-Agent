# BELLATRIX API Test Structure and Lifecycle (Java)

## A test class

```java
package {project.rootNamespace}.tests.albums;

import {project.rootNamespace}.models.Album;
import org.junit.jupiter.api.Assertions;
import org.junit.jupiter.api.Tag;
import org.junit.jupiter.api.Test;
import solutions.bellatrix.api.infrastructure.junit.ApiTest;

public class AlbumTests extends ApiTest {
    @Test
    @Tag("CI")
    public void getAlbumById_ReturnsTheAlbum() {
        var album = givenRequest()
                .get("/albums/10")
                .then().statusCode(200)
                .extract().as(Album.class);

        Assertions.assertEquals(10, album.getAlbumId());
    }
}
```

For TestNG the base class is `solutions.bellatrix.api.infrastructure.testng.ApiTest`, the test annotation `org.testng.annotations.Test` (groups instead of `@Tag`: `@Test(groups = "CI")`) and `org.testng.Assert` (`Assert.assertEquals(actual, expected)`).

## BELLATRIX hooks (override in the class; all `protected`)

| Hook | Runs | Notes |
|------|------|-------|
| `configure()` | once, before the class | register BELLATRIX plugins |
| `beforeAll()` | once, before the class's tests | set up shared data |
| `beforeEach()` | before each test | **`ApiTest` builds `requestSpecification` here: call `super.beforeEach()` first** |
| `afterEach()` | after each test | **`ApiTest` calls `RestAssured.reset()` here: call `super.afterEach()`** |
| `afterClass()` (JUnit) / `afterAll()` (TestNG) | once, after the class | clean up shared data |

- Simple tests: request and validate in the test method.
- Clean up what a test created (delete the entity) in `afterEach()` or at the end of the test.
- A token every test needs: add it to `requestSpecification` after `super.beforeEach()` (`requestSpecification.header("Authorization", "Bearer " + token)`).

## Tags and priorities

`@Tag("Smoke")` for fast, critical checks, `@Tag("Regression")` for the rest (TestNG: groups). SPECTRA priority `high` → `Smoke`, `medium`/`low` → `Regression`. Add `@ManualTestCase("TC-XXX")` (project annotation, see `bellatrix-api-project-structure`) only when the test automates a SPECTRA case.

## What does not exist in Java

There are no authentication, retry or execution-time attributes (C# has them). Authentication is on the request, a time limit is `.then().time(lessThan(…))`, retries are not part of `bellatrix.api`.
