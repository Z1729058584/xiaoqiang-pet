using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using XiaoQiangPet;
using XiaoQiangPet.Models;
using XiaoQiangPet.Services;

internal static class Program
{
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    static int checks;
    static T Field<T>(object o, string name) => (T)o.GetType().GetField(name, Private)!.GetValue(o)!;
    static object? Call(object o, string name, params object[] args) => o.GetType().GetMethod(name, Private)!.Invoke(o, args);
    static bool Home(StoryWindow w) => (bool)typeof(StoryWindow).GetProperty("IsPersonalHome", Private)!.GetValue(w)!;
    static void Check(bool result, string label) { if (!result) throw new Exception(label); Console.WriteLine("PASS " + label); checks++; }
    static void CloseDialogue(StoryWindow w)
    {
        Field<SceneDialogue>(w, "_dialogue").Clear();
        Call(w, "UpdateSceneDialogue"); Call(w, "RefreshSceneHotspots");
    }
    static void Arrive(StoryWindow w)
    {
        var clock = Field<System.Diagnostics.Stopwatch>(w, "_clock");
        for (int i = 0; i < 1200 && !Field<SceneDialogue>(w, "_dialogue").IsOpen; i++) {
            typeof(StoryWindow).GetField("_lastRender", Private)!.SetValue(w, clock.Elapsed.TotalSeconds - 0.05);
            Call(w, "RenderStage", null!, EventArgs.Empty);
            Call(w, "TickHome");
        }
        Check(Field<SceneDialogue>(w, "_dialogue").IsOpen, "movement reaches interaction without teleporting");
    }
    static void Render(StoryWindow w, string path, double width, double height)
    {
        Call(w, "RenderStage", null!, EventArgs.Empty);
        var root = (FrameworkElement)w.Content;
        root.Measure(new Size(width, height)); root.Arrange(new Rect(0, 0, width, height)); root.UpdateLayout();
        var bmp = new RenderTargetBitmap((int)width, (int)height, 96, 96, PixelFormats.Pbgra32); bmp.Render(root);
        var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bmp));
        using var file = File.Create(path); encoder.Save(file);
        Check(Field<Image>(w, "SceneBackdrop").Source is not null, "scene asset rendered " + width);
        Check(Field<Image>(w, "PetImage").Source is not null, "pet sprite rendered " + width);
    }
    [STAThread]
    static void Main()
    {
        var root = Path.Combine(Path.GetTempPath(), "XiaoQiangHome-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root); Environment.SetEnvironmentVariable("XIAOQIANG_DATA_DIR", root);
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
        StoryWindow? w = null;
        try
        {
            var path = Path.Combine(root, "secret-life-v1.json");
            File.WriteAllText(path, JsonSerializer.Serialize(new StorySave { Muted = true }));
            var profile = new PetProfile { Name = "团团", OnboardingCompleted = true };
            w = new StoryWindow(profile, PetSkinService.OrangeLonghairSkinId);
            Check(Home(w), "fresh save defaults to personal home");
            Check(Field<TextBlock>(w, "SceneLocation").Text.Contains("团团"), "home uses companion name");
            Check(Field<Canvas>(w, "SceneHotspots").Children.Count == 5, "five physical entry points");
            var frameScales = Field<Dictionary<string, double>>(w, "_frameScales");
            Check(frameScales["idle_0"] == 1 && frameScales["walk_0"] > 1.1 &&
                frameScales["playing_0"] > 1.1, "scene movement uses the same body size correction");
            var game = Field<StoryGame>(w, "_game");
            var clockNow = DateTimeOffset.UtcNow;
            var needs = game.Data.Wellbeing;
            Check(needs.Hunger == 25 && needs.Happiness == 70 && needs.Sleepiness == 25, "legacy save receives default care state");
            Check(game.AdvanceWellbeing(clockNow), "first run starts needs clock without instant decay");
            needs.Happiness = 86;
            Check(StoryGame.ChooseHomeReaction(needs, clockNow) == HomeReaction.Song, "happy and cared-for pet can sing");
            game.RecordHomeReaction(HomeReaction.Song, clockNow);
            Check(StoryGame.ChooseHomeReaction(needs, clockNow.AddMinutes(1)) == HomeReaction.None, "song has a cooldown");
            needs.Hunger = 88;
            Check(StoryGame.ChooseHomeReaction(needs, clockNow.AddMinutes(1)) == HomeReaction.HungryMeow, "severe hunger prompts a meow");
            game.RecordHomeReaction(HomeReaction.HungryMeow, clockNow.AddMinutes(1));
            Check(StoryGame.ChooseHomeReaction(needs, clockNow.AddMinutes(2)) == HomeReaction.None, "hunger meow does not loop");
            needs.Hunger = 25;
            needs.LastMeowAt = null;
            needs.LastAttentionAt = clockNow.AddMinutes(-25);
            Check(StoryGame.ChooseHomeReaction(needs, clockNow) == HomeReaction.LonelyMeow, "loneliness prompts a meow");
            game.RecordHomeAttention(clockNow);
            Check(StoryGame.ChooseHomeReaction(needs, clockNow) == HomeReaction.None, "attention resolves loneliness");
            needs.Happiness = 70;
            needs.LastMeowAt = null;
            needs.LastSongAt = null;
            game.AdvanceWellbeing(clockNow.AddMinutes(15));
            Check(needs.Hunger > 25, "low-frequency needs update retains fractional decay");
            needs.UpdatedAt = DateTimeOffset.UtcNow;
            needs.LastAttentionAt = DateTimeOffset.UtcNow;
            var wellbeing = Field<StoryGame>(w, "_game").Data.Wellbeing;
            Check(Field<UniformGrid>(w, "HomeWellbeingPanel").Visibility == Visibility.Visible, "home shows three care meters");
            Render(w, Path.Combine(root, "home-wide.png"), 1200, 800);
            Render(w, Path.Combine(root, "home-small.png"), 900, 650);
            for (int spot = 0; spot < 3; spot++)
            {
                Call(w, "ApproachPersonalHome", spot);
                Check(!Field<SceneDialogue>(w, "_dialogue").IsOpen, "walk before dialogue " + spot);
                Arrive(w);
                Check(Field<SceneDialogue>(w, "_dialogue").IsOpen, "arrival opens in-scene dialogue " + spot);
                if (spot == 1) Render(w, Path.Combine(root, "desk.png"), 1200, 800);
                CloseDialogue(w);
            }
            var hungerBeforeFeeding = Field<StoryGame>(w, "_game").Data.Wellbeing.Hunger;
            Call(w, "HomeSceneCare", true);
            Check(Field<StoryGame>(w, "_game").Data.Wellbeing.Hunger == Math.Max(0, hungerBeforeFeeding - 24), "feeding lowers hunger");
            Check(Field<FrameworkElement>(w, "SceneSpeech").Visibility == Visibility.Visible, "feeding shows a short bubble");
            CloseDialogue(w);
            Call(w, "HomeSceneCare", false);
            Check(Field<FrameworkElement>(w, "SceneSpeech").Visibility == Visibility.Visible, "petting shows a purr bubble");
            foreach (var (action, pose) in new[] {
                (HomeCareAction.Play, PetState.Playing),
                (HomeCareAction.Groom, PetState.Grooming),
                (HomeCareAction.Stretch, PetState.Stretching) })
            {
                var previous = Field<StoryGame>(w, "_game").Data.Wellbeing.Happiness;
                Call(w, "BeginPersonalCare", action);
                Check(Field<StoryGame>(w, "_game").Data.Wellbeing.Happiness == previous, action + " waits for interaction");
                Arrive(w);
                Check(Field<PetState>(w, "_pose") == pose, action + " plays matching sprite animation");
                Check(Field<StoryGame>(w, "_game").Data.Wellbeing.Happiness >= previous &&
                    (previous == 100 || Field<StoryGame>(w, "_game").Data.Wellbeing.Happiness > previous),
                    action + " improves happiness or keeps it capped");
                CloseDialogue(w);
            }
            Call(w, "BeginPersonalRoutine", HomeActivity.Bed, 540.0);
            var routine = Field<HomeRoutine>(w, "_routine");
            for (int i = 0; i < 20; i++) routine.Update(0.1, routine.Target, 0);
            Check((bool)Call(w, "PetPersonalBed")!, "bed accepts petting during rest");
            for (int i = 0; i < 270; i++) routine.Update(0.1, routine.Target, 0);
            Call(w, "TickHome");
            Check(Field<StoryGame>(w, "_game").Data.Habits.Counts[1] == 1, "bedtime habit persisted once");
            Check(Field<StoryGame>(w, "_game").Data.Wellbeing.Sleepiness < 25, "rest lowers sleepiness");
            Check(new StoryGame(path).Data.Wellbeing.Sleepiness == Field<StoryGame>(w, "_game").Data.Wellbeing.Sleepiness,
                "care state survives restart");
            Call(w, "OpenLibrary", 1); Call(w, "CloseLibrary");
            Check(Home(w), "collection returns to personal home");
            var settings = new AppData(); settings.Profile.Name = "绵绵"; settings.Settings.SkinId = PetSkinService.RagdollSkinId;
            new SettingsService().Save(settings.Settings, settings.Pet, settings.Profile, settings.Behavior);
            Call(w, "SyncPetName");
            var timeout = DateTime.UtcNow.AddSeconds(10);
            while (Field<bool>(w, "_syncingCompanion") && DateTime.UtcNow < timeout) {
                var frame = new DispatcherFrame();
                Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => frame.Continue = false));
                Dispatcher.PushFrame(frame); Thread.Sleep(10);
            }
            Check(Field<PetSkinDefinition>(w, "_skin").Id == PetSkinService.RagdollSkinId, "skin synchronizes from companion settings");
            Check(Field<TextBlock>(w, "SceneLocation").Text.Contains("绵绵"), "renamed companion updates home title");
            Render(w, Path.Combine(root, "home-synced.png"), 1200, 800);
            Call(w, "PerformPersonalReaction", HomeReaction.Song, DateTimeOffset.UtcNow);
            Check(Field<PetState>(w, "_pose") == PetState.Singing &&
                Field<TextBlock>(w, "SceneSpeechText").Text.Contains("♪"), "song starts pose and in-scene bubble");
            Check(Field<StoryGame>(w, "_game").Data.Wellbeing.LastSongAt is not null, "song cooldown persists");
            Call(w, "PerformPersonalReaction", HomeReaction.HungryMeow, DateTimeOffset.UtcNow);
            Check(Field<PetState>(w, "_pose") == PetState.SeekingAttention &&
                Field<TextBlock>(w, "SceneSpeechText").Text.Contains("饿"), "hungry meow prompts feeding");
            Call(w, "PerformPersonalReaction", HomeReaction.LonelyMeow, DateTimeOffset.UtcNow);
            Check(Field<TextBlock>(w, "SceneSpeechText").Text.Contains("想你"), "lonely meow prompts attention");
            w.Close(); w = null;

            var saved = new StorySave { Chapters = [1,0,0], Muted = true,
                Rain = new RainStorySave { Started = true, Step = 1, SceneVersion = 1, Wipes = 2, LetterStage = 1 } };
            File.WriteAllText(path, JsonSerializer.Serialize(saved));
            w = new StoryWindow(profile, PetSkinService.OrangeLonghairSkinId);
            Check(Field<int>(w, "_cozyStory") == 2, "unfinished rain resumes in rain scene");
            Check(Field<StoryGame>(w, "_game").Data.Rain.Wipes == 2, "partial wiping progress preserved");
            w.Close(); w = null;

            saved.Rain = new RainStorySave { Started = true, Step = 3, SceneVersion = 1, Wipes = 3, LetterStage = 2, SatTogether = true, Choice = RainChoice.Company };
            saved.Memories.Add(new(StoryGame.RainTitle, StoryGame.RainEnding(RainChoice.Company), StoryGame.RainGifts[2], DateTimeOffset.UtcNow));
            saved.Placements[0] = StoryGame.RainGifts[2];
            File.WriteAllText(path, JsonSerializer.Serialize(saved));
            w = new StoryWindow(profile, PetSkinService.OrangeLonghairSkinId);
            Check(Home(w), "completed rain opens home instead of replay");
            Check(Field<Canvas>(w, "SceneEffects").Children.Count == 1, "saved keepsake appears in room");
            var before = Field<StoryGame>(w, "_game").Data;
            var memoryCount = before.Memories.Count;
            var bond = before.Bond;
            var endingChoice = before.Rain.Choice;
            Call(w, "ApproachPersonalHome", 1); Arrive(w);
            Check(Field<SceneDialogue>(w, "_dialogue").Text.Length > 0, "desk recalls saved rain ending");
            CloseDialogue(w); Call(w, "StartCozy", 2); CloseDialogue(w); Call(w, "ExitCozy");
            Check(Home(w), "rain revisit returns home");
            var after = Field<StoryGame>(w, "_game").Data;
            Check(after.Memories.Count == memoryCount && after.Bond == bond && after.Rain.Choice == endingChoice,
                "revisit does not rewrite choices or duplicate rewards");
            w.Close(); w = null;
            Console.WriteLine($"PERSONAL_HOME_OK {checks}; previews={root}; isolated save, no foreground window");
        }
        catch(Exception e) { Console.Error.WriteLine(e); Environment.ExitCode = 1; }
        finally { w?.Close(); app.Shutdown(); }
    }
}
