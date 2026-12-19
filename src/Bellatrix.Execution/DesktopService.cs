using Bellatrix.Execution.Snapshots.Desktop;
using Bellatrix.Execution.Snapshots.Lines;
using Microsoft.Extensions.Logging;
using OpenQA.Selenium;
using OpenQA.Selenium.Appium;

namespace Bellatrix.Execution
{
    /// <summary>
    /// Provides Windows desktop automation services using BELLATRIX Desktop framework
    /// </summary>
    public class DesktopService
    {
        private readonly DesktopSessionManager _sessionManager;
        private readonly ILogger<DesktopService> _logger;

        public DesktopService(DesktopSessionManager sessionManager, ILogger<DesktopService> logger)
        {
            _sessionManager = sessionManager;
            _logger = logger;
        }

        #region Window Operations

        /// <summary>
        /// Gets the current window title
        /// </summary>
        public async Task<string> GetWindowTitleAsync(string sessionId)
        {
            var driver = _sessionManager.GetDriver(sessionId);
            return driver.Title;
        }

        /// <summary>
        /// Maximizes the application window
        /// </summary>
        public async Task<object> MaximizeWindowAsync(string sessionId)
        {
            var driver = _sessionManager.GetDriver(sessionId);
            try
            {
                driver.Manage().Window.Maximize();
            }
            catch (NotImplementedException)
            {
                // NovaWindows driver does not support Window.Maximize().
                // Fall back to getting screen size and setting window position/size manually.
                _logger.LogWarning("Window.Maximize() not supported by driver, falling back to manual resize");
                try
                {
                    var screenWidth = driver.Manage().Window.Size.Width;
                    var screenHeight = driver.Manage().Window.Size.Height;
                    driver.Manage().Window.Position = new System.Drawing.Point(0, 0);
                    driver.Manage().Window.Size = new System.Drawing.Size(screenWidth, screenHeight);
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Manual maximize fallback also failed");
                    return new { success = false, reason = "Maximize not supported by this driver" };
                }
            }

            return new { success = true };
        }

        /// <summary>
        /// Closes the application window
        /// </summary>
        public async Task<object> CloseWindowAsync(string sessionId)
        {
            var driver = _sessionManager.GetDriver(sessionId);
            driver.Close();

            return new { success = true };
        }

        #endregion

        #region Page/View Information

        /// <summary>
        /// Gets the XML page source from WinAppDriver
        /// </summary>
        public async Task<string> GetPageSourceAsync(string sessionId)
        {
            var driver = _sessionManager.GetDriver(sessionId);
            return driver.PageSource;
        }

        /// <summary>
        /// Captures the window as raw "lines v1" records (UIA page source, document order). The single capture point of the
        /// desktop snapshot: formatting and saving happen elsewhere
        /// (<see cref="Snapshots.Desktop.DesktopLinesFormatter"/>, <see cref="Snapshots.Desktop.DesktopSnapshotStore"/>).
        /// </summary>
        public async Task<IReadOnlyList<RawElementRecord>> CaptureSnapshotRecordsAsync(string sessionId)
        {
            await Task.CompletedTask;
            try
            {
                var driver = _sessionManager.GetDriver(sessionId);
                return DesktopPageSourceParser.Parse(driver.PageSource);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to get view snapshot for session {SessionId}", sessionId);
                throw new InvalidOperationException($"Failed to get view snapshot: {ex.Message}", ex);
            }
        }

        #endregion

        /// <summary>A probe over the session's window, for checking locator candidates live.</summary>
        public Snapshots.Locators.ILocatorProbe CreateLocatorProbe(string sessionId)
            => new DesktopLocatorProbe(_sessionManager.GetDriver(sessionId));

        #region Element Interaction

        /// <summary>
        /// Finds an element using XPath
        /// </summary>
        private AppiumElement FindElement(AppiumDriver driver, string xpath)
        {
            try
            {
                return driver.FindElement(By.XPath(xpath));
            }
            catch (NoSuchElementException ex)
            {
                throw new ElementNotFoundException($"Element not found with XPath: {xpath}", ex);
            }
        }

        /// <summary>
        /// Clicks an element found by XPath
        /// </summary>
        public async Task<object> ClickElementAsync(string sessionId, string xpath)
        {
            try
            {
                var driver = _sessionManager.GetDriver(sessionId);
                var element = FindElement(driver, xpath);
                element.Click();

                return new { success = true };
            }
            catch (Exception ex) when (ex is not ElementNotFoundException)
            {
                _logger.LogError(ex, "Failed to click element {XPath}", xpath);
                throw new InvalidOperationException($"Failed to click element: {ex.Message}", ex);
            }
        }

