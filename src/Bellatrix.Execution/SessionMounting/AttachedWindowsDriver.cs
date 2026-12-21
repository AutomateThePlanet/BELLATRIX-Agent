using OpenQA.Selenium;
using OpenQA.Selenium.Appium;

namespace Bellatrix.Execution.SessionMounting;

/// <summary>
/// A minimal concrete <see cref="AppiumDriver"/> for a mounted (attach-by-id) session.
/// <see cref="AppiumDriver"/> itself exposes a public
/// <c>AppiumDriver(ICommandExecutor, ICapabilities)</c> constructor but is abstract, and
/// <see cref="OpenQA.Selenium.Appium.Windows.WindowsDriver"/> does not redeclare (constructors are
/// never inherited in C#) a constructor with that signature — every <c>WindowsDriver</c> constructor
/// always sends a real W3C <c>NewSession</c> handshake. This subclass adds a public
/// forwarding constructor, letting a driver be bound directly to an <see cref="AttachExistingSessionExecutor"/>
/// without reflection. All UI automation members (FindElement, PageSource, Title, GetScreenshot, …)
/// are inherited unchanged from <see cref="AppiumDriver"/>, the same base <see cref="OpenQA.Selenium.Appium.Windows.WindowsDriver"/>
/// uses — so <see cref="DesktopService"/> works identically against either driver type.
/// <para>
/// It also carries the three legacy JSON Wire mouse commands WinAppDriver 1.2 answers where it refuses the W3C actions
/// (<c>POST /actions</c> with a mouse pointer answers "unsupported operation") and the <c>windows:</c> scripts
/// (<c>POST /execute</c> is "Command not implemented"): move to an element, double-click, click with a mouse button. Measured on
/// WinAppDriver 1.2 in the Desktop E2E job (the 3.4.0 probe; the results are in docs/TESTING.md).
/// </para>
/// </summary>
public sealed class AttachedWindowsDriver : AppiumDriver
{
    private const string MoveToCommand = "wadMoveTo";
    private const string DoubleClickCommand = "wadDoubleClick";
    private const string ClickCommand = "wadClick";

    public AttachedWindowsDriver(ICommandExecutor executor, ICapabilities capabilities)
        : base(executor, capabilities)
    {
        RegisterInternalDriverCommand(MoveToCommand, new HttpCommandInfo("POST", "/session/{sessionId}/moveto"));
        RegisterInternalDriverCommand(DoubleClickCommand, new HttpCommandInfo("POST", "/session/{sessionId}/doubleclick"));
        RegisterInternalDriverCommand(ClickCommand, new HttpCommandInfo("POST", "/session/{sessionId}/click"));
    }

    /// <summary>Moves the mouse to the centre of an element (<c>POST /moveto {"element": id}</c>).</summary>
    public void MoveMouseTo(string elementId)
        => Execute(MoveToCommand, new Dictionary<string, object> { ["element"] = elementId });

    /// <summary>Double-clicks where the mouse is (<c>POST /doubleclick</c>).</summary>
    public void DoubleClickAtMouse()
        => Execute(DoubleClickCommand, new Dictionary<string, object>());

    /// <summary>Clicks where the mouse is with a mouse button, 0 = left, 1 = middle, 2 = right (<c>POST /click {"button": n}</c>).</summary>
    public void ClickAtMouse(int button)
        => Execute(ClickCommand, new Dictionary<string, object> { ["button"] = button });
}
