using System.IO;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using XiaoQiangPet;
using XiaoQiangPet.Models;
using XiaoQiangPet.Services;

internal static class Program
{
    private static int _count;
    static void Check(bool value, string name) { if (!value) throw new Exception(name); Console.WriteLine("PASS " + name); _count++; }
    [STAThread]
    static void Main()
    {
        var root = Path.Combine(Path.GetTempPath(), "XiaoQiangAgent05-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root); Environment.SetEnvironmentVariable("XIAOQIANG_DATA_DIR", root);
        try
        {
            StoryTests(root);
            ImageTests(root).GetAwaiter().GetResult();
            ModelTests(root).GetAwaiter().GetResult();
            ToolTests().GetAwaiter().GetResult();
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            GalleryTests();
            var auxiliary = AuxiliaryWindowPolicy.Configure(new Window { Topmost = true });
            Check(!auxiliary.Topmost && auxiliary.Owner is null, "auxiliary window policy removes topmost and desktop-pet ownership");
            auxiliary.Close();
            var profile = new PetProfile { Name = "测试小强", OnboardingCompleted = true };
            Render(new AgentCenterWindow(new CredentialService(), profile, PetSkinService.DefaultSkinId, () => { }), 1040, 740, "agent-v05-wide.png");
            Render(new AgentCenterWindow(new CredentialService(), profile, PetSkinService.DefaultSkinId, () => { }), 780, 580, "agent-v05-small.png");
            var imageWindow = new AgentCenterWindow(new CredentialService(), profile, PetSkinService.DefaultSkinId, () => { });
            ((System.Windows.Controls.TabControl)imageWindow.FindName("Tabs")).SelectedIndex = 1;
            Render(imageWindow, 780, 580, "agent-v05-image-small.png");
            app.Shutdown();
            Console.WriteLine($"AGENT_V05_SMOKE_OK {_count}; no real API calls, no foreground windows, isolated temporary save.");
        }
        finally { Directory.Delete(root, true); }
    }

    static void StoryTests(string root)
    {
        var service = new StoryAgentService(root);
        var initial = service.Observe();
        Check(initial.Actions.Any(a => a.Id == "care") && initial.Care == 0, "fresh game exposes only registered current actions");
        var cared = service.Execute("care", initial.Revision);
        Check(cared.Succeeded && cared.Snapshot.Care == 1 && cared.Snapshot.Revision != initial.Revision, "action updates and verifies persisted state");
        var stale = service.Execute("care", initial.Revision);
        Check(!stale.Succeeded && stale.Summary.Contains("变化"), "stale revision cannot overwrite newer game state");
        var unknown = service.Execute("invented", cared.Snapshot.Revision);
        Check(!unknown.Succeeded, "unregistered action rejected");
        Check(new StoryAgentService(root).Observe().Care == 1, "game state survives service restart");
        Check(service.ReadLogs().Count >= 1 && service.ReadLogs().Last().Succeeded, "verified action log persisted");
        var ownerInvocations = 0;
        var activeGame = new StoryGame(Path.Combine(root, "secret-life-v1.json"));
        using (StoryAgentService.RegisterActive(activeGame, () => { }, work => { ownerInvocations++; return work(); }, work => { ownerInvocations++; return work(); }))
        {
            var active = service.Observe();
            if (active.Actions.Any(a => a.Id == "care")) service.Execute("care", active.Revision);
        }
        Check(ownerInvocations >= 1, "active game observation and execution use owner dispatcher bridge");

        var completedRoot = Path.Combine(root, "completed"); Directory.CreateDirectory(completedRoot);
        var completedPath = Path.Combine(completedRoot, "secret-life-v1.json");
        var completedSave = new StorySave { Chapters = [3, 3, 3], Care = 3, Rain = new RainStorySave { Started = true, Step = 3, Wipes = 3, LetterStage = 2, SatTogether = true, Choice = RainChoice.Company }, BellSearch = new BellSearchSave { Started = true, Found = true, Completed = true }, Memories = [new StoryMemory(StoryGame.RainTitle, "测试回忆", StoryGame.RainGifts[2], DateTimeOffset.UtcNow), new StoryMemory(StoryGame.BellMemoryTitle, "测试铃铛", StoryGame.Gifts[9], DateTimeOffset.UtcNow)] };
        File.WriteAllText(completedPath, JsonSerializer.Serialize(completedSave));
        var completedService = new StoryAgentService(completedRoot);
        var completed = completedService.Observe();
        Check(completed.ClassicCompleted == 9 && completed.Objective.Contains("主要故事已完成") && completed.Scene == "游戏窗口未打开", "completed save reports completion instead of a fabricated next activity");
        var ui = new StoryAgentUiState("小窝", "正在浏览小窝", "第一章已完成", "可以重温", true, 0);
        var completedGame = new StoryGame(completedPath);
        using (StoryAgentService.RegisterActive(completedGame, () => { }, work => work(), work => work(), () => ui,
                   action => { if (action != "ui:replay-rain") return false; ui = ui with { Scene = "雨夜小窝 · 重温", Revision = ui.Revision + 1 }; return true; }))
        {
            var live = completedService.Observe();
            Check(live.GameWindowOpen && live.Scene == "小窝" && live.Actions.Any(a => a.Id == "ui:replay-rain"), "live scene bridge exposes post-game controls");
            var replay = completedService.Execute("ui:replay-rain", live.Revision);
            Check(replay.Succeeded && replay.Snapshot.Scene.Contains("雨夜") && replay.Snapshot.Revision != live.Revision, "post-game control executes through verified UI bridge");
        }

        var storyPath = Path.Combine(root, "secret-life-v1.json");
        var save = new StoryGame(storyPath).Data; save.Chapters[0] = 1; save.Care = 1;
        File.WriteAllText(storyPath, JsonSerializer.Serialize(save));
        var rainReady = service.Observe();
        Check(rainReady.Actions.Any(a => a.Id == "rain:start"), "rain story availability derived from real save");
        var started = service.Execute("rain:start", rainReady.Revision);
        Check(started.Succeeded && started.Snapshot.Actions.Any(a => a.Id == "rain:continue"), "rain start exposes next valid story action");
        var continued = service.Execute("rain:continue", started.Snapshot.Revision);
        Check(continued.Succeeded && continued.Snapshot.Actions.Any(a => a.Id == "rain:care"), "rain introduction exposes atomic interactions");
        var current = continued.Snapshot;
        for (var i = 0; i < 3; i++) { var result = service.Execute("rain:care", current.Revision); Check(result.Succeeded, "rain wipe persists " + (i + 1)); current = result.Snapshot; }
        for (var i = 0; i < 2; i++) { var result = service.Execute("rain:letter", current.Revision); Check(result.Succeeded, "rain letter persists " + (i + 1)); current = result.Snapshot; }
        current = service.Execute("rain:company", current.Revision).Snapshot;
        Check(current.Actions.Any(a => a.Id == "rain:finish"), "objective refreshes after all interactions");
        var finished = service.Execute("rain:finish", current.Revision);
        Check(finished.Succeeded && finished.Snapshot.Memories == 1, "story ending verified from new save state");
        Check(StoryAgentService.ExplicitlyAuthorizes("帮我翻看雨夜的纸条", new("rain:letter", "翻看纸条", "")), "explicit game phrase authorizes matching action");
        Check(!StoryAgentService.ExplicitlyAuthorizes("帮我完成游戏", new("rain:letter", "翻看纸条", "")), "vague completion request does not authorize a concrete action");
        var brokenRoot = Path.Combine(root, "broken-save"); Directory.CreateDirectory(brokenRoot);
        var brokenPath = Path.Combine(brokenRoot, "secret-life-v1.json"); File.WriteAllText(brokenPath, "broken");
        try { new StoryAgentService(brokenRoot).Observe(); throw new Exception("corrupt story save accepted"); }
        catch (InvalidDataException) { Check(File.ReadAllText(brokenPath) == "broken", "corrupt story save preserved and agent stopped"); }
    }

    static void GalleryTests()
    {
        var gallery = new PetGalleryService();
        Check(gallery.ForSkin(PetSkinService.DefaultSkinId).Count == 3 && gallery.ForSkin("blue-white-female").Count == 3, "built-in gallery contains three offline photos per skin");
        Check(gallery.TryMatchRequest("给我看看雨夜照片", "blue-white-female", out var rain) && rain!.Id == "bluewhite-rain", "natural-language photo request matches current skin and scene");
        Check(gallery.TryMatchRequest("发一张游戏合照", PetSkinService.DefaultSkinId, out var group) && group!.Id == "xiaoqiang-rooftop", "group-photo request resolves without an image API");
        Check(!gallery.TryMatchRequest("今天天气怎么样", PetSkinService.DefaultSkinId, out _), "unrelated chat is not intercepted as a photo request");
    }

    static async Task ImageTests(string root)
    {
        var png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII=");
        var handler = new ImageHandler(JsonSerializer.Serialize(new { data = new[] { new { b64_json = Convert.ToBase64String(png) } } }));
        var service = new ImageCreationService(new HttpClient(handler), root);
        var output = Path.Combine(root, "album");
        var settings = new ImageProviderSettings { Endpoint = "https://images.example.test/v1/images/generations", Model = "test-image", OutputDirectory = output };
        service.SaveSettings(settings);
        Check(service.LoadSettings().Model == "test-image", "image provider settings persist without API key");
        var result = await service.GenerateAsync("secret-test-key", settings, "在窗边晒太阳的温柔照片", "小强", "灰蓝英短，金色眼睛", CancellationToken.None);
        Check(File.Exists(result.Path) && File.ReadAllBytes(result.Path).SequenceEqual(png), "base64 image saved with create-new path");
        using (var metadata = JsonDocument.Parse(File.ReadAllText(result.Path + ".json")))
            Check(metadata.RootElement.GetProperty("Model").GetString() == "test-image" && metadata.RootElement.GetProperty("Prompt").GetString()!.Contains("窗边"), "image sidecar records prompt, model and creation time");
        using var requestJson = JsonDocument.Parse(handler.RequestBody!);
        Check(handler.Authorization == "Bearer secret-test-key" && requestJson.RootElement.GetProperty("prompt").GetString()!.Contains("灰蓝英短"), "image request carries credential header and fixed character identity");
        Check(!File.ReadAllText(Path.Combine(root, "image-provider.json")).Contains("secret-test-key"), "image API key never written to provider settings");
        try { await service.GenerateAsync("key", settings, "", "小强", "灰蓝英短", CancellationToken.None); throw new Exception("empty prompt accepted"); }
        catch (InvalidDataException) { Check(true, "empty image prompt rejected before request"); }
        var urlOnly = new ImageCreationService(new HttpClient(new ImageHandler("{\"data\":[{\"url\":\"https://private.invalid/image.png\"}]}")), root);
        try { await urlOnly.GenerateAsync("key", settings, "测试", "小强", "灰蓝英短", CancellationToken.None); throw new Exception("url-only response accepted"); }
        catch (InvalidDataException ex) { Check(ex.Message.Contains("b64_json"), "URL-only image response not downloaded implicitly"); }
    }

    static async Task ModelTests(string root)
    {
        var snapshot = new StoryAgentService(root).Observe();
        var action = snapshot.Actions.First();
        var body = JsonSerializer.Serialize(new { choices = new[] { new { finish_reason = "stop", message = new { content = JsonSerializer.Serialize(new[] { new { actionId = action.Id, reason = "当前状态允许" } }) } } } });
        var service = new DeepSeekService(new HttpClient(new ImageHandler(body)));
        var plan = await service.SuggestStoryPlanAsync("key", snapshot, CancellationToken.None);
        Check(plan.Length == 1 && plan[0].ActionId == action.Id, "AI game plan accepts only current action IDs with simulated API");
        var bad = JsonSerializer.Serialize(new { choices = new[] { new { finish_reason = "stop", message = new { content = "[{\"actionId\":\"fake\",\"reason\":\"猜的\"}]" } } } });
        try { await new DeepSeekService(new HttpClient(new ImageHandler(bad))).SuggestStoryPlanAsync("key", snapshot, CancellationToken.None); throw new Exception("fabricated action accepted"); }
        catch (InvalidDataException) { Check(true, "AI fabricated game action rejected"); }
    }

    static async Task ToolTests()
    {
        using var resources = new ChatResourceService();
        var tools = new PetAgentToolService(resources, []);
        var inspect = await tools.ExecuteAsync("inspect_story_game", "{}", "秘密生活现在是什么状态", null, CancellationToken.None);
        Check(inspect.Succeeded && inspect.Verified && inspect.Output.Contains("revision"), "chat tool reads verified game snapshot");
        var snapshot = new StoryAgentService().Observe();
        var action = snapshot.Actions.FirstOrDefault(a => StoryAgentService.ExplicitlyAuthorizes("帮我照顾小强增加勇气", a));
        if (action is not null)
        {
            var args = JsonSerializer.Serialize(new { action_id = action.Id, expected_revision = snapshot.Revision });
            var execute = await tools.ExecuteAsync("execute_story_action", args, "帮我照顾小强增加勇气", null, CancellationToken.None);
            Check(execute.Verified, "chat action returns verified game result");
        }
        var denied = await tools.ExecuteAsync("execute_story_action", "{\"action_id\":\"invented\",\"expected_revision\":\"x\"}", "完成游戏", null, CancellationToken.None);
        Check(!denied.Succeeded, "chat cannot invoke unregistered game action");
    }

    static void Render(Window window, int width, int height, string filename)
    {
        var content = (FrameworkElement)window.Content;
        content.Measure(new Size(width, height)); content.Arrange(new Rect(0, 0, width, height)); content.UpdateLayout();
        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32); bitmap.Render(content);
        var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var output = File.Create(Path.Combine(Environment.CurrentDirectory, filename)); encoder.Save(output);
        Check(content.ActualWidth > width - 50 && content.ActualHeight > height - 50, "agent center renders " + width);
        window.Close();
    }

    sealed class ImageHandler(string responseBody) : HttpMessageHandler
    {
        public string? Authorization { get; private set; }
        public string? RequestBody { get; private set; }
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Authorization = request.Headers.Authorization?.ToString();
            RequestBody = request.Content is null ? null : await request.Content.ReadAsStringAsync(token);
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(responseBody) };
        }
    }
}
