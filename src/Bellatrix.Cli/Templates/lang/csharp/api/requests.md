# BELLATRIX API Requests (C#)

A request is a RestSharp `RestRequest` (`using RestSharp;`); the client sends it and returns a `MeasuredResponse` (raw) or `MeasuredResponse<T>` (body deserialized into `Data`, the raw text stays in `Content`). The client is `App.GetApiClientService()` (see `bellatrix-api-client-and-config`).

```csharp
using Bellatrix.Api;
using RestSharp;

var client = App.GetApiClientService();
```

## GET

```csharp
// raw response: Content holds JSON or XML text
var raw = client.Get(new RestRequest("api/Albums"));

// typed response: Data is the deserialized body, a list works too
var one = client.Get<Album>(new RestRequest("api/Albums/10"));
var all = client.Get<List<Album>>(new RestRequest("api/Albums"));
int id = one.Data.AlbumId;
```

## POST, PUT, DELETE

```csharp
var create = new RestRequest("api/Genres");
create.AddJsonBody(newGenre);                        // object serialized as the JSON body
var created = client.Post<Genre>(create);

var update = new RestRequest($"api/Genres/{created.Data.GenreId}");
created.Data.Name = "Updated";
update.AddJsonBody(created.Data);
client.Put<Genre>(update);                          // non-generic: client.Put(update)

client.Delete(new RestRequest($"api/Genres/{created.Data.GenreId}"));
```

Every verb has the same three shapes: `Get` / `Get<T>` / `GetAsync` / `GetAsync<T>`, and likewise `Post`, `Put`, `Delete` (plus `Execute(request)`, which uses the method already on the request). Async calls take an optional `CancellationTokenSource`: `var r = await client.GetAsync<Album>(request);`.

## Headers, query, path, body

```csharp
var request = new RestRequest("api/Albums/{id}");
request.AddUrlSegment("id", 10);                     // path parameter
request.AddQueryParameter("fields", "title");        // ?fields=title
request.AddHeader("Accept", "application/json");     // request header
request.AddHeader("X-Correlation-Id", Guid.NewGuid().ToString());
request.AddJsonBody(model);                          // JSON body (sets Content-Type)
```

Use RestSharp's own request API for anything about the request itself; BELLATRIX adds retry, timing, logging and assertions around it.

## Authentication

Authentication is an attribute on the test class (or base class); BELLATRIX applies it to every request of the class:

```csharp
[JwtAuthenticationStrategy("<token from config or an environment variable>")]
[HttpBasicAuthenticationStrategy("<user>", "<password>")]
[OAuth2AuthorizationRequestHeaderAuthenticationStrategy("<access token>")]
[OAuth2UriQueryParameterAuthenticationStrategy("<access token>")]
```

Use one per class. Read the secret from a helper (`GlobalConstants` reading an environment variable); never write a real token into a test, a settings file or a test case.

## Non-2xx responses

A response that is not successful throws `NotSuccessfulRequestException` (after the retries). To test an error status, ask for the response instead of the exception:

```csharp
var response = client.Get<Album>(new RestRequest("api/Albums/-1"), shouldReturnResponseOnFailure: true);
response.AssertStatusCode(HttpStatusCode.NotFound);   // or response.AssertBadRequestStatusCode() for any 4xx
```

`shouldReturnResponseOnFailure` exists on the synchronous generic overloads (`Get<T>`, `Post<T>`, `Put<T>`, `Delete<T>`). The raw and the async overloads always throw on a non-success status.

## Response members

`response.StatusCode`, `response.IsSuccessful`, `response.Content`, `response.ContentType`, `response.Headers`, `response.Cookies`, `response.ExecutionTime` (a `TimeSpan`), `response.Data` (typed responses). Assertions on them: `bellatrix-api-assertions`.