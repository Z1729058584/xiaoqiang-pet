using System.Windows;

namespace XiaoQiangPet.Services;

public static class AuxiliaryWindowPolicy
{
    public static T Configure<T>(T window) where T : Window
    {
        window.Owner = null;
        window.Topmost = false;
        return window;
    }

    public static bool? ShowDialog(Window desktopPet, Window dialog)
    {
        var restoreTopmost = desktopPet.Topmost;
        try
        {
            desktopPet.Topmost = false;
            dialog.Owner = desktopPet;
            dialog.Topmost = false;
            return dialog.ShowDialog();
        }
        finally
        {
            desktopPet.Topmost = restoreTopmost;
        }
    }
}
