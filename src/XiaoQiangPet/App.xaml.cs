using System.Threading;
using System.Windows;

namespace XiaoQiangPet;

public partial class App : System.Windows.Application
{
    private Mutex? _singleInstanceMutex;
    private bool _ownsMutex;

    protected override void OnStartup(StartupEventArgs e)
    {
        var storyOnly = e.Args.Contains("--story");
        var plansOnly = !storyOnly && e.Args.Contains("--plans");
        var agentOnly = !storyOnly && e.Args.Contains("--agent");
        _singleInstanceMutex = new Mutex(true, plansOnly ? "XiaoQiangPet.Plans.SingleInstance" : agentOnly ? "XiaoQiangPet.Agent.SingleInstance" : storyOnly ? "XiaoQiangPet.SecretLife.SingleInstance" + Services.StoryGame.InstanceSuffix : "XiaoQiangPet.SingleInstance", out _ownsMutex);
        if (!_ownsMutex)
        {
            System.Windows.MessageBox.Show(plansOnly ? "日常计划已经打开，请回到原窗口。" : agentOnly ? "资料任务已经打开，请回到原窗口。" : storyOnly ? "秘密生活已经打开，请回到原窗口。若刚关闭旧版游戏，请先退出旧版残留进程再启动。" : "小强已经在桌面上了。", "小强桌面宠物", MessageBoxButton.OK, MessageBoxImage.Information);
            Shutdown();
            return;
        }

        base.OnStartup(e);
        if (!storyOnly) Dispatcher.BeginInvoke(new Action(Services.PlanHub.Start));
        if (plansOnly)
        {
            ShutdownMode = ShutdownMode.OnMainWindowClose;
            MainWindow = new PlanWindow();
            MainWindow.Show();
            return;
        }
        if (agentOnly)
        {
            ShutdownMode = ShutdownMode.OnMainWindowClose;
            MainWindow = new DocumentTaskWindow(new Services.CredentialService(), standalone: true);
            MainWindow.Show();
            return;
        }
        var settingsService = new Services.SettingsService();
        var data = settingsService.Load();
        if (storyOnly)
        {
            ShutdownMode = ShutdownMode.OnMainWindowClose;
            MainWindow = new StoryWindow(data.Profile, data.Settings.SkinId);
            MainWindow.Show();
            return;
        }
        if (!data.Profile.OnboardingCompleted)
        {
            var onboarding = new OnboardingWindow(data.Profile, data.Behavior);
            if (onboarding.ShowDialog() != true)
            {
                Shutdown();
                return;
            }
            data.Profile = onboarding.ResultProfile;
            data.Behavior = onboarding.ResultBehavior;
            settingsService.Save(data.Settings, data.Pet, data.Profile, data.Behavior);
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Optimized, blocking: true, compacting: false);
        }
        var window = new MainWindow();
        MainWindow = window;
        window.Show();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        Services.PlanHub.Stop();
        if (_ownsMutex) _singleInstanceMutex?.ReleaseMutex();
        _singleInstanceMutex?.Dispose();
        base.OnExit(e);
    }
}
