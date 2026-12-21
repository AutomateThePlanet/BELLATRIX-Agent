using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;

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
            var popup = new Window { Title = "Verbs Popup", Width = 260, Height = 160, Content = panel };
            popup.Closed += (_, _) => status.Text = "popup-closed";
            popup.Show();
        };

        // Two windows whose titles overlap: "Foo" is also contained in "Foo Settings". Foo is opened first, so Foo Settings is on top
        // and comes first among the desktop's windows: a "contains" match that takes the first hit would attach the wrong one.
        var openFoo = Button("OpenFooButton", "Open Foo windows");
        openFoo.Click += (_, _) =>
        {
            foreach (var (title, label) in new[] { ("Foo", "foo window"), ("Foo Settings", "foo settings window") })
            {
                var panel = new StackPanel { Margin = new Thickness(12) };
                panel.Children.Add(Text("WindowLabel", label));
                new Window { Title = title, Width = 260, Height = 120, Content = panel }.Show();
            }
        };

        // Two windows with exactly the same title: no title can tell them apart.
        var openTwins = Button("OpenTwinsButton", "Open twin windows");
        openTwins.Click += (_, _) =>
        {
            for (var i = 1; i <= 2; i++)
            {
                var panel = new StackPanel { Margin = new Thickness(12) };
                panel.Children.Add(Text("WindowLabel", "twin " + i));
                new Window { Title = "Twin", Width = 260, Height = 120, Content = panel }.Show();
            }
        };

        // Second column: one control per new desktop verb, each reporting its effect in the Status text.
        var reset = Button("ResetButton", "Reset");
        reset.Click += (_, _) => status.Text = "ready";

        // PreviewMouse* sees every button press whatever the Button does with it: ClickCount is 2 on the second press of a double-click.
        var doubleTarget = Button("DoubleButton", "Double target");
        doubleTarget.PreviewMouseLeftButtonDown += (_, e) => status.Text = "lclick=" + e.ClickCount;
        var rightTarget = Button("RightButton", "Right target");
        rightTarget.PreviewMouseRightButtonUp += (_, _) => status.Text = "right-clicked";

        var agree = new CheckBox { Content = "Agree", Margin = new Thickness(0, 4, 0, 4) };
        AutomationProperties.SetAutomationId(agree, "Agree");
        agree.Checked += (_, _) => status.Text = "agree=True";
        agree.Unchecked += (_, _) => status.Text = "agree=False";

        var fruit = new ComboBox { Width = 120, Margin = new Thickness(0, 4, 0, 4), HorizontalAlignment = HorizontalAlignment.Left, ItemsSource = new[] { "Apple", "Banana", "Cherry" } };
        AutomationProperties.SetAutomationId(fruit, "Fruit");
        fruit.SelectionChanged += (_, _) => status.Text = "fruit=" + fruit.SelectedItem;

        var colors = new ListBox { Width = 120, Height = 70, Margin = new Thickness(0, 4, 0, 4), HorizontalAlignment = HorizontalAlignment.Left, ItemsSource = new[] { "Red", "Green", "Blue" } };
        AutomationProperties.SetAutomationId(colors, "Colors");
        colors.SelectionChanged += (_, _) => status.Text = "color=" + colors.SelectedItem;

        // Three conditions that become true one after the other (1.5 s, 3 s, 4.5 s after the click): visible, enabled, gone.
        var later = Text("LaterLabel", "appears later");
        later.Visibility = Visibility.Collapsed;
        var laterButton = Button("LaterButton", "Enabled later");
        laterButton.IsEnabled = false;
        var goneLabel = Text("GoneLabel", "goes away");
        var startTimers = Button("StartTimers", "Start timers");
        startTimers.Click += (_, _) =>
        {
            status.Text = "timers-started";
            Later(1500, () => later.Visibility = Visibility.Visible);
            Later(3000, () => laterButton.IsEnabled = true);
            Later(4500, () => { goneLabel.Visibility = Visibility.Collapsed; status.Text = "timers-done"; });
        };

        var left = new StackPanel { Margin = new Thickness(12) };
        foreach (var child in new UIElement[] { status, greeting, click, input, disabled, hidden, open, openFoo, openTwins })
        {
            left.Children.Add(child);
        }

        var right = new StackPanel { Margin = new Thickness(12) };
        foreach (var child in new UIElement[] { reset, doubleTarget, rightTarget, agree, fruit, colors, startTimers, later, laterButton, goneLabel })
        {
            right.Children.Add(child);
        }

        var main = new Grid();
        main.ColumnDefinitions.Add(new ColumnDefinition());
        main.ColumnDefinitions.Add(new ColumnDefinition());
        Grid.SetColumn(right, 1);
        main.Children.Add(left);
        main.Children.Add(right);

        var window = new Window { Title = "Bellatrix Verbs", Width = 640, Height = 460, Content = main };
        window.StateChanged += (_, _) => status.Text = "state=" + window.WindowState;
        // The process ends with the main window, so a popup that is still open cannot keep a closed test app alive.
        new Application { ShutdownMode = ShutdownMode.OnMainWindowClose }.Run(window);
    }

    private static void Later(int milliseconds, Action action)
    {
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(milliseconds) };
        timer.Tick += (_, _) => { timer.Stop(); action(); };
        timer.Start();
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
