# BELLATRIX API BDD Logging (C#)

BELLATRIX turns the test run into a readable, human log without Gherkin. The `APITest` base class (`Bellatrix.API.NUnit` / `Bellatrix.API.MSTest`) registers the BDD logging of the assertions, and the framework's own sample shows the request lines too; you write no logging code for this. The log of the BELLATRIX sample test looks like this (shape, not exact text):

```
Start Test
Class = BDDLoggingTests Name = ContentPopulated_When_GetAlbums
Making GET request against resource api/Albums
Response of request GET against resource api/Albums - Completed
```

BELLATRIX assertions add their own entries (what is verified, with the expected value), because they raise events that the BDD logger handles.

## Settings

The log is controlled by `loggingSettings` in `testFrameworkSettings.<Configuration>.json`:

```json
"loggingSettings": {
  "isEnabled": true,
  "isConsoleLoggingEnabled": true,
  "isDebugLoggingEnabled": true,
  "isFileLoggingEnabled": false,
  "shouldMaskSensitiveInfo": true,
  "outputTemplate": "{Message:lj}{NewLine}{Exception}"
}
```

Keep `shouldMaskSensitiveInfo` `true` so tokens do not end up in the log.

## Your own messages

```csharp
Logger.LogInformation("Before the GET request");
var response = client.Get<Album>(request);
```

`Logger` is the BELLATRIX static logger (`using Bellatrix;`).

## Hooks

Two extension points, both registered in `TestsArrange` (run once per class) through `App`:

- **API client plugin**: derive from `ApiClientExecutionPlugin` and override `OnClientInitialized`, `OnRequestTimeout`, `OnMakingRequest`, `OnRequestMade`, `OnRequestFailed`; register with `App.AddApiClientExecutionPlugin<TPlugin>()`.
- **Assertion event handlers**: derive from `AssertExtensionsEventHandlers` and override the `AssertXxxEventHandler` methods (one per assertion, argument `ApiAssertEventArgs`); register with `App.AddAssertionsEventHandler<THandlers>()`, remove with `App.RemoveAssertionsEventHandler<THandlers>()`.

```csharp
using Bellatrix;
using Bellatrix.Api.Events;
using Bellatrix.Api.Extensions;
using Bellatrix.API.MSTest;                      // or Bellatrix.API.NUnit
using Microsoft.VisualStudio.TestTools.UnitTesting;

public class LogRequestTimeApiClientExecutionPlugin : ApiClientExecutionPlugin
{
    protected override void OnRequestMade(object sender, ResponseEventArgs client)
    {
        Logger.LogInformation("A request was made.");
    }
}

[TestClass]
public class AlbumTests : APITest
{
    public override void TestsArrange() => App.AddApiClientExecutionPlugin<LogRequestTimeApiClientExecutionPlugin>();
}
```

Use hooks for cross-cutting needs (timing, request IDs, a debug log); do not put test logic in them.
