<!-- lang:target-project -->
## Target Project (C# / .NET)

All generated API tests, models and helpers go into the BELLATRIX API test project named in `.bellatrix/config.json` (`domains.api.project`; `{project.dir}` = the folder of its `path`):

```
{project.dir}/
  Tests/{FeatureArea}/{FeatureArea}Tests.cs
  Models/{ModelName}.cs
  Helpers/Categories.cs
  ManualTestCaseAttribute.cs
  TestsInitialize.cs
  testFrameworkSettings.Debug.json
```

- **Namespaces**: `{project.rootNamespace}.Tests`, `.Models`, `.Helpers`
- **Build command**: `{project.buildCommand}`
- **Base class**: `APITest` (`Bellatrix.API.NUnit` or `Bellatrix.API.MSTest`, whichever the project references); client: `App.GetApiClientService()`
- **SPECTRA traceability attribute**: `[ManualTestCase("TC-XXX")]` from `ManualTestCaseAttribute.cs` in the project root namespace (create it once; definition in `bellatrix-api-project-structure`)

Usage (one per method, never stacked):

```csharp
using System.Net;
using Bellatrix.Api;
using Microsoft.VisualStudio.TestTools.UnitTesting;           // NUnit: using NUnit.Framework;
using RestSharp;

[TestMethod]
[ManualTestCase("TC-310")]
[TestCategory("Smoke")]
public void GetAlbumById_ReturnsTheRequestedAlbum()
{
    var response = App.GetApiClientService().Get<Album>(new RestRequest("api/Albums/10"));

    response.AssertStatusCode(HttpStatusCode.OK);
    Assert.AreEqual(10, response.Data.AlbumId);
}
```

<!-- lang:critical-rules -->
## Critical Rules (C#)

- **Client and request:** `App.GetApiClientService()` returns the `ApiClientService`; a request is a RestSharp `RestRequest` (`using RestSharp;`). Responses are `MeasuredResponse` / `MeasuredResponse<T>` (`Data` holds the body). Never create the client with `new ApiClientService()` in a test
- **Assertions:** `AssertSuccessStatusCode`, `AssertStatusCode(HttpStatusCode.X)`, `AssertBadRequestStatusCode`, `AssertResponseHeader`, `AssertContentType`, `AssertContentEncoding`, `AssertCookieExists`, `AssertCookie`, `AssertContentContains` / `NotContains` / `Equals` / `NotEquals`, `AssertResultEquals` / `NotEquals`, `AssertSchema`, `AssertExecutionTimeUnder` (`using Bellatrix.Api;`). There is no `AssertJson`, `AssertBody` or `AssertHeaderExists`. `AssertContentType` / `AssertContentEncoding` are Ignore/Quarantine in the framework's own tests: when they fail, assert `response.ContentType` / `response.ContentEncoding` with the test framework and say so
- **Error statuses:** a non-2xx response throws `NotSuccessfulRequestException`; to assert a 4xx use the synchronous generic call with `shouldReturnResponseOnFailure: true`
- **Authentication:** a class attribute (`JwtAuthenticationStrategy`, `HttpBasicAuthenticationStrategy`, `OAuth2AuthorizationRequestHeaderAuthenticationStrategy`, `OAuth2UriQueryParameterAuthenticationStrategy`); secrets come from the environment or a helper, never from a test file
- **Retries:** `[RetryFailedRequests(attempts, pause, TimeUnit.X)]` or `GetApiClientService(maxRetryAttempts: n)`
- **Hooks:** override `TestsArrange` / `TestsAct` / `TestInit` / `TestCleanup`; no `Thread.Sleep`
- **File-scoped namespaces** (`namespace X;`), always brace control flow, `using Bellatrix.Api;` in every test file
- **SPECTRA traceability:** `[ManualTestCase("TC-XXX")]` (NOT `[TestCase]` / `[DataRow]`) on every automated SPECTRA case, plus `Smoke` for high priority / `Regression` otherwise; update the SPECTRA file's `automated_by` with `{project.dir}/Tests/{FeatureArea}/{FeatureArea}Tests.cs`
- **Build-only:** `{project.buildCommand}` until it succeeds. Do not run `dotnet test` unless the user asks; then run one targeted test under the run rules: `dotnet test {project.path} --filter "FullyQualifiedName~{TestMethodName}" --no-build`
