using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace Bellatrix.SampleApp;

/// <summary>
/// One window with three controls that have no usable AutomationId and no Name, each for a different rung of the
/// <c>desktop locator</c> ladder:
/// <list type="bullet">
/// <item>an unnamed TextBox: its only stable handle is the ClassName (<c>//Edit[@ClassName='TextBox']</c>);</item>
/// <item>an unnamed CheckBox inside a group that has a stable AutomationId: only the scoped control-type XPath is stable;</item>
/// <item>a ComboBox whose AutomationId is a generated-looking GUID: nothing stable, only a brittle candidate.</item>
/// </list>
/// </summary>
internal static class Program
{
    [STAThread]
    private static void Main()
    {
        var group = new GroupBox { Content = new CheckBox() };
        AutomationProperties.SetAutomationId(group, "OptionsGroup");

        var generated = new ComboBox { Width = 160 };
        AutomationProperties.SetAutomationId(generated, "0b9f3c1e-4a5b-4c6d-8e7f-1a2b3c4d5e6f");

        var panel = new StackPanel { Margin = new Thickness(12) };
        panel.Children.Add(new TextBox { Width = 160, Margin = new Thickness(0, 0, 0, 8) });
        panel.Children.Add(group);
        panel.Children.Add(generated);

        new Application().Run(new Window { Title = "Bellatrix Sample", Width = 300, Height = 220, Content = panel });
    }
}
