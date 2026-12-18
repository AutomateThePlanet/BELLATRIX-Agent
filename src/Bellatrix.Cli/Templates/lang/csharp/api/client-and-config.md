# BELLATRIX API Client and Configuration (C#)

## The settings file

`Bellatrix.API` reads the `apiSettings` section of `testFrameworkSettings.<Configuration>.json` (for example `testFrameworkSettings.Debug.json`, copied to the output folder; see `bellatrix-api-project-structure`). If the section is missing the client throws "The API section in testFrameworkSettings.json is missing."

```json
{
  "apiSettings": {
    "baseUrl": "https://api.example.test",
    "clientTimeoutSeconds": "30",
    "maxRetryAttempts": "3",
    "pauseBetweenFailures": "1",
    "ignoreCertificateErrors": "false",
    "timeUnit": "1"
  },
  "loggingSettings": {
    "isEnabled": true,
    "isConsoleLoggingEnabled": true,
    "isDebugLoggingEnabled": true,
    "isFileLoggingEnabled": false,
    "outputTemplate": "{Message:lj}{NewLine}{Exception}"
  }
}
```

| Setting | Meaning |
|---------|---------|
| `baseUrl` | base address of the API; a `RestRequest` resource such as `"api/Albums/10"` is relative to it |
| `clientTimeoutSeconds` | client timeout in seconds |
| `maxRetryAttempts` / `pauseBetweenFailures` / `timeUnit` | default retry policy (`timeUnit`: 0 milliseconds, 1 seconds, 2 minutes) |
| `ignoreCertificateErrors` | accept any TLS certificate (local test servers only) |

Never put real tokens or passwords into the settings file. Read secrets from environment variables or a secret store and pass them to the attribute or the request (see `bellatrix-api-requests`).

## How a test gets its client

```csharp
using Bellatrix.Api;

private ApiClientService _apiClientService;

public override void TestInit()
{
    _apiClientService = App.GetApiClientService();
}
```

- `App` is a property of the base class `APITest` (`Bellatrix.API.NUnit.APITest` or `Bellatrix.API.MSTest.APITest`). It is the BELLATRIX service entry point, not a class you create.
- `App.GetApiClientService()` creates the client on the first call and **reuses** it afterwards (`App.ShouldReuseRestClient` is `true` by default). Its signature is `GetApiClientService(string url = null, bool sharedCookies = true, int maxRetryAttempts = 1, int pauseBetweenFailures = 1, TimeUnit timeUnit = TimeUnit.Seconds)`: with no URL it uses `apiSettings.baseUrl`, and the `maxRetryAttempts` argument (default 1) is what the client gets, so pass it explicitly (or use `[RetryFailedRequests]`, see `bellatrix-api-test-lifecycle`) when you want more retries.
- To call another service, pass its URL: `App.GetApiClientService("https://other.example.test")` (with `App.ShouldReuseRestClient = false` when the first client is already registered), or set `client.BaseUrl`.
- `client.MaxRetryAttempts`, `client.PauseBetweenFailures`, `client.CookieContainer` and `client.WrappedClient` (the RestSharp client) can be changed per client.

## Which base class

Check the project's test packages: `MSTest.TestFramework` → `Bellatrix.API.MSTest`; `NUnit` → `Bellatrix.API.NUnit`. Both give the same `App` and the same workflow hooks (`TestsArrange`, `TestInit`, `TestCleanup`). Match the framework the project uses; for a new project follow the framework in the existing web or desktop tests of the repository.

## Failures are exceptions

A response that is not successful (not 2xx) raises `NotSuccessfulRequestException` after the retries are used up. To assert on an error status, use the generic overload with `shouldReturnResponseOnFailure: true` (see `bellatrix-api-requests`).
