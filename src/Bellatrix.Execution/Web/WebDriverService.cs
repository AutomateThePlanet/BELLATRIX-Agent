using Bellatrix.Execution.Snapshots.Lines;
using Microsoft.Extensions.Logging;
using OpenQA.Selenium;
using OpenQA.Selenium.Support.UI;

namespace Bellatrix.Execution.Web;

/// <summary>
/// Web automation services over native Selenium, mirroring <see cref="DesktopService"/>: navigation,
/// element interaction by selector strategy, a DOM/accessibility snapshot for context-economy capture,
/// plus web-only operations (select, JS execution, waits). Holds no model and no credentials.
/// </summary>
public class WebDriverService
{
    private readonly WebDriverSessionManager _sessionManager;
    private readonly ILogger<WebDriverService> _logger;

    public WebDriverService(WebDriverSessionManager sessionManager, ILogger<WebDriverService> logger)
    {
        _sessionManager = sessionManager;
        _logger = logger;
    }

    #region Navigation

    public async Task<object> NavigateAsync(string sessionId, string url)
    {
        await Task.CompletedTask;
        var driver = _sessionManager.GetDriver(sessionId);
        driver.Navigate().GoToUrl(url);
        return new { success = true, url = driver.Url, title = driver.Title };
    }

    public async Task<object> GoBackAsync(string sessionId)
    {
        await Task.CompletedTask;
        var driver = _sessionManager.GetDriver(sessionId);
        driver.Navigate().Back();
        return new { success = true, url = driver.Url };
    }

    public async Task<object> GoForwardAsync(string sessionId)
    {
        await Task.CompletedTask;
        var driver = _sessionManager.GetDriver(sessionId);
        driver.Navigate().Forward();
        return new { success = true, url = driver.Url };
    }

    public async Task<object> RefreshAsync(string sessionId)
    {
        await Task.CompletedTask;
        var driver = _sessionManager.GetDriver(sessionId);
        driver.Navigate().Refresh();
        return new { success = true, url = driver.Url };
    }

    #endregion

    #region Page Information

    public async Task<string> GetUrlAsync(string sessionId)
    {
        await Task.CompletedTask;
        return _sessionManager.GetDriver(sessionId).Url;
    }

    public async Task<string> GetTitleAsync(string sessionId)
    {
        await Task.CompletedTask;
        return _sessionManager.GetDriver(sessionId).Title;
    }

    public async Task<string> GetPageSourceAsync(string sessionId)
    {
        await Task.CompletedTask;
        return _sessionManager.GetDriver(sessionId).PageSource;
    }

    /// <summary>
    /// Captures the page as raw "lines v1" records (document order, open shadow roots entered) with the in-page
    /// collector. The single capture point of the web snapshot: formatting and saving happen elsewhere
    /// (<see cref="Snapshots.Lines.SnapshotLinesFormatter"/>, <see cref="Snapshots.WebSnapshotStore"/>).
    /// </summary>
    public async Task<IReadOnlyList<RawElementRecord>> CaptureSnapshotRecordsAsync(string sessionId)
    {
        await Task.CompletedTask;
        try
        {
            var driver = _sessionManager.GetDriver(sessionId);
            var json = ((IJavaScriptExecutor)driver).ExecuteScript(SnapshotLinesCollector.Script)?.ToString() ?? "[]";
            return RawElementRecord.ParseArray(json);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to get page snapshot for session {SessionId}", sessionId);
            throw new InvalidOperationException($"Failed to get page snapshot: {ex.Message}", ex);
        }
    }

    #endregion

    /// <summary>A probe over the session's browser, for checking locator candidates live.</summary>
    public Snapshots.Locators.ILocatorProbe CreateLocatorProbe(string sessionId)
        => new SeleniumLocatorProbe(_sessionManager.GetDriver(sessionId));

    #region Element Interaction

    private static IWebElement FindElement(IWebDriver driver, string selector, string strategy, IReadOnlyList<string>? shadowPath)
        => ElementResolver.Find(driver, selector, strategy, shadowPath);

    public async Task<object> ClickElementAsync(string sessionId, string selector, string strategy = "css", IReadOnlyList<string>? shadowPath = null)
    {
        await Task.CompletedTask;
        FindElement(_sessionManager.GetDriver(sessionId), selector, strategy, shadowPath).Click();
        return new { success = true };
    }

