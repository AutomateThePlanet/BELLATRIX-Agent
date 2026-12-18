# BELLATRIX API Recipes (C#)

Complete tests in the shape of the BELLATRIX API samples. Models: `Album` (`AlbumId`, `Title`, `ArtistId`) and `Genre` (`GenreId`, `Name`) are the reader's own classes in `Models/`. The examples use MSTest; for NUnit map the attributes as in `bellatrix-api-test-lifecycle`. Resources are relative to `apiSettings.baseUrl`. All the examples use these imports:

```csharp
using System.Net;
using Bellatrix;                                 // the authentication, retry and time attributes, TimeUnit
using Bellatrix.Api;
using Bellatrix.API.MSTest;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using RestSharp;
using {project.rootNamespace}.Models;
```

## 1. Read one entity and check it

```csharp
[TestClass]
[JwtAuthenticationStrategy("<token from config>")]
public class AlbumReadTests : APITest
{
    private ApiClientService _apiClientService;

    public override void TestInit()
    {
        _apiClientService = App.GetApiClientService();
    }

    [TestMethod]
    [TestCategory("CI")]
    public void GetAlbumById_ReturnsTheRequestedAlbum()
    {
        var response = _apiClientService.Get<Album>(new RestRequest("api/Albums/10"));

        response.AssertStatusCode(HttpStatusCode.OK);
        Assert.AreEqual(10, response.Data.AlbumId);
    }
}
```

## 2. Create, update, read back, delete

```csharp
[TestMethod]
[TestCategory("CI")]
public void UpdateGenre_ChangesTheName()
{
    var createRequest = new RestRequest("api/Genres");
    createRequest.AddJsonBody(new Genre { Name = Guid.NewGuid().ToString() });
    var created = _apiClientService.Post<Genre>(createRequest);

    var updateRequest = new RestRequest($"api/Genres/{created.Data.GenreId}");
    created.Data.Name = "Updated name";
    updateRequest.AddJsonBody(created.Data);
    _apiClientService.Put<Genre>(updateRequest);

    var readBack = _apiClientService.Get<Genre>(new RestRequest($"api/Genres/{created.Data.GenreId}"));
    readBack.AssertContentContains("Updated name");

    _apiClientService.Delete(new RestRequest($"api/Genres/{created.Data.GenreId}"));   // clean up
}
```

## 3. An error status

```csharp
[TestMethod]
public void GetUnknownAlbum_ReturnsNotFound()
{
    var response = _apiClientService.Get<Album>(new RestRequest("api/Albums/-1"), shouldReturnResponseOnFailure: true);

    response.AssertStatusCode(HttpStatusCode.NotFound);
}
```

## 4. JSON schema

```csharp
[TestMethod]
public void GetAlbum_MatchesTheSchema()
{
    var response = _apiClientService.Get<Album>(new RestRequest("api/Albums/10"));

    response.AssertSchema(File.ReadAllText("Schemas/album.schema.json"));
}
```

## 5. Response time

```csharp
[TestMethod]
public void GetAlbums_RespondsUnderTwoSeconds()
{
    var response = _apiClientService.Get<List<Album>>(new RestRequest("api/Albums"));

    response.AssertExecutionTimeUnder(2);
}
```

## 6. Retry failed requests

```csharp
[TestClass]
[JwtAuthenticationStrategy("<token from config>")]
[RetryFailedRequests(3, 200, TimeUnit.Milliseconds)]   // 3 attempts, 200 ms apart, for every test of the class
public class RetryTests : APITest
{
    [TestMethod]
    public void GetAlbumById_ReturnsTheAlbum()
    {
        var response = App.GetApiClientService().Get<Album>(new RestRequest("api/Albums/10"));

        Assert.AreEqual(10, response.Data.AlbumId);
    }
}
```

## 7. Load test (only when the user asks)

```csharp
[TestMethod]
public void LoadTest_ExecuteNumberOfTimes()
{
    var request = new RestRequest("api/Albums");

    // 5 parallel callers, 1 s between their starts, repeated 5 times
    App.LoadTestService.ExecuteNumberOfTimes(5, 1, 5, () =>
    {
        var response = _apiClientService.Get(request);
        response.AssertSuccessStatusCode();
        response.AssertExecutionTimeUnder(1);
    });
}
```

`App.LoadTestService.ExecuteForTime(numberOfProcesses, pauseBetweenStartSeconds, secondsToBeExecuted, testBody)` runs the same body for a number of seconds. A load test creates real traffic: run it only against an API the user says may be loaded, and under the run rules.
