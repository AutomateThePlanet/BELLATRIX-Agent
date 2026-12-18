# BELLATRIX API Requests (Java)

Requests are REST Assured calls on the specification the base class prepared (see `bellatrix-api-client-and-config`). There is no BELLATRIX request wrapper: use `givenRequest()` and REST Assured's own API.

```java
import io.restassured.http.ContentType;
import io.restassured.response.Response;
import static org.hamcrest.Matchers.*;
```

## GET

```java
Response response = givenRequest().get("/albums/10");                 // relative to baseUri/basePath
Album album = response.then().statusCode(200).extract().as(Album.class);   // typed body (needs Jackson or Gson on the classpath)
int albumId = response.jsonPath().getInt("albumId");                   // single field
List<Album> all = givenRequest().get("/albums").jsonPath().getList("$", Album.class);
```

## POST, PUT, DELETE

```java
var created = givenRequest()
        .body(newGenre)                      // object serialized as JSON (content type is already JSON)
        .post("/genres")
        .then().statusCode(201)
        .extract().as(Genre.class);

created.setName("Updated");
givenRequest().body(created).put("/genres/" + created.getGenreId()).then().statusCode(200);

givenRequest().delete("/genres/" + created.getGenreId()).then().statusCode(204);
```

## Headers, query, path, body

```java
givenRequest()
        .pathParam("id", 10)                         // /albums/{id}
        .queryParam("fields", "title")               // ?fields=title
        .header("X-Correlation-Id", java.util.UUID.randomUUID().toString())
        .accept(ContentType.JSON)
        .get("/albums/{id}");
```

Use a JSON string or a `Map` for a body you do not have a model for. Everything about the request itself is REST Assured's API; BELLATRIX only prepares the specification.

## Authentication

There are no authentication attributes in `bellatrix.api`; add the credentials to the request with REST Assured:

```java
givenRequest().auth().oauth2(token).get("/albums");                          // Authorization: Bearer <token>
givenRequest().auth().preemptive().basic(user, password).get("/albums");     // HTTP basic
givenRequest().header("Authorization", "Bearer " + token).get("/albums");
```

Read the secret from an environment variable or a helper (`System.getenv("API_TOKEN")`); never write a real token into a test, a settings file or a test case. For a token every test needs, override `beforeEach()` (call `super.beforeEach()` first) and add it to `requestSpecification` (see `bellatrix-api-test-lifecycle`).

## Non-2xx responses

REST Assured does not throw on a 4xx/5xx; the status is just a value to validate:

```java
givenRequest().get("/albums/-1").then().statusCode(404);
```

## Async and retries

There is no async client and no retry policy in `bellatrix.api`. Do not invent one; if the user needs retries, ask which library the project already uses.

## Response members

`response.statusCode()`, `response.getHeader("name")`, `response.contentType()`, `response.getTime()` (milliseconds), `response.asString()`, `response.jsonPath()`, `response.then()` for validations (see `bellatrix-api-assertions`).
