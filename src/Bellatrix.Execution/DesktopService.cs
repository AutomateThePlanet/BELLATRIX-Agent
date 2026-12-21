using Bellatrix.Execution.SessionMounting;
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

        #region Pointer, toggle and selection verbs

        /// <summary>
        /// Double-clicks an element. WinAppDriver 1.2: <c>POST /moveto</c> then <c>POST /doubleclick</c> (its W3C actions refuse a mouse
        /// and it has no <c>windows:</c> scripts); NovaWindows: the <c>windows: click</c> script with <c>times: 2</c> (from its documentation,
        /// not live-verified). A disabled element is refused, because WinAppDriver would answer success and do nothing.
        /// </summary>
        public async Task<object> DoubleClickElementAsync(string sessionId, string xpath, string driverType)
        {
            await Task.CompletedTask;
            try
            {
                var driver = _sessionManager.GetDriver(sessionId);
                var element = FindElement(driver, xpath);
                RequireEnabled(element, xpath);
                if (IsNovaWindows(driverType))
                {
                    driver.ExecuteScript("windows: click", new Dictionary<string, object> { ["elementId"] = element.Id, ["times"] = 2 });
                }
                else
                {
                    var legacy = AsLegacyDriver(driver);
                    legacy.MoveMouseTo(element.Id);
                    legacy.DoubleClickAtMouse();
                }

                return new { success = true };
            }
            catch (Exception ex) when (ex is not ElementNotFoundException)
            {
                _logger.LogError(ex, "Failed to double-click element {XPath}", xpath);
                throw new InvalidOperationException($"Failed to double-click element: {ex.Message}", ex);
            }
        }

        /// <summary>
        /// Right-clicks an element. WinAppDriver 1.2: <c>POST /moveto</c> then <c>POST /click {"button": 2}</c>; NovaWindows: the
        /// <c>windows: click</c> script with <c>button: "right"</c> (from its documentation, not live-verified).
        /// </summary>
        public async Task<object> RightClickElementAsync(string sessionId, string xpath, string driverType)
        {
            await Task.CompletedTask;
            try
            {
                var driver = _sessionManager.GetDriver(sessionId);
                var element = FindElement(driver, xpath);
                RequireEnabled(element, xpath);
                if (IsNovaWindows(driverType))
                {
                    driver.ExecuteScript("windows: click", new Dictionary<string, object> { ["elementId"] = element.Id, ["button"] = "right" });
                }
                else
                {
                    var legacy = AsLegacyDriver(driver);
                    legacy.MoveMouseTo(element.Id);
                    legacy.ClickAtMouse(2);
                }

                return new { success = true };
            }
            catch (Exception ex) when (ex is not ElementNotFoundException)
            {
                _logger.LogError(ex, "Failed to right-click element {XPath}", xpath);
                throw new InvalidOperationException($"Failed to right-click element: {ex.Message}", ex);
            }
        }

        /// <summary>
        /// Puts a toggle control (check box, toggle button) into the wanted state and verifies it. Reads the state first and clicks only
        /// when it differs, so the verb is idempotent. The state is <c>Toggle.ToggleState</c> (<c>0</c>/<c>1</c>/<c>2</c>) on WinAppDriver and the
        /// <c>windows: getToggleState</c> script (<c>Off</c>/<c>On</c>/<c>Indeterminate</c>) on NovaWindows. A control with no toggle state is refused.
        /// </summary>
        public async Task<object> SetCheckedAsync(string sessionId, string xpath, bool wanted, string driverType)
        {
            await Task.CompletedTask;
            try
            {
                var driver = _sessionManager.GetDriver(sessionId);
                var element = FindElement(driver, xpath);
                RequireEnabled(element, xpath);

                var state = ReadToggleState(driver, element, driverType);
                if (state is null)
                {
                    throw new InvalidElementStateException($"The element reports no toggle state, so it is not a check box or toggle button: {xpath}");
                }

                if (state == wanted)
                {
                    return new { success = true, @checked = wanted, changed = false };
                }

                // A three-state box can need a second click to reach the wanted state.
                for (var attempt = 0; attempt < 2; attempt++)
                {
                    element.Click();
                    state = ReadToggleState(driver, element, driverType);
                    if (state == wanted)
                    {
                        return new { success = true, @checked = wanted, changed = true };
                    }
                }

                throw new InvalidElementStateException($"The element did not become {(wanted ? "checked" : "unchecked")} after clicking it: {xpath}");
            }
            catch (Exception ex) when (ex is not ElementNotFoundException)
            {
                _logger.LogError(ex, "Failed to set the checked state of element {XPath}", xpath);
                throw new InvalidOperationException($"Failed to {(wanted ? "check" : "uncheck")} element: {ex.Message}", ex);
            }
        }

        /// <summary>
        /// Selects the item whose <c>Name</c> is exactly <paramref name="text"/> in a combo box or list box. A combo box is expanded first (a
        /// click) because its items are not in the UI tree while it is collapsed. The items are looked up under the control, then on the whole
        /// window (a popup can sit outside the control's subtree). Verified afterwards: a combo box must show the text, a list item must report
        /// <c>SelectionItem.IsSelected</c>. Items of a virtualised list that are scrolled out of view are not in the tree and are not found.
        /// </summary>
        public async Task<object> SelectItemAsync(string sessionId, string xpath, string text)
        {
            await Task.CompletedTask;
            try
            {
                var driver = _sessionManager.GetDriver(sessionId);
                var container = FindElement(driver, xpath);
                RequireEnabled(container, xpath);

                var isCombo = (container.GetAttribute("ControlType") ?? string.Empty).EndsWith("ComboBox", StringComparison.OrdinalIgnoreCase);
                var expanded = false;
                if (isCombo && !string.Equals(container.GetAttribute("ExpandCollapse.ExpandCollapseState"), "Expanded", StringComparison.OrdinalIgnoreCase))
                {
                    container.Click();
                    expanded = true;
                }

                var item = FindItem(driver, container, text);
                if (item is null)
                {
                    if (expanded)
                    {
                        TryCollapse(container);
                    }

                    throw new ElementNotFoundException($"No item named '{text}' in the element: {xpath}");
                }

                item.Click();

                var verified = false;
                if (isCombo)
                {
                    var shown = container.Text;
                    if (!string.IsNullOrEmpty(shown))
                    {
                        if (!string.Equals(shown, text, StringComparison.Ordinal))
                        {
                            throw new InvalidElementStateException($"Clicked the item '{text}' but the combo box shows '{shown}': {xpath}");
                        }

                        verified = true;
                    }
                }
                else
                {
                    var isSelected = item.GetAttribute("SelectionItem.IsSelected");
                    if (string.Equals(isSelected, "False", StringComparison.OrdinalIgnoreCase))
                    {
                        throw new InvalidElementStateException($"Clicked the item '{text}' but the list does not report it as selected: {xpath}");
                    }

                    verified = string.Equals(isSelected, "True", StringComparison.OrdinalIgnoreCase);
                }

                return new { success = true, selected = text, verified };
            }
            catch (Exception ex) when (ex is not ElementNotFoundException)
            {
                _logger.LogError(ex, "Failed to select item {Text} in element {XPath}", text, xpath);
                throw new InvalidOperationException($"Failed to select item: {ex.Message}", ex);
            }
        }

        private static AppiumElement? FindItem(AppiumDriver driver, AppiumElement container, string text)
        {
            var literal = DesktopSessionManager.ToXPathLiteral(text);
            var scoped = container.FindElements(By.XPath($".//ListItem[@Name={literal}]"));
            if (scoped.Count > 0)
            {
                return (AppiumElement)scoped[0];
            }

            var anywhere = driver.FindElements(By.XPath($"//ListItem[@Name={literal}]"));
            return anywhere.Count > 0 ? (AppiumElement)anywhere[0] : null;
        }

        private static void TryCollapse(AppiumElement combo)
        {
            try { combo.Click(); }
            catch (WebDriverException) { /* best effort: the open list is not what failed */ }
        }

        private static bool IsNovaWindows(string driverType)
            => string.Equals(driverType, "NovaWindows", StringComparison.OrdinalIgnoreCase);

        private static AttachedWindowsDriver AsLegacyDriver(AppiumDriver driver)
            => driver as AttachedWindowsDriver
                ?? throw new InvalidOperationException("This session is not bound to a WinAppDriver executor, so the legacy mouse commands are not available.");

        private static void RequireEnabled(AppiumElement element, string xpath)
        {
            if (!element.Enabled)
            {
                throw new ElementNotInteractableException($"The element is disabled: {xpath}");
            }
        }

        // true = on, false = off or indeterminate, null = the element has no toggle state.
        private static bool? ReadToggleState(AppiumDriver driver, AppiumElement element, string driverType)
        {
            var raw = IsNovaWindows(driverType)
                ? driver.ExecuteScript("windows: getToggleState", element)?.ToString()
                : element.GetAttribute("Toggle.ToggleState");
            return raw?.Trim().ToLowerInvariant() switch
            {
                "1" or "on" => true,
                "0" or "off" or "2" or "indeterminate" => false,
                _ => null,
            };
        }

        #endregion

        #region Waiting

        /// <summary>
        /// Polls (every <paramref name="pollMs"/>) until the element is displayed (<c>visible</c>), enabled (<c>enabled</c>), or absent or not
        /// displayed (<c>gone</c>), and returns how long it took. A control that is collapsed is not in the UI tree at all, so for
        /// <c>visible</c> it is "not found yet", never an error. The timeout is checked between polls: a poll that has started is finished first.
        /// Throws <see cref="WaitTimeoutException"/> when the condition never held.
        /// </summary>
        public async Task<long> WaitForAsync(string sessionId, string xpath, string condition, int timeoutMs, int pollMs = 250)
        {
            var driver = _sessionManager.GetDriver(sessionId);
            var clock = System.Diagnostics.Stopwatch.StartNew();
            while (true)
            {
                if (ConditionHolds(driver, xpath, condition))
                {
                    return clock.ElapsedMilliseconds;
                }

                var left = timeoutMs - clock.ElapsedMilliseconds;
                if (left <= 0)
                {
                    throw new WaitTimeoutException(condition, timeoutMs, xpath);
                }

                await Task.Delay((int)Math.Min(pollMs, left));
            }
        }

        private static bool ConditionHolds(AppiumDriver driver, string xpath, string condition)
        {
            // FindElements answers an empty list for a missing element (WinAppDriver 1.2 measured); an invalid XPath still throws.
            var found = driver.FindElements(By.XPath(xpath));
            return condition switch
            {
                "visible" => found.Any(e => Safe(() => e.Displayed, false)),
                "enabled" => found.Count > 0 && Safe(() => found[0].Enabled, false),
                "gone" => !found.Any(e => Safe(() => e.Displayed, false)),
                _ => throw new ArgumentException($"Unknown wait condition '{condition}'."),
            };
        }

        // An element that vanishes between the lookup and the check is a missing element, not a failure.
        private static bool Safe(Func<bool> read, bool whenGone)
        {
            try { return read(); }
            catch (Exception ex) when (ex is StaleElementReferenceException or NoSuchElementException) { return whenGone; }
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

        /// <summary>
        /// Takes a screenshot of one element (the W3C <c>GET /element/{id}/screenshot</c>, which WinAppDriver 1.2 answers with the element's
        /// own PNG, measured).
        /// </summary>
        public async Task<string> TakeElementScreenshotAsync(string sessionId, string xpath)
        {
            await Task.CompletedTask;
            try
            {
                var driver = _sessionManager.GetDriver(sessionId);
                var element = FindElement(driver, xpath);
                return Convert.ToBase64String(element.GetScreenshot().AsByteArray);
            }
            catch (Exception ex) when (ex is not ElementNotFoundException)
            {
                _logger.LogError(ex, "Failed to take a screenshot of element {XPath}", xpath);
                throw new InvalidOperationException($"Failed to take an element screenshot: {ex.Message}", ex);
            }
        }

        #endregion

        // Locator generation is intentionally NOT implemented here: the model-free CLI delegates all
        // inference to the host AI CLI's isolated locator specialist. The
        // former GenerateXPathLocatorAsync stub and its DesktopElementSummary helper were removed.
    }
}
