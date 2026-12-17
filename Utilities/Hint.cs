using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace PurgeWin.Utilities;

public static class Hint
{
    /// Icon-only buttons need the same text twice: as a tooltip and for screen readers.
    public static void Set(DependencyObject target, string text)
    {
        ToolTipService.SetToolTip(target, text);
        AutomationProperties.SetName(target, text);
    }

    /// Applies a search once typing pauses, so long lists are not rebuilt on every key.
    public static async void AfterTyping(TextBox box, Action<string> apply)
    {
        var text = box.Text;
        await Task.Delay(180);
        if (box.Text == text) apply(text);
    }
}
