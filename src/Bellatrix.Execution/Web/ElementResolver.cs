using OpenQA.Selenium;

namespace Bellatrix.Execution.Web;

/// <summary>
/// The one place that turns a selector into elements for the web verbs. Without a shadow path it is exactly
/// <c>driver.FindElement(by)</c>. With a shadow path (<c>["#host", "inner-host"]</c>) it walks host by host:
/// <c>FindElement(host0)</c>, <c>GetShadowRoot()</c>, <c>FindElement(host1)</c>, ... and then looks the selector up
/// inside the innermost open shadow root. Lookups inside a shadow root are CSS only (W3C WebDriver).
/// </summary>
public static class ElementResolver
{
    /// <summary>The most hosts a shadow path may name.</summary>
    public const int MaxShadowHops = 8;

    /// <summary>The Selenium locator for a selector and strategy (<c>css</c>, <c>xpath</c>, <c>id</c>, ...).</summary>
    public static By ByFor(string selector, string strategy) => strategy.ToLowerInvariant() switch
    {
        "css" => By.CssSelector(selector),
        "xpath" => By.XPath(selector),
        "id" => By.Id(selector),
        "class" => By.ClassName(selector),
        "name" => By.Name(selector),
        "tag" => By.TagName(selector),
        "linktext" => By.LinkText(selector),
        "partiallinktext" => By.PartialLinkText(selector),
        _ => throw new ArgumentException($"Unknown selector strategy: {strategy}"),
    };

    /// <summary>The first element the selector finds, in the document or through the shadow path. Throws when there is none.</summary>
    public static IWebElement Find(IWebDriver driver, string selector, string strategy, IReadOnlyList<string>? shadowPath = null)
    {
        var context = SearchContext(driver, strategy, shadowPath);
        try
        {
            return context.FindElement(ByFor(selector, strategy));
        }
        catch (NoSuchElementException ex)
        {
            throw new InvalidOperationException(
                HasPath(shadowPath)
                    ? $"Element not found with {strategy} selector: {selector} (inside the shadow root of {shadowPath![^1]})"
                    : $"Element not found with {strategy} selector: {selector}",
                ex);
        }
    }

    /// <summary>Every element the selector finds in the document or in the innermost root of the shadow path.</summary>
    public static IReadOnlyList<IWebElement> FindAll(IWebDriver driver, string selector, string strategy, IReadOnlyList<string>? shadowPath = null)
        => SearchContext(driver, strategy, shadowPath).FindElements(ByFor(selector, strategy));

    /// <summary>The place a selector is looked up in: the driver, or the innermost open shadow root of <paramref name="shadowPath"/>.</summary>
    public static ISearchContext SearchContext(IWebDriver driver, string strategy, IReadOnlyList<string>? shadowPath)
    {
        if (!HasPath(shadowPath))
        {
            return driver;
        }

        if (!string.Equals(strategy, "css", StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException($"A shadow path needs the css strategy (lookups inside a shadow root are CSS only), not '{strategy}'.");
        }

        if (shadowPath!.Count > MaxShadowHops)
        {
            throw new ArgumentException($"A shadow path names at most {MaxShadowHops} hosts.");
        }

        ISearchContext context = driver;
        for (var i = 0; i < shadowPath.Count; i++)
        {
            context = Descend(context, shadowPath[i], i, shadowPath.Count);
        }

        return context;
    }

    /// <summary>One hop: the host (unique or not, the first match) in <paramref name="context"/>, then its open shadow root.</summary>
    public static ISearchContext Descend(ISearchContext context, string hostSelector, int hop, int hops)
    {
        IWebElement host;
        try
        {
            host = context.FindElement(By.CssSelector(hostSelector));
        }
        catch (NoSuchElementException ex)
        {
            throw new InvalidOperationException($"Shadow host not found: '{hostSelector}' (host {hop + 1} of {hops}).", ex);
        }

        try
        {
            return host.GetShadowRoot();
        }
        catch (NoSuchShadowRootException ex)
        {
            throw new InvalidOperationException($"'{hostSelector}' (host {hop + 1} of {hops}) has no open shadow root.", ex);
        }
    }

    private static bool HasPath(IReadOnlyList<string>? shadowPath) => shadowPath is { Count: > 0 };
}
