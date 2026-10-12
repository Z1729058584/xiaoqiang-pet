using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using XiaoQiangPet;
using XiaoQiangPet.Models;
using XiaoQiangPet.Services;

internal static class Program
{
    private static int _checks;
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    private static void Check(bool value, string name)
    {
        if (!value) throw new Exception(name);
        Console.WriteLine("PASS " + name);
        _checks++;
    }
    private static object? Invoke(MainWindow window, string method, params object[] args) =>
        typeof(MainWindow).GetMethod(method, Private)!.Invoke(window, args);
    private static T Field<T>(MainWindow window, string name) =>
        (T)typeof(MainWindow).GetField(name, Private | BindingFlags.Public)!.GetValue(window)!;
    private static void Put(MainWindow window, string name, object value) =>
        typeof(MainWindow).GetField(name, Private)!.SetValue(window, value);

    [STAThread]
    private static void Main(string[] args)
    {
        var root = Path.Combine(Path.GetTempPath(), "XiaoQiangRuntime-" + Guid.NewGuid().ToString("N"));
        Environment.SetEnvironmentVariable("XIAOQIANG_DATA_DIR", root);
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        var service = new SettingsService();
        var data = new AppData();
        data.Settings.SoundEnabled = false;
        data.Settings.SkinId = PetSkinService.OrangeLonghairSkinId;
        data.Profile.OnboardingCompleted = true;
        service.Save(data.Settings, data.Pet, data.Profile, data.Behavior);
        var window = new MainWindow();
        try
        {
            var elapsed = Field<Stopwatch>(window, "_clock");
            var skinScales = Field<Dictionary<string, double>>(window, "_frameScales");
            Check(skinScales["idle_0"] == 1 && skinScales["walk_0"] > 1.1 &&
                skinScales["playing_0"] > 1.1, "orange movement and play match sitting height");
            foreach (var skinId in new[] { PetSkinService.DefaultSkinId, PetSkinService.BlueWhiteFemaleSkinId, PetSkinService.RagdollSkinId, PetSkinService.OrangeLonghairSkinId })
            {
                var pack = PetSpriteLoader.Load(PetSkinService.Get(skinId));
                Check(pack.FrameScales.All(item => item.Value is >= 1 and <= 1.27 &&
                    PetSpriteScaleService.Bounds(pack.AlphaMasks[item.Key]).Width * item.Value <= 246.01),
                    skinId + " normalized frames stay inside the window");
                if (skinId == PetSkinService.DefaultSkinId)
                    Check(pack.FrameScales["eat_0"] > 1.2 && pack.FrameScales["walk_v2_0"] > 1,
                        "original skin eating and walking match sitting height");
            }
            Invoke(window, "StartPlay");
            Check(Field<PetState>(window, "_state") == PetState.Playing, "play starts");
            Check(Field<double?>(window, "_followTargetX") is null, "sprite play has no walking target");
            Put(window, "_stateStartedAt", elapsed.Elapsed - TimeSpan.FromSeconds(1.59));
            Invoke(window, "UpdateAnimation", elapsed.Elapsed.TotalSeconds);
            Check(Field<int>(window, "_frameIndex") == 7, "play reaches its last pose");
            var started = Field<TimeSpan>(window, "_stateStartedAt");
            Invoke(window, "StartPlay");
            Check(Field<TimeSpan>(window, "_stateStartedAt") == started, "repeated play input does not restart the jump");
            Put(window, "_stateStartedAt", elapsed.Elapsed - TimeSpan.FromSeconds(5));
            Invoke(window, "UpdateAnimation", elapsed.Elapsed.TotalSeconds);
            Check(Field<int>(window, "_frameIndex") == 7, "late render does not loop play poses");
            Put(window, "_stateUntil", elapsed.Elapsed - TimeSpan.FromSeconds(1));
            Invoke(window, "UpdateState");
            Check(Field<PetState>(window, "_state") == PetState.Idle, "play expires to idle");

            Invoke(window, "SetState", PetState.Landing, 0.72);
            Put(window, "_stateStartedAt", elapsed.Elapsed - TimeSpan.FromSeconds(0.65));
            Invoke(window, "UpdateAnimation", elapsed.Elapsed.TotalSeconds);
            Check(Field<int>(window, "_frameIndex") == 4, "landing holds final pose instead of repeating");
            Invoke(window, "RunAttentionNudge");
            Invoke(window, "SetState", PetState.Idle, 0.0);
            Check(!Field<TranslateTransform>(window, "SpriteTranslate").HasAnimatedProperties, "state change cancels stale translation animation");

            Put(window, "_isGrounded", true);
            Check((bool)Invoke(window, "TryBackflip")!, "grounded backflip starts");
            Check(!(bool)Invoke(window, "TryBackflip")!, "backflip cannot reenter");
            Put(window, "_stateStartedAt", elapsed.Elapsed - TimeSpan.FromSeconds(3));
            Invoke(window, "UpdateAnimation", elapsed.Elapsed.TotalSeconds);
            Check(Field<int>(window, "_frameIndex") == 11, "late backflip stays on last pose");
            Put(window, "_stateUntil", elapsed.Elapsed - TimeSpan.FromSeconds(1));
            Invoke(window, "UpdateState");
            Check(Field<PetState>(window, "_state") == PetState.Idle, "backflip times out to idle");
            Check(!(bool)Invoke(window, "TryBackflip")!, "backflip cooldown survives state completion");
            Put(window, "_nextManualBackflip", TimeSpan.Zero);
            Check((string)Invoke(window, "RequestBackflip")! == "开始后空翻啦。", "manual request bypasses automatic cooldown");
            Check(((string)Invoke(window, "RequestBackflip")!).Contains("正在"), "manual repeat reports active animation");
            Put(window, "_stateUntil", elapsed.Elapsed - TimeSpan.FromSeconds(1));
            Invoke(window, "UpdateState");
            Check(((string)Invoke(window, "RequestBackflip")!).Contains("稍等"), "manual input has short debounce");
            var commands = (IReadOnlyList<PetVoiceCommand>)Invoke(window, "BuildVoiceCommands")!;
            var router = new PetCommandRouter();
            foreach (var phrase in new[] { "后空翻", "帮我翻个跟头", "小强表演一个后空翻", "你能后空翻吗" })
                Check(router.Match(phrase, commands)?.Command.Name == "后空翻", "shared chat/voice route: " + phrase);
            foreach (var phrase in new[] { "不要后空翻", "后空翻没有实现", "什么是后空翻" })
                Check(router.Match(phrase, commands)?.Command.Name != "后空翻", "non-request is not executed: " + phrase);
            Invoke(window, "SetState", PetState.Sleeping, 60.0);
            Check(((string)Invoke(window, "RequestBackflip")!).Contains("睡觉"), "sleep rejection is specific");
            Invoke(window, "SetState", PetState.Idle, 0.0);
            Put(window, "_nextManualBackflip", TimeSpan.Zero);
            Invoke(window, "BuildContextMenu");
            var visual = Field<FrameworkElement>(window, "PetVisual");
            var flipMenu = visual.ContextMenu!.Items.OfType<MenuItem>().Single(item => (string?)item.Header == "后空翻");
            flipMenu.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Check(Field<PetState>(window, "_state") == PetState.Backflip, "actual menu handler starts backflip");
            foreach (var facing in new[] { false, true })
            {
                Put(window, "_facingRight", facing);
                for (var frame = 0; frame < 12; frame++)
                {
                    Put(window, "_stateStartedAt", elapsed.Elapsed - TimeSpan.FromSeconds((frame + 0.1) / 10));
                    Invoke(window, "UpdateAnimation", elapsed.Elapsed.TotalSeconds);
                    Check(Field<int>(window, "_frameIndex") == frame, $"backflip facing={facing} pose={frame}");
                }
            }
            Put(window, "_stateUntil", elapsed.Elapsed - TimeSpan.FromSeconds(1));
            Invoke(window, "UpdateState");

            Invoke(window, "StartWalk", PetState.Walking, 100.0, 200.0);
            Put(window, "_stateUntil", elapsed.Elapsed - TimeSpan.FromSeconds(1));
            Invoke(window, "UpdateState");
            Check(Field<PetState>(window, "_state") == PetState.Idle, "unreachable walking target has a timeout");
            Put(window, "_dragging", true);
            Invoke(window, "SetState", PetState.Dragged, 0.0);
            Invoke(window, "Pet_LostMouseCapture", window, new MouseEventArgs(Mouse.PrimaryDevice, 0));
            Check(!Field<bool>(window, "_dragging") && Field<PetState>(window, "_state") == PetState.Landing,
                "lost mouse capture recovers from dragged state");

            var area = (Rect)Invoke(window, "CurrentWorkArea")!;
            window.Top = area.Top;
            Put(window, "_dragging", true);
            Invoke(window, "SetState", PetState.Dragged, 0.0);
            Check(((string)Invoke(window, "RequestBackflip")!).Contains("放下来"), "dragging still blocks manual flip");
            Invoke(window, "CompleteDrag");
            Check(!Field<bool>(window, "_isGrounded"), "drop away from screen bottom remains ungrounded");
            Check(((string)Invoke(window, "RequestBackflip")!).Contains("站稳"), "landing animation still blocks flip");
            Put(window, "_stateUntil", elapsed.Elapsed - TimeSpan.FromSeconds(1));
            Invoke(window, "UpdateState");
            Put(window, "_nextBackflip", TimeSpan.Zero);
            Put(window, "_nextManualBackflip", TimeSpan.Zero);
            Check(!(bool)Invoke(window, "TryBackflip")!, "automatic flip still requires screen bottom");
            var dropTop = window.Top;
            Check((string)Invoke(window, "RequestBackflip")! == "开始后空翻啦。", "manual flip after floating drop succeeds");
            Put(window, "_stateUntil", elapsed.Elapsed - TimeSpan.FromSeconds(1));
            Invoke(window, "UpdateState");
            Check(window.Top == dropTop && !Field<bool>(window, "_isGrounded"), "manual flip preserves floating placement");
            Invoke(window, "Save");
            Pump(Field<Task>(window, "_saveTask"));
            var savedPet = service.Load().Pet;
            Put(window, "_pet", savedPet);
            window.Top = area.Bottom;
            Invoke(window, "RestorePosition");
            Put(window, "_nextManualBackflip", TimeSpan.Zero);
            Check(window.Top == dropTop && !Field<bool>(window, "_isGrounded"), "saved floating position restored");
            Check((string)Invoke(window, "RequestBackflip")! == "开始后空翻啦。", "manual flip at restored floating position succeeds");

            var switches = new[] {
                (Task<bool>)Invoke(window, "SwitchSkinAsync", PetSkinService.RagdollSkinId)!,
                (Task<bool>)Invoke(window, "SwitchSkinAsync", PetSkinService.BlueWhiteFemaleSkinId)!,
                (Task<bool>)Invoke(window, "SwitchSkinAsync", PetSkinService.OrangeLonghairSkinId)!
            };
            Pump(Task.WhenAll(switches));
            Check(Field<PetSkinDefinition>(window, "_skin").Id == PetSkinService.OrangeLonghairSkinId, "latest skin selection wins cancellation race");
            var pending = (Task<bool>)Invoke(window, "SwitchSkinAsync", PetSkinService.RagdollSkinId)!;
            var pulses = Pump(pending);
            Check(pending.Result && pulses > 0, "dispatcher remains responsive during skin decode");
            Pump((Task<bool>)Invoke(window, "SwitchSkinAsync", PetSkinService.OrangeLonghairSkinId)!);
            Check(Field<Dictionary<string, BitmapImage>>(window, "_images").Values.All(image => image.IsFrozen), "background-loaded images are frozen");

            var saves = new List<Task>();
            for (var i = 0; i < 200; i++)
            {
                data.Pet.InteractionCount = i;
                saves.Add(service.SaveAsync(data.Settings, data.Pet, data.Profile, data.Behavior));
            }
            Pump(Task.WhenAll(saves));
            Check(service.Load().Pet.InteractionCount == 199, "concurrent saves persist newest snapshot");
            Check(!File.Exists(Path.Combine(root, "settings.json.tmp")), "atomic save leaves no temporary file");

            var panel = (FrameworkElement)window.Content;
            panel.Measure(new Size(256, 312));
            panel.Arrange(new Rect(0, 0, 256, 312));
            panel.UpdateLayout();
            foreach (var (state, seconds) in new[] { (PetState.Idle, 0.0), (PetState.Playing, 0.8), (PetState.Backflip, 0.6), (PetState.Sleeping, 0.0) })
            {
                Invoke(window, "SetState", state, 2.0);
                Put(window, "_stateStartedAt", elapsed.Elapsed - TimeSpan.FromSeconds(seconds));
                Invoke(window, "UpdateAnimation", elapsed.Elapsed.TotalSeconds);
                var petImage = Field<Image>(window, "PetImage");
                var alpha = Field<Dictionary<string, byte[]>>(window, "_alphaMasks")[Field<string>(window, "_currentFrame")];
                var pixel = Array.FindIndex(alpha, value => value > 200);
                var opaque = petImage.TranslatePoint(new Point(pixel % 256 + 0.5, pixel / 256 + 0.5), panel);
                var empty = petImage.TranslatePoint(new Point(0.5, 0.5), panel);
                Check((bool)Invoke(window, "IsPetPixelHit", opaque)! && !(bool)Invoke(window, "IsPetPixelHit", empty)!,
                    state + " hit test follows the transformed sprite");
                var render = new RenderTargetBitmap(256, 312, 96, 96, PixelFormats.Pbgra32);
                render.Render(panel);
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(render));
                using var output = File.Create(Path.Combine(root, state + ".png"));
                encoder.Save(output);
            }
            if (args.Contains("--soak")) Soak(window, 90);
            Console.WriteLine($"PET_RUNTIME_SMOKE_OK {_checks}; previews={root}; no foreground windows or real API calls");
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine(exception);
            Environment.ExitCode = 1;
        }
        finally
        {
            Field<SoundService>(window, "_sound").Dispose();
            Put(window, "_isExiting", true);
            window.Close();
            app.Shutdown();
        }
    }

    private static void Soak(MainWindow window, int seconds)
    {
        var clock = Stopwatch.StartNew();
        var petClock = Field<Stopwatch>(window, "_clock");
        Put(window, "_lastTick", petClock.Elapsed);
        Invoke(window, "SetState", PetState.Idle, 0.0);
        var done = new TaskCompletionSource();
        var frames = 0;
        var maxGap = 0.0;
        var previous = clock.Elapsed.TotalMilliseconds;
        var animation = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(16) };
        var behavior = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(100) };
        behavior.Tick += (_, _) => Invoke(window, "Tick", window, EventArgs.Empty);
        animation.Tick += (_, _) =>
        {
            var now = clock.Elapsed.TotalMilliseconds;
            maxGap = Math.Max(maxGap, now - previous);
            previous = now;
            Invoke(window, "UpdateMovement", 0.016);
            Invoke(window, "UpdateAnimation", petClock.Elapsed.TotalSeconds);
            frames++;
            if (clock.Elapsed.TotalSeconds >= seconds) done.TrySetResult();
        };
        animation.Start();
        behavior.Start();
        try { Pump(done.Task, seconds + 10); }
        finally { animation.Stop(); behavior.Stop(); }
        Invoke(window, "Save");
        Pump(Field<Task>(window, "_saveTask"));
        Check(frames > seconds * 10 && maxGap < 1500, $"{seconds}s dispatcher soak: frames={frames}, max-gap-ms={maxGap:F0}");
    }

    private static int Pump(Task task, int timeoutSeconds = 30)
    {
        var timer = Stopwatch.StartNew();
        var pulses = 0;
        while (!task.IsCompleted)
        {
            if (timer.Elapsed > TimeSpan.FromSeconds(timeoutSeconds)) throw new TimeoutException("test task stalled");
            var frame = new DispatcherFrame();
            Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => frame.Continue = false));
            Dispatcher.PushFrame(frame);
            Thread.Sleep(1);
            pulses++;
        }
        task.GetAwaiter().GetResult();
        return pulses;
    }
}
