# BELLATRIX API Assertions (Java)

`bellatrix.api` has **no assertion library of its own**. Validate the response with REST Assured's `then()` (Hamcrest matchers) and the JUnit/TestNG asserts. These are the real names; there is no `assertStatusCode` or `assertContentContains` in BELLATRIX-Java.

| Check | Code |
|-------|------|
| status is 200 / 2xx | `.then().statusCode(200)` / `.then().statusCode(allOf(greaterThanOrEqualTo(200), lessThan(300)))` |
| status is 4xx | `.then().statusCode(allOf(greaterThanOrEqualTo(400), lessThan(500)))` |
| a header | `.then().header("Server", "Kestrel")` |
| content type | `.then().contentType(ContentType.JSON)` or `.contentType("application/json; charset=utf-8")` |
| content encoding | `.then().header("Content-Encoding", "gzip")` |
| a cookie | `.then().cookie("session", "abc")` |
| a JSON field | `.then().body("title", equalTo("Audioslave"))` |
| a list | `.then().body("tracks", hasSize(3))`, `.body("tracks.name", hasItem("Be Yourself"))` |
| body text | `.then().body(containsString("Audioslave"))` |
| response time | `.then().time(lessThan(2000L))` (milliseconds) |

```java
import io.restassured.http.ContentType;
import static org.hamcrest.Matchers.*;

givenRequest()
        .get("/albums/10")
        .then()
        .statusCode(200)
        .contentType(ContentType.JSON)
        .body("albumId", equalTo(10))
        .body("title", equalTo("Audioslave"))
        .time(lessThan(2000L));
```

## Typed body

```java
Album album = givenRequest().get("/albums/10").then().statusCode(200).extract().as(Album.class);
Assertions.assertEquals(10, album.getAlbumId());          // JUnit 5; TestNG: Assert.assertEquals(actual, expected)
```

## JSON schema

Not part of BELLATRIX. REST Assured has it in a separate artifact, `io.restassured:json-schema-validator`:

```java
import static io.restassured.module.jsv.JsonSchemaValidator.matchesJsonSchemaInClasspath;

givenRequest().get("/albums/10").then().body(matchesJsonSchemaInClasspath("schemas/album.schema.json"));
```

Use it only when the project already has that dependency or the user agrees to add it. The schema comes from the API docs or an OpenAPI component, never from a guess.

## Logging of failures

`givenRequest()` already logs the request; add `.then().log().ifValidationFails()` to print the response only when a validation fails.

## Rules

- One behaviour per test; several validations on one response are fine (chain them).
- Expected values come from the test case or API docs, never from running the request and copying the answer.
- Validate status first, then headers, then body.
- No `Thread.sleep`.
