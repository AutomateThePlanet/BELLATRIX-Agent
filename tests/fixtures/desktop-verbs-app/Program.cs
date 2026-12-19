using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace Bellatrix.VerbsApp;

/// <summary>
/// Every control reports what happened to it in the Status text, so the E2E asserts an effect the app itself shows:
/// click sets "clicked", typing sets "text=&lt;value&gt;", maximizing sets "state=Maximized", the dialog's OK sets its own label.
/// </summary>
internal static class Program
{
    [STAThread]
    private static void Main()
    {
        var status = Text("Status", "ready");
        var greeting = Text("Greeting", "Hello Bellatrix");

        var click = Button("ClickButton", "Click me");
        click.Click += (_, _) => status.Text = "clicked";

        var input = new TextBox { Width = 200, Margin = new Thickness(0, 4, 0, 4) };
        AutomationProperties.SetAutomationId(input, "Input");
        input.TextChanged += (_, _) => status.Text = "text=" + input.Text;

        var disabled = Button("DisabledButton", "Disabled");
        disabled.IsEnabled = false;

        var hidden = Button("HiddenButton", "Hidden");
        hidden.Visibility = Visibility.Collapsed;

        var open = Button("OpenDialogButton", "Open dialog");
        open.Click += (_, _) =>
        {
            var label = Text("DialogLabel", "dialog");
            var ok = Button("DialogOk", "OK");
            ok.Click += (_, _) => label.Text = "ok pressed";
            var panel = new StackPanel { Margin = new Thickness(12) };
            panel.Children.Add(label);
            panel.Children.Add(ok);
            new Window { Title = "Bellatrix Verbs Dialog", Width = 260, Height = 160, Content = panel }.Show();
        };

        var main = new StackPanel { Margin = new Thickness(12) };
        foreach (var child in new UIElement[] { status, greeting, click, input, disabled, hidden, open })
        {
            main.Children.Add(child);
        }

        var window = new Window { Title = "Bellatrix Verbs", Width = 360, Height = 360, Content = main };
        window.StateChanged += (_, _) => status.Text = "state=" + window.WindowState;
        new Application().Run(window);
    }

    private static TextBlock Text(string id, string text)
    {
        var block = new TextBlock { Text = text, Margin = new Thickness(0, 0, 0, 4) };
        AutomationProperties.SetAutomationId(block, id);
        return block;
    }

    private static Button Button(string id, string content)
    {
        var button = new Button { Content = content, Width = 120, Margin = new Thickness(0, 4, 0, 4), HorizontalAlignment = HorizontalAlignment.Left };
        AutomationProperties.SetAutomationId(button, id);
        return button;
    }
}
