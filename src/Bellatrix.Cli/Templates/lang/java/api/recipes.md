# BELLATRIX API Recipes (Java)

Complete tests in the shape of `bellatrix.api`: JUnit 5, REST Assured through `givenRequest()`. Models `Album` (`albumId`, `title`, `artistId`) and `Genre` (`genreId`, `name`) are the reader's own classes in `models/`. Paths are relative to `apiSettings.baseUri` + `basePath`. Imports used below:

```java
import io.restassured.http.ContentType;
import org.junit.jupiter.api.Assertions;
import org.junit.jupiter.api.Tag;
import org.junit.jupiter.api.Test;
import solutions.bellatrix.api.infrastructure.junit.ApiTest;
import static org.hamcrest.Matchers.*;
```

## 1. Read one entity and check it

```java
public class AlbumReadTests extends ApiTest {
    @Test
    @Tag("CI")
    public void getAlbumById_ReturnsTheRequestedAlbum() {
        givenRequest()
                .get("/albums/10")
                .then()
                .statusCode(200)
                .body("albumId", equalTo(10));
    }
}
```

## 2. Create, update, read back, delete

```java
@Test
@Tag("CI")
public void updateGenre_ChangesTheName() {
    var genre = new Genre();
    genre.setName(java.util.UUID.randomUUID().toString());
    var created = givenRequest().body(genre).post("/genres").then().statusCode(201).extract().as(Genre.class);

    created.setName("Updated name");
    givenRequest().body(created).put("/genres/" + created.getGenreId()).then().statusCode(200);

    givenRequest().get("/genres/" + created.getGenreId()).then().statusCode(200).body("name", equalTo("Updated name"));

    givenRequest().delete("/genres/" + created.getGenreId()).then().statusCode(204);   // clean up
}
```

## 3. An error status

```java
@Test
public void getUnknownAlbum_ReturnsNotFound() {
    givenRequest().get("/albums/-1").then().statusCode(404);
}
```

## 4. Authenticated request

```java
@Test
public void getAlbums_WithToken_ReturnsOk() {
    givenRequest()
            .auth().oauth2(System.getenv("API_TOKEN"))      // never a literal token
            .get("/albums")
            .then()
            .statusCode(200);
}
```

## 5. JSON schema (only with `io.restassured:json-schema-validator` in the project)

```java
@Test
public void getAlbum_MatchesTheSchema() {
    givenRequest()
            .get("/albums/10")
            .then()
            .body(io.restassured.module.jsv.JsonSchemaValidator.matchesJsonSchemaInClasspath("schemas/album.schema.json"));
}
```

## 6. Response time

```java
@Test
public void getAlbums_RespondsUnderTwoSeconds() {
    givenRequest().get("/albums").then().statusCode(200).time(lessThan(2000L));
}
```

## Not available in BELLATRIX-Java

Retry policies, load-test service, authentication attributes, BDD logging and a JSON-schema assertion do not exist in `bellatrix.api`. When a test case needs one, say so and ask; do not invent an API for it.
