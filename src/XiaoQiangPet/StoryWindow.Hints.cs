using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace XiaoQiangPet;

public partial class StoryWindow
{
    private void ConfigureSceneHint(Button button, string text)
    {
        button.ToolTip = null;
        if (CozyHints.IsChecked != true) return;
        var hint = new ToolTip { Content = text, Placement = PlacementMode.Top,
            PlacementTarget = button, MaxWidth = 260, StaysOpen = true };
        button.ToolTip = hint;
        ToolTipService.SetInitialShowDelay(button, 0);
        ToolTipService.SetBetweenShowDelay(button, 0);
        ToolTipService.SetShowDuration(button, int.MaxValue);
        // Rebuilding or disabling a hotspot must not leave its popup on the next scene.
        button.MouseLeave += (_, _) => hint.IsOpen = false;
        button.Unloaded += (_, _) => hint.IsOpen = false;
        button.IsEnabledChanged += (_, _) => { if (!button.IsEnabled) hint.IsOpen = false; };
    }
}
