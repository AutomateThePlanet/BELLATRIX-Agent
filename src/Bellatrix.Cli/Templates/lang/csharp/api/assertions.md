# BELLATRIX API Assertions (C#)

The assertions are extension methods on `MeasuredResponse` (`using Bellatrix.Api;`). Each one raises `ApiAssertException` (with the response URI) when it fails, writes a BDD log line and runs the assertion hooks (see `bellatrix-api-bdd-logging`). Prefer them to bare framework asserts when one fits.

| Assertion | Checks |
|-----------|--------|
| `AssertSuccessStatusCode()` | status is 2xx |
| `AssertStatusCode(HttpStatusCode.Created)` | exact status code |
| `AssertBadRequestStatusCode()` | status is 4xx |
| `AssertResponseHeader("server", "Kestrel")` | a response header has exactly this value (the name is case-insensitive) |
| `AssertContentType("application/json; charset=utf-8")` | the full Content-Type value |
| `AssertContentEncoding("gzip")` | the Content-Encoding value |
| `AssertCookieExists("session")` / `AssertCookie("session", "abc")` | a cookie is present / has this value |
| `AssertContentContains("text")` / `AssertContentNotContains("text")` | the raw body text |
| `AssertContentEquals(text)` / `AssertContentNotEquals(text)` | the whole raw body |
| `AssertResultEquals(expected)` / `AssertResultNotEquals(expected)` | the typed `Data` against an expected object (typed response) |
| `AssertSchema(schemaJsonOrXml)` / `AssertSchema(schemaUri)` | the body against a JSON or XML schema |
| `AssertExecutionTimeUnder(2)` | the request took at most that many seconds |

```csharp
using System.Net;
using Bellatrix.Api;
using RestSharp;

var response = App.GetApiClientService().Get<Album>(new RestRequest("api/Albums/10"));

response.AssertSuccessStatusCode();
response.AssertStatusCode(HttpStatusCode.OK);
response.AssertContentContains("Audioslave");
response.AssertExecutionTimeUnder(2);
```

## Headers, including content headers

`AssertResponseHeader(name, value)` reads the header from `response.Headers` and compares the whole value (`ArgumentNullException` when the header is absent). `AssertContentType` and `AssertContentEncoding` are built on it (they look up `Content-Type` and `Content-Encoding`). In BELLATRIX's own API tests at the pinned framework ref the tests for these two are marked Ignore/Quarantine, so do not rely on them blindly. The response also exposes the content headers directly; when the BELLATRIX assertion does not work in the project, assert the properties with the test framework:

```csharp
Assert.AreEqual("application/json; charset=utf-8", response.ContentType);   // MSTest
Assert.That(response.ContentType, Does.StartWith("application/json"));       // NUnit
```

Say in your summary which of the two you used and why.

## Error statuses

A failed status throws `NotSuccessfulRequestException` before an assertion can run; request with `shouldReturnResponseOnFailure: true` (see `bellatrix-api-requests`) and then `AssertStatusCode(...)` or `AssertBadRequestStatusCode()`.

## JSON schema

```csharp
string schema = File.ReadAllText("Schemas/album.schema.json");   // keep schemas as files next to the tests
response.AssertSchema(schema);
```

The schema is applied as JSON when the request format is JSON, otherwise as XML. Never write a schema from a guess: it comes from the API docs, an OpenAPI component, or a response the user confirmed.

## Typed body checks

`Data` is the deserialized body: use the test framework's assertions for single fields (`Assert.AreEqual(10, response.Data.AlbumId)`) and `AssertResultEquals` for a whole expected object.

## Rules

- One behaviour per test; several assertions on one response are fine.
- Expected values come from the test case or API docs, never from running the request and copying the answer.
- Assert status first, then headers, then body.
- Do not write `Thread.Sleep`; a slow API is a response-time assertion or a retry setting, not a sleep.
