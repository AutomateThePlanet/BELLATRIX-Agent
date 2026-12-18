# BELLATRIX API Data-Driven Tests (Java)

## Test data

- Prefer **unique generated data** for anything a test creates, so runs do not collide: BELLATRIX's `app().getFaker()` (javafaker), or `UUID.randomUUID()`:

```java
var newGenre = new Genre();
newGenre.setName(app().getFaker().music().genre() + " " + java.util.UUID.randomUUID());
```

- Keep fixed, meaningful data (ids, names a test case names) in the test or in a constants class, never a real credential or a private URL.
- Models live in `models/` (one plain class per body, with getters/setters; `.as(Class)` needs Jackson or Gson on the classpath); reuse them for requests and responses.

## Parameterized tests

JUnit 5 (needs `org.junit.jupiter:junit-jupiter-params`, which does not arrive transitively: add it with test scope only if the project does not have it):

```java
import static org.hamcrest.Matchers.equalTo;
import org.junit.jupiter.params.ParameterizedTest;
import org.junit.jupiter.params.provider.CsvSource;

@ParameterizedTest
@CsvSource({"10, Audioslave", "11, Revelations"})
public void getAlbum_ReturnsRequestedTitle(int id, String title) {
    givenRequest().get("/albums/{id}", id).then().statusCode(200).body("title", equalTo(title));
}
```

TestNG: `@DataProvider` with `@Test(dataProvider = "…")`.

## Not for SPECTRA test cases

A SPECTRA test case is **one test method with its own `@ManualTestCase("TC-XXX")`**, even when two cases differ only in data. Do not merge cases into one parameterized test and never use `@ParameterizedTest` / `@DataProvider` as the TC-ID marker. Parameterize only when no TC-ID is involved (for example "every list endpoint returns 200").
