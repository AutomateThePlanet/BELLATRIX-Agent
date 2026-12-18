# BELLATRIX API Client and Configuration (Java)

## The settings file

`application.properties` (classpath root, `src/main/resources`) selects the environment; BELLATRIX then loads `testFrameworkSettings.<environment>.json` from the classpath root (`-Denvironment=…` overrides the file value). The `apiSettings` section maps to `solutions.bellatrix.api.configuration.ApiSettings`:

```json
{
  "apiSettings": {
    "baseUri": "https://api.example.test",
    "basePath": "/v1",
    "headers": [
      { "X-Client": "api-tests" },
      { "Accept-Language": "en" }
    ]
  }
}
```

| Setting | Meaning |
|---------|---------|
| `baseUri` | optional; base address of the API (REST Assured `baseUri`) |
| `basePath` | optional; path prefix added to every relative request |
| `headers` | optional; list of single-entry objects, each header is added to every request |

There are no timeout, retry or certificate settings: HTTPS validation is already relaxed by the base class. Never put real tokens or passwords into the settings file; read secrets from environment variables or a secret store and add them to the request (see `bellatrix-api-requests`).

A request with a full URL (`givenRequest().get("https://other.example.test/v2/items")`) wins over `baseUri`, so one test class can call several services.

## How a test gets its request

```java
import org.junit.jupiter.api.Test;
import solutions.bellatrix.api.infrastructure.junit.ApiTest;

public class AlbumTests extends ApiTest {
    @Test
    public void getAlbumById_ReturnsTheAlbum() {
        var response = givenRequest().get("/albums/10");
        response.then().statusCode(200);
    }
}
```

- `ApiTest` extends the BELLATRIX `BaseTest`: its `beforeEach()` builds `requestSpecification` (JSON content type, relaxed HTTPS, `baseUri`, `basePath`, default headers, request/response logged when a validation fails); `afterEach()` calls `RestAssured.reset()`.
- `givenRequest()` = `RestAssured.given().spec(requestSpecification).log().all()`: a fresh start for each call, logging the request.
- Override `getBaseUri()` / `getBasePath()` in a test class to point it at another service without touching the settings file.
- `app()` returns the BELLATRIX `App`; its only member is `getFaker()` (javafaker) for generated test data.
- A failed validation throws an `AssertionError` with the request and response in the log; `HttpErrorException` (`solutions.bellatrix.api`) is a plain checked exception you may throw from your own helpers.

## Which base class

`solutions.bellatrix.api.infrastructure.junit.ApiTest` for JUnit 5, `solutions.bellatrix.api.infrastructure.testng.ApiTest` for TestNG. Use the one the project already uses (check the other BELLATRIX modules' tests in the repository); both provide `givenRequest()` and the same hooks.