        /// <summary>
        /// Types text into an element
        /// </summary>
        public async Task<object> TypeTextAsync(string sessionId, string xpath, string text)
        {
            try
            {
                var driver = _sessionManager.GetDriver(sessionId);
                var element = FindElement(driver, xpath);
                element.Clear();
                element.SendKeys(text);

                return new { success = true };
            }
            catch (Exception ex) when (ex is not ElementNotFoundException)
            {
                _logger.LogError(ex, "Failed to type text into element {XPath}", xpath);
                throw new InvalidOperationException($"Failed to type text: {ex.Message}", ex);
            }
        }

        /// <summary>
        /// Clears the text in an element
        /// </summary>
        public async Task<object> ClearElementAsync(string sessionId, string xpath)
        {
            try
            {
                var driver = _sessionManager.GetDriver(sessionId);
                var element = FindElement(driver, xpath);
                element.Clear();

                return new { success = true };
            }
            catch (Exception ex) when (ex is not ElementNotFoundException)
            {
                _logger.LogError(ex, "Failed to clear element {XPath}", xpath);
                throw new InvalidOperationException($"Failed to clear element: {ex.Message}", ex);
            }
        }

        #endregion

        #region Element Inspection

        /// <summary>
        /// Gets the text content of an element
        /// </summary>
        public async Task<string> GetElementTextAsync(string sessionId, string xpath)
        {
            try
            {
                var driver = _sessionManager.GetDriver(sessionId);
                var element = FindElement(driver, xpath);
                return element.Text;
            }
            catch (Exception ex) when (ex is not ElementNotFoundException)
            {
                _logger.LogError(ex, "Failed to get text from element {XPath}", xpath);
                throw new InvalidOperationException($"Failed to get element text: {ex.Message}", ex);
            }
        }

        /// <summary>
        /// Gets an attribute value from an element
        /// </summary>
        public async Task<string?> GetElementAttributeAsync(string sessionId, string xpath, string attribute)
        {
            try
            {
                var driver = _sessionManager.GetDriver(sessionId);
                var element = FindElement(driver, xpath);
                return element.GetAttribute(attribute);
            }
            catch (Exception ex) when (ex is not ElementNotFoundException)
            {
                _logger.LogError(ex, "Failed to get attribute {Attribute} from element {XPath}", attribute, xpath);
                throw new InvalidOperationException($"Failed to get element attribute: {ex.Message}", ex);
            }
        }

        /// <summary>
        /// Checks if an element is visible/displayed. False only for an element that exists and is hidden: a missing element
        /// throws <see cref="ElementNotFoundException"/>, any other failure an <see cref="InvalidOperationException"/>.
        /// </summary>
        public async Task<bool> IsElementVisibleAsync(string sessionId, string xpath)
        {
            try
            {
                var driver = _sessionManager.GetDriver(sessionId);
                var element = FindElement(driver, xpath);
                return element.Displayed;
            }
            catch (Exception ex) when (ex is not ElementNotFoundException)
            {
                _logger.LogError(ex, "Failed to check whether element {XPath} is visible", xpath);
                throw new InvalidOperationException($"Failed to check whether the element is visible: {ex.Message}", ex);
            }
        }

        /// <summary>
        /// Checks if an element is enabled. False only for an element that exists and is disabled: a missing element
        /// throws <see cref="ElementNotFoundException"/>, any other failure an <see cref="InvalidOperationException"/>.
        /// </summary>
        public async Task<bool> IsElementEnabledAsync(string sessionId, string xpath)
        {
            try
            {
                var driver = _sessionManager.GetDriver(sessionId);
                var element = FindElement(driver, xpath);
                return element.Enabled;
            }
            catch (Exception ex) when (ex is not ElementNotFoundException)
            {
                _logger.LogError(ex, "Failed to check whether element {XPath} is enabled", xpath);
                throw new InvalidOperationException($"Failed to check whether the element is enabled: {ex.Message}", ex);
            }
        }

        #endregion

        #region Screenshots

        /// <summary>
        /// Takes a screenshot of the application window
        /// </summary>
        public async Task<string> TakeScreenshotAsync(string sessionId)
        {
            try
            {
                var driver = _sessionManager.GetDriver(sessionId);
                var screenshot = driver.GetScreenshot();
                return Convert.ToBase64String(screenshot.AsByteArray);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to take screenshot");
                throw new InvalidOperationException($"Failed to take screenshot: {ex.Message}", ex);
            }
        }

        #endregion

        // Locator generation is intentionally NOT implemented here: the model-free CLI delegates all
        // inference to the host AI CLI's isolated locator specialist. The
        // former GenerateXPathLocatorAsync stub and its DesktopElementSummary helper were removed.
    }
}