    public async Task<object> TypeTextAsync(string sessionId, string selector, string text, string strategy = "css", IReadOnlyList<string>? shadowPath = null)
    {
        await Task.CompletedTask;
        var element = FindElement(_sessionManager.GetDriver(sessionId), selector, strategy, shadowPath);
        element.Clear();
        element.SendKeys(text);
        return new { success = true };
    }

    public async Task<object> ClearElementAsync(string sessionId, string selector, string strategy = "css", IReadOnlyList<string>? shadowPath = null)
    {
        await Task.CompletedTask;
        FindElement(_sessionManager.GetDriver(sessionId), selector, strategy, shadowPath).Clear();
        return new { success = true };
    }

    public async Task<object> SelectOptionAsync(string sessionId, string selector, string value, string strategy = "css", IReadOnlyList<string>? shadowPath = null)
    {
        await Task.CompletedTask;
        var element = FindElement(_sessionManager.GetDriver(sessionId), selector, strategy, shadowPath);
        new SelectElement(element).SelectByText(value);
        return new { success = true };
    }

    #endregion

    #region Element Inspection

    public async Task<string> GetElementTextAsync(string sessionId, string selector, string strategy = "css", IReadOnlyList<string>? shadowPath = null)
    {
        await Task.CompletedTask;
        return FindElement(_sessionManager.GetDriver(sessionId), selector, strategy, shadowPath).Text;
    }

    public async Task<string?> GetElementAttributeAsync(string sessionId, string selector, string attribute, string strategy = "css", IReadOnlyList<string>? shadowPath = null)
    {
        await Task.CompletedTask;
        return FindElement(_sessionManager.GetDriver(sessionId), selector, strategy, shadowPath).GetAttribute(attribute);
    }

    public async Task<bool> IsElementVisibleAsync(string sessionId, string selector, string strategy = "css", IReadOnlyList<string>? shadowPath = null)
    {
        await Task.CompletedTask;
        // False only for an element that exists and is hidden: a missing element throws ElementNotFoundException, any other failure propagates.
        return FindElement(_sessionManager.GetDriver(sessionId), selector, strategy, shadowPath).Displayed;
    }

    public async Task<bool> IsElementEnabledAsync(string sessionId, string selector, string strategy = "css", IReadOnlyList<string>? shadowPath = null)
    {
        await Task.CompletedTask;
        // False only for an element that exists and is disabled: a missing element throws ElementNotFoundException, any other failure propagates.
        return FindElement(_sessionManager.GetDriver(sessionId), selector, strategy, shadowPath).Enabled;
    }

    #endregion

    #region JavaScript, Screenshots, Waits

    public async Task<object?> ExecuteJavaScriptAsync(string sessionId, string script, params object?[] args)
    {
        await Task.CompletedTask;
        var executor = (IJavaScriptExecutor)_sessionManager.GetDriver(sessionId);
        return executor.ExecuteScript(script, args);
    }

    public async Task<string> TakeScreenshotAsync(string sessionId)
    {
        await Task.CompletedTask;
        var screenshot = ((ITakesScreenshot)_sessionManager.GetDriver(sessionId)).GetScreenshot();
        return Convert.ToBase64String(screenshot.AsByteArray);
    }

    public async Task<object> WaitForElementAsync(string sessionId, string selector, int timeoutMs = 30000, string strategy = "css", IReadOnlyList<string>? shadowPath = null)
    {
        await Task.CompletedTask;
        try
        {
            var driver = _sessionManager.GetDriver(sessionId);
            var wait = new WebDriverWait(driver, TimeSpan.FromMilliseconds(timeoutMs));
            wait.IgnoreExceptionTypes(typeof(InvalidOperationException)); // a shadow host that is not there yet is waited for too
            var element = wait.Until(d => ElementResolver.FindAll(d, selector, strategy, shadowPath).FirstOrDefault());
            return new { success = true, found = element != null };
        }
        catch (WebDriverTimeoutException)
        {
            return new { success = false, found = false, error = "Element not found within timeout" };
        }
    }

    public async Task<object> WaitForPageReadyAsync(string sessionId)
    {
        await Task.CompletedTask;
        var driver = _sessionManager.GetDriver(sessionId);
        var executor = (IJavaScriptExecutor)driver;
        var wait = new WebDriverWait(driver, TimeSpan.FromSeconds(30));
        wait.Until(_ => executor.ExecuteScript("return document.readyState")?.ToString() == "complete");
        return new { success = true };
    }

    #endregion
}
