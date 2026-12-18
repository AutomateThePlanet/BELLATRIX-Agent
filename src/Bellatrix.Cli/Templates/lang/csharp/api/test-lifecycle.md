# BELLATRIX API Test Structure and Lifecycle (C#)

## A test class

```csharp
using Bellatrix;                                 // the authentication, retry and time attributes
using Bellatrix.Api;
using Bellatrix.API.MSTest;                      // or Bellatrix.API.NUnit
using Microsoft.VisualStudio.TestTools.UnitTesting;
using RestSharp;
using {project.rootNamespace}.Models;

namespace {project.rootNamespace}.Tests;

[TestClass]                                       // NUnit: [TestFixture]
[JwtAuthenticationStrategy("<token from config>")]
public class AlbumTests : APITest
{
    private ApiClientService _apiClientService;

    public override void TestInit()
    {
        _apiClientService = App.GetApiClientService();
    }

    [TestMethod]                                  // NUnit: [Test]
    [TestCategory("CI")]                          // NUnit: [Category("CI")]
    public void GetAlbumById_ReturnsTheAlbum()
    {
        var response = _apiClientService.Get<Album>(new RestRequest("api/Albums/10"));

        response.AssertSuccessStatusCode();
        Assert.AreEqual(10, response.Data.AlbumId);
    }
}
```

| MSTest | NUnit |
|--------|-------|
| `[TestClass]` | `[TestFixture]` |
| `[TestMethod]` | `[Test]` |
| `[TestCategory("x")]` | `[Category("x")]` |
| `Assert.AreEqual(expected, actual)` | `Assert.That(actual, Is.EqualTo(expected))` |

Use the framework the project already uses; the BELLATRIX base class (`APITest`) and the hooks below are the same for both.

## BELLATRIX workflow hooks (override in the class)

Once per class: `TestsArrange()` (set up data, call internal services), then `TestsAct()` (the actions under test, with no assertions). Once per test: `TestInit()` before it, `TestCleanup()` after it. All are empty by default and run between the BELLATRIX plugins' pre/post steps, for both test frameworks.

- Simple tests: create the client in `TestInit()`, request and assert in the test method.
- "Act once, assert many": do the requests in `TestsArrange()`/`TestsAct()`, keep the response in a static field, and give each test method one assertion on it.
- Clean up what a test created in `TestCleanup()` (for example delete the created entity).

## Attributes at class (or method) level

| Attribute | Effect |
|-----------|--------|
| `[JwtAuthenticationStrategy(token)]`, `[HttpBasicAuthenticationStrategy(user, password)]`, `[OAuth2AuthorizationRequestHeaderAuthenticationStrategy(token)]`, `[OAuth2UriQueryParameterAuthenticationStrategy(token)]` | authenticate every request of the class |
| `[RetryFailedRequests(3, 200, TimeUnit.Milliseconds)]` | retry failed requests: attempts, pause, unit (`TimeUnit`: `Milliseconds`, `Seconds`, `Minutes`) |
| `[ExecutionTimeUnder(2)]` | fail a test that runs longer than the seconds given |
| `[ManualTestCase("TC-XXX")]` | SPECTRA traceability (project attribute, see `bellatrix-api-project-structure`) |

## Categories

Mark fast, safe tests (`Smoke`, `Regression`, `CI`); keep the names in one `Categories` helper class of constants. SPECTRA priority `high` → `Smoke`, `medium`/`low` → `Regression`.

## Custom plugins

A workflow plugin runs code at every stage of every test (BELLATRIX registers its own this way); an API client plugin runs around requests (see `bellatrix-api-bdd-logging`). Write one only when several test classes need the same behaviour.
