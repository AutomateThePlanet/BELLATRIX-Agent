# BELLATRIX API Data-Driven Tests (C#)

## Test data

- Prefer **unique generated data** for anything a test creates, so runs do not collide: `Guid.NewGuid()`, or AutoFixture when the project already references it:

```csharp
using AutoFixture;

private readonly Fixture _fixture = new Fixture();

var newGenre = _fixture.Create<Genre>();
```

- Keep fixed, meaningful data (ids, names a test case names) in the test or in a `Helpers/` constants class, never a real credential or a private URL.
- Models live in `Models/` (one class per body); reuse them for requests and typed responses.

## Parameterized tests

Use the test framework's feature, one set of inputs per row:

MSTest:

```csharp
using Microsoft.VisualStudio.TestTools.UnitTesting;
using RestSharp;

[TestMethod]
[DataRow("api/Albums/10", 10)]
[DataRow("api/Albums/11", 11)]
public void GetAlbum_ReturnsRequestedId(string resource, int expectedId)
{
    var response = App.GetApiClientService().Get<Album>(new RestRequest(resource));

    Assert.AreEqual(expectedId, response.Data.AlbumId);
}
```

NUnit:

```csharp
using NUnit.Framework;
using RestSharp;

[TestCase("api/Albums/10", 10)]
[TestCase("api/Albums/11", 11)]
public void GetAlbum_ReturnsRequestedId(string resource, int expectedId)
{
    var response = App.GetApiClientService().Get<Album>(new RestRequest(resource));

    Assert.That(response.Data.AlbumId, Is.EqualTo(expectedId));
}
```

Use `[DynamicData]` (MSTest) or `[TestCaseSource]` (NUnit) when the rows come from a method or a file.

## Not for SPECTRA test cases

A SPECTRA test case is **one test method with its own TC-ID marker**, even when two cases differ only in data. Do not merge cases into one parameterized test and never use `[TestCase]`/`[DataRow]` as the TC-ID marker (that attribute parameterizes). Parameterize only when no TC-ID is involved (for example "every list endpoint returns 200").

## Load and repetition

Repeating a request many times in parallel is `App.LoadTestService` (see `bellatrix-api-recipes`), not a data-driven test.
