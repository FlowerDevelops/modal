using System.Text.Json;
using Modal.Core.Modules;

namespace Modal.Smoke;

/// <summary>
/// The modules that come with Modal (src/Modal/ModuleCatalog), their real files in the real sandbox: what each is for,
/// its page and buttons, and that each keeps working with any one of its permissions switched off.
/// </summary>
internal static class CatalogSmoke
{
    private sealed class Bridge(string temp) : IModuleBridge
    {
        public readonly List<string> Logs = new();
        public readonly List<string> Notes = new();
        public readonly List<(int Id, ModulePopup Popup)> Popups = new();
        public readonly List<(int Id, string Url)> Requests = new();
        public readonly Dictionary<string, string> Games = new();
        public readonly List<(int Id, string Name, string Args)> Actions = new();
        public string? PageJson, SettingsJson, ResultsJson, Failure, CardTitle, CardText;

        public ModuleNode? Page => PageJson is null ? null : ModuleNode.Parse(PageJson);
        public ModuleNode? SettingsTab => SettingsJson is null ? null : ModuleNode.Parse(SettingsJson);
        public void SettingsPage(string json) => SettingsJson = json;
        public void Action(int id, string name, string argsJson) => Actions.Add((id, name, argsJson));
        public string Dir(string id) => Path.Combine(temp, "instances", id, "minecraft");

        public void Log(string line) => Logs.Add(line);
        public void Notify(string title, string message) => Notes.Add(title + "|" + message);
        public void Card(string title, string text, string icon) => (CardTitle, CardText) = (title, text);
        public void Popup(int id, string json) => Popups.Add((id, ModulePopup.Parse(json)));
        void IModuleBridge.Page(string json) => PageJson = json;
        public void Results(int token, string json) => ResultsJson = json;
        public void ResultsFailed(int token, string message) => Failure = message;
        public void Http(int id, string method, string url, string headersJson, string? body) => Requests.Add((id, url));
        public string Instances() => JsonSerializer.Serialize(Games.Select(g => new { id = g.Key, name = g.Value, version = "1.21.1", loader = "Fabric", mods = Array.Empty<string>() }));
        public string ReadFile(string instance, string path) => ModuleFiles.Read(Dir(instance), path);
        public void WriteFile(string instance, string path, string text) => ModuleFiles.Write(Dir(instance), path, text);
        public string ListFiles(string instance, string folder) => JsonSerializer.Serialize(ModuleFiles.List(Dir(instance), folder));
    }

    private static object Game(string instance, double minutes, bool crashed = false, string version = "1.21.1", string loader = "Fabric") =>
        new { instance, version, loader, minutes, crashed };

    private static IEnumerable<ModuleNode> All(ModuleNode node) => new[] { node }.Concat(node.Children.SelectMany(All));

    private static int FnOf(ModuleNode page, string buttonText) => All(page).First(n => n.Type is "button" or "tab" && n.Text == buttonText).OnPress!.Value;

    private static bool Runs(Action run)
    {
        try
        {
            run();
            return true;
        }
        catch (ModuleException ex)
        {
            Console.WriteLine("      stopped: " + ex.Message);
            return false;
        }
    }

    public static void Run(string temp, Action<bool, string> check)
    {
        var dir = AppContext.BaseDirectory;
        while (dir is not null && !Directory.Exists(Path.Combine(dir, "src", "Modal", "ModuleCatalog"))) dir = Path.GetDirectoryName(dir);
        if (dir is null)
        {
            check(false, "the catalog folder is found");
            return;
        }
        var catalog = Path.Combine(dir, "src", "Modal", "ModuleCatalog");
        var listed = JsonDocument.Parse(File.ReadAllText(Path.Combine(catalog, "catalog.json"))).RootElement.EnumerateArray().Select(e => e.GetProperty("folder").GetString()!).ToList();
        ModuleSource Source(string folder) => ModuleStore.ReadFolder(Path.Combine(catalog, folder)) with { DevFolder = null };
        var counter = 0;
        ModuleStorage NewStorage() => new(Path.Combine(temp, $"catalog-{++counter}.json"));
        var withOptions = (ModuleSource source, Bridge bridge, ModuleStorage? storage, Dictionary<string, string> options, IReadOnlyCollection<string>? granted) =>
        {
            var box = new ModuleSandbox(source, bridge, storage, options, granted);
            box.Start();
            return box;
        };

        Console.WriteLine("the catalog:");
        check(listed.Count == 5, $"five modules are listed ({string.Join(", ", listed)})");
        foreach (var folder in listed)
        {
            var source = Source(folder);
            check(source.Manifest.IsSupported && source.Manifest.Api == ModuleManifest.ApiVersion, $"{source.Manifest.Name} {source.Manifest.Version} reads, for this Modal");
            foreach (var off in source.Manifest.Permissions.Select(p => (string?)p).Prepend(null))
            {
                var bridge = new Bridge(temp);
                bridge.Games["a"] = "Survival";
                Directory.CreateDirectory(bridge.Dir("a"));
                var granted = source.Manifest.Permissions.Where(p => p != off).ToList();
                var ok = Runs(() =>
                {
                    var box = withOptions(source, bridge, NewStorage(), new Dictionary<string, string>(), granted);
                    box.Raise("gameStarted", new { instance = "Survival", version = "1.21.1", loader = "Fabric" });
                    box.Raise("gameStopped", Game("Survival", 200));
                    box.Raise("gameStopped", Game("Survival", 1, crashed: true));
                    box.Raise("gameStopped", Game("Survival", 1, crashed: true));
                    box.Search("x", 1);
                    box.RenderPage();
                    box.RenderSettings();
                    foreach (var (id, url) in bridge.Requests.ToList()) box.CompleteHttp(id, false, "no internet here");
                    foreach (var (id, _, _) in bridge.Actions.ToList()) box.CompleteAction(id, false, "not here");
                    box.Dispose();
                });
                check(ok && !bridge.Logs.Any(l => l.StartsWith("Error")), off is null
                    ? $"{source.Manifest.Name} runs with everything allowed"
                    : $"{source.Manifest.Name} keeps working with \"{off}\" off");
            }
        }

        Milestones(Source("milestones"), new Bridge(temp), NewStorage, check);
        Manager(Source("playtime-manager"), temp, NewStorage, check);
        Crashes(Source("crash-diary"), temp, NewStorage, check);
        Keeper(Source("options-keeper"), temp, NewStorage, check);
        PatchNotes(Source("patch-notes"), temp, NewStorage, check);
    }

    private static void Milestones(ModuleSource source, Bridge bridge, Func<ModuleStorage> newStorage, Action<bool, string> check)
    {
        Console.WriteLine("milestones:");
        var storage = newStorage();
        // Someone who had version 1: its state goes on working
        storage.Set("state", """{"sessions":3,"minutes":70,"longest":40,"instances":["Old"],"loaders":["Fabric"],"versions":["1.21.1"],"lastDay":"2020-01-01","streak":1,"flags":{},"unlocked":{"first":"2020-01-01","hour":"2020-01-01"}}""");
        ModuleSandbox Start(Bridge b, Dictionary<string, string>? options = null)
        {
            var box = new ModuleSandbox(source, b, storage, options ?? new Dictionary<string, string>());
            box.Start();
            return box;
        }
        var box = Start(bridge);
        check(bridge.CardTitle == "2 of 41 milestones", $"what version 1 reached is kept ({bridge.CardTitle})");
        var page = bridge.Page!;
        check(All(page).Any(n => n.Text == "Start over"), "its whole page fits within the parts a page may have");
        check(All(page).Count(n => n.Title == "Secret") == 6, $"secret ones stay hidden ({All(page).Count(n => n.Title == "Secret")})");

        box.Raise("gameStopped", new { instance = "A", version = "1.21.1", loader = "Fabric", minutes = 42.0, crashed = false, test = true });
        check(bridge.Logs.Last().Contains("would count") && bridge.CardTitle == "2 of 41 milestones", "a test event from developer mode counts for nothing");

        box.Raise("gameStopped", Game("Old Times", 12, version: "1.8.9", loader: "Vanilla", crashed: true));
        box.Raise("gameStopped", Game("Create", 35, version: "1.20.1", loader: "Forge"));
        box.Raise("gameStopped", Game("Preview", 5, version: "24w14a", loader: "Vanilla"));
        box.Raise("gameStopped", Game("Quilted", 400, version: "1.19.2", loader: "Quilt"));
        bool Told(string name) => bridge.Notes.Any(n => n.Contains(name));
        check(Told("Explorer") && Told("Loader hopper") && Told("Time traveller"), "three instances, three loaders, five versions: each reached");
        check(Told("Old school") && Told("Bleeding edge"), "1.8.9 and a snapshot reached their milestones");
        check(Told("Back on your feet") && Told("Marathon") && Told("Ultramarathon"), "after a crash, and a 6 h 40 min game, reached theirs");
        check(bridge.Popups.Any(p => p.Popup.Title == "Ultramarathon"), "a big one pops up to celebrate");
        check(bridge.Actions.Any(a => a.Name == "sidebar.line"), "the next milestone goes in the sidebar");

        var closest = All(bridge.Page!).First(n => n.Type == "item" && n.OnPress is not null && n.Title == "A whole day");
        box.Press("page", closest.OnPress!.Value);
        check(bridge.CardText?.StartsWith("Next: A whole day") == true && All(bridge.Page!).Any(n => n.Type == "section" && n.Title == "Your goal: A whole day"), $"pressing one pins it, here and on Home ({bridge.CardText})");
        box.Press("page", FnOf(bridge.Page!, "Reached"));
        check(!All(bridge.Page!).Any(n => n.Title == "Veteran"), "the filter leaves out what isn't reached yet");
        box.Dispose();

        var quiet = new Bridge(bridge.Dir("x"));
        var again = Start(quiet, new() { ["notifications"] = "Nothing", ["celebrate"] = "false", ["secrets"] = "true", ["card"] = "My rank and time", ["minimum"] = "5 minutes or more" });
        check(quiet.CardTitle?.Contains("played") == true, $"the card can show rank and time ({quiet.CardTitle})");
        check(All(quiet.Page!).Any(n => n.Title == "Crash test dummy"), "the option shows the secret ones");
        var before = quiet.Logs.Count;
        again.Raise("gameStopped", Game("B", 2));
        check(quiet.Logs.Last().Contains("too short"), "a game under the minimum doesn't count");
        again.Raise("gameStopped", Game("C", 1600));
        check(quiet.Notes.Count == 0 && quiet.Popups.Count == 0, "with notifications and pop-ups off, nothing interrupts");
        for (var i = 0; i < 300; i++) again.Raise("gameStopped", Game("An instance with quite a long name for what it is, number " + i, 6, version: "1.20." + i));
        check(storage.UsedBytes < ModuleStorage.MaxBytes, $"300 instances still fit in its storage ({storage.UsedBytes} bytes)");

        again.Press("page", FnOf(quiet.Page!, "Start over"));
        var ask = quiet.Popups.Last();
        again.Press("popup:" + ask.Id, ask.Popup.Buttons.Last().OnPress!.Value);
        check(quiet.Page is { } cleared && All(cleared).Any(n => n.Subtitle == "0 of 41 milestones reached."), "starting over forgets it, after asking");
        again.Dispose();
    }

    private static void Manager(ModuleSource source, string temp, Func<ModuleStorage> newStorage, Action<bool, string> check)
    {
        Console.WriteLine("playtime manager:");
        check(source.Manifest.Id == "app.modal.playtime-budget" && source.Manifest.Name == "Playtime Manager", "renamed, keeping its id, so what it counted stays");
        var old = newStorage();
        old.Set("state", """{"days":{},"extra":{},"warned":{},"over":{}}""");
        var carried = new Bridge(temp);
        var upgraded = new ModuleSandbox(source, carried, old, new Dictionary<string, string>());
        upgraded.Start();
        check(carried.CardTitle == "0 min of 10 h", $"what Playtime Budget stored still reads ({carried.CardTitle})");
        upgraded.Dispose();

        var bridge = new Bridge(temp);
        var storage = newStorage();
        storage.Set("state", """{"prefs":{"limit":"1 hour","warnAt":"50% used"}}""");
        var box = new ModuleSandbox(source, bridge, storage, new Dictionary<string, string>());
        box.Start();
        check(bridge.Actions.Any(a => a.Name == "sidebar.line" && a.Args.Contains("1 h left")), $"the sidebar shows what's left ({bridge.Actions.LastOrDefault().Args})");
        check(bridge.SettingsTab is { } tab && All(tab).Any(n => n.Type == "select" && n.Title == "Budget" && n.Choice == "1 hour"), "its budget is set in its tab in Settings");
        check(bridge.Page is { } first && All(first).Any(n => n.Type == "hero") && All(first).Count(n => n.Type == "tab") == 3, "its page opens on a summary, with tabs");
        check(bridge.CardTitle == "0 min of 1 h", $"the card starts at nothing ({bridge.CardTitle})");
        box.Raise("gameStopped", Game("A", 35));
        check(bridge.Notes.Single().StartsWith("58% of your budget used"), $"past 50% it warns once ({bridge.Notes.Single()})");
        box.Raise("gameStopped", Game("A", 40));
        check(bridge.CardText == "15 min over this week" && bridge.Popups.Single().Popup.Title.Contains("budget"), $"going over pops up, and the card says by how much ({bridge.CardText})");
        box.Raise("gameStopped", Game("A", 5));
        check(bridge.Popups.Count == 1, "it pops up once, not after every game");
        box.Raise("gameStarted", new { instance = "A", version = "1", loader = "Fabric" });
        check(bridge.Notes.Last().StartsWith("You're over budget"), "starting a game while over gets a reminder");
        box.Press("page", FnOf(bridge.Page!, "Add an hour"));
        check(bridge.CardTitle == "1 h 20 min of 2 h" && bridge.CardText == "40 min left this week", $"adding an hour counts ({bridge.CardTitle}, {bridge.CardText})");
        box.Press("page", FnOf(bridge.Page!, "Instances"));
        check(All(bridge.Page!).Any(n => n.Type == "item" && n.Title == "A" && n.Aside == "1 h 20 min"), "each instance's time is on its own tab");
        box.Press("page", FnOf(bridge.Page!, "History"));
        check(All(bridge.Page!).Any(n => n.Type == "chart"), "and the weeks before on another");
        var setting = All(bridge.SettingsTab!).First(n => n.Type == "select" && n.Title == "Budget");
        box.Press("settings", setting.OnPress!.Value, "\"3 hours\"");
        check(bridge.CardTitle == "1 h 20 min of 4 h", $"changing it in Settings counts straight away, and is kept ({bridge.CardTitle})");
        var limit = All(bridge.SettingsTab!).First(n => n.Type == "select" && n.Title == "A");
        box.Press("settings", limit.OnPress!.Value, "\"1 hour\"");
        var notes = bridge.Notes.Count;
        box.Raise("gameStopped", Game("A", 1));
        check(bridge.Notes.Skip(notes).Any(n => n.StartsWith("A reached its limit")), "a limit for one instance says so when it's passed");
        box.Dispose();

        ModuleStorage Seeded(string json)
        {
            var seeded = newStorage();
            seeded.Set("state", json);
            return seeded;
        }
        var daily = new Bridge(temp);
        var perDay = new ModuleSandbox(source, daily, Seeded("""{"prefs":{"period":"Each day","limit":"2 hours"}}"""), new Dictionary<string, string>());
        perDay.Start();
        perDay.Raise("gameStopped", Game("A", 30));
        check(daily.CardText == "1 h 30 min left this day", $"it can work by the day ({daily.CardText})");
        perDay.Dispose();
    }

    private static void Crashes(ModuleSource source, string temp, Func<ModuleStorage> newStorage, Action<bool, string> check)
    {
        Console.WriteLine("crash diary:");
        var bridge = new Bridge(temp);
        var box = new ModuleSandbox(source, bridge, newStorage(), new Dictionary<string, string>());
        box.Start();
        check(bridge.CardTitle is null or "", "no crashes, no card (as it starts)");
        box.Raise("gameStopped", Game("Stable", 90));
        box.Raise("gameStopped", Game("Shaky", 1, crashed: true));
        check(bridge.Popups.Count == 0 && bridge.CardTitle == "1 crash this week", "one crash: on the card, no alert yet");
        box.Raise("gameStopped", Game("Shaky", 1, crashed: true));
        var alert = bridge.Popups.Single().Popup;
        check(alert.Title == "Shaky has crashed 2 times in a row" && alert.Text.Contains("right as it starts"), $"two in a row at start-up: an alert that says what that means");
        box.Raise("gameStopped", Game("Shaky", 1, crashed: true));
        check(bridge.Popups.Count == 1, "the very next crash doesn't alert again");
        for (var i = 0; i < 5; i++) box.Raise("gameStopped", Game("Shaky", 30));
        check(bridge.Notes.Single().StartsWith("Shaky looks stable again"), "five good games: it says so");
        var page = bridge.Page!;
        check(All(page).Any(n => n.Title == "Shaky" && n.Text.StartsWith("3 of 8 games crashed")), "its page has each instance's record");
        check(All(page).Count(n => n.Type == "item" && n.Text == "After 1 min.") == 3, "and each crash");
        box.Dispose();

        // What the report says, updating and deleting, each through Modal
        var reading = new Bridge(temp);
        reading.Games["i1"] = "Modded";
        var diary = new ModuleSandbox(source, reading, newStorage(), new Dictionary<string, string>());
        diary.Start();
        void Answer(string name, object answer)
        {
            var (id, _, _) = reading.Actions.Last(a => a.Name == name);
            diary.CompleteAction(id, true, JsonSerializer.Serialize(answer));
        }
        diary.Raise("gameStopped", Game("Modded", 1, crashed: true));
        check(reading.Actions.Any(a => a.Name == "logs.list" && a.Args.Contains("i1")), "after a crash it looks for the report");
        Answer("logs.list", new[] { new { name = "logs/latest.log", size = 1, modified = DateTime.UtcNow.ToString("o") }, new { name = "crash-reports/crash-1.txt", size = 1, modified = DateTime.UtcNow.ToString("o") } });
        check(reading.Actions.Any(a => a.Name == "logs.read" && a.Args.Contains("crash-reports/crash-1.txt")), "it reads the newest crash report");
        Answer("logs.read", new { name = "crash-reports/crash-1.txt", text = "---- Minecraft Crash Report ----\nTime: now\nDescription: Mod loading error\n\njava.lang.NoSuchMethodError: thing\nSuspected Mods: Sodium (sodium)\n" });
        var told = All(reading.Page!).First(n => n.Type == "item" && n.Text.Contains("It points to Sodium"));
        check(told.Text.Contains("Mod loading error") && told.Text.Contains("NoSuchMethodError"), $"its page says what the report says ({told.Text})");
        diary.Raise("gameStopped", Game("Modded", 1, crashed: true));
        check(reading.Actions.Any(a => a.Name == "sidebar.label" && a.Args.Contains("Crash Diary (2)")), "the sidebar counts this week's");
        diary.Press("page", FnOf(reading.Page!, "Update its mods"));
        Answer("instances.installed", new[] { new { project = "sodium", title = "Sodium", version = "1", source = "modrinth", type = "Mod" } });
        check(reading.Actions.Any(a => a.Name == "instances.updateMod" && a.Args.Contains("sodium")), "Update its mods updates what's installed, one by one");
        Answer("instances.updateMod", new { title = "Sodium", updated = true, version = "2" });
        check(reading.Notes.Last().StartsWith("Updated 1 mod in Modded"), $"and says what it did ({reading.Notes.Last()})");
        diary.Press("page", FnOf(reading.Page!, "Delete"));
        check(reading.Actions.Any(a => a.Name == "instances.delete"), "Delete asks Modal, whose window asks you");
        Answer("instances.delete", new { deleted = false });
        check(All(reading.Page!).Any(n => n.Title == "Modded"), "said no: it stays");
        Answer("servers.list", new[] { new { id = "s", name = "SMP", version = "1.21.1", port = 25565 } });
        Answer("servers.console", new[] { "[INFO] Done", "[Server thread/ERROR]: Can't keep up!" });
        check(All(reading.Page!).Any(n => n.Title == "SMP" && n.Aside == "1 error"), "server consoles' errors are counted");
        diary.Dispose();
    }

    private static void Keeper(ModuleSource source, string temp, Func<ModuleStorage> newStorage, Action<bool, string> check)
    {
        Console.WriteLine("options keeper (real files):");
        var bridge = new Bridge(Path.Combine(temp, "keeper"));
        bridge.Games["one"] = "First";
        bridge.Games["two"] = "Second";
        string Options(string id) => Path.Combine(bridge.Dir(id), "options.txt");
        Directory.CreateDirectory(bridge.Dir("one"));
        Directory.CreateDirectory(Path.Combine(bridge.Dir("one"), "config"));
        Directory.CreateDirectory(bridge.Dir("two"));
        File.WriteAllText(Options("one"), "fov:70\nmusic:0.5\n");
        File.WriteAllText(Path.Combine(bridge.Dir("one"), "config", "sodium-options.json"), "{\"q\":1}");
        File.WriteAllText(Options("two"), "fov:90\n");
        var box = new ModuleSandbox(source, bridge, newStorage(), new Dictionary<string, string> { ["keep"] = "3" });
        box.Start();

        box.Raise("gameStopped", Game("First", 10));
        var slot = Path.Combine(bridge.Dir("one"), "modal-snapshots", "slot-1");
        check(File.ReadAllText(Path.Combine(slot, "options.txt")) == "fov:70\nmusic:0.5\n" && File.Exists(Path.Combine(slot, "config--sodium-options.json")), "after a game it saves a copy, with the video mod's settings");
        box.Raise("gameStopped", Game("First", 10));
        check(!Directory.Exists(Path.Combine(bridge.Dir("one"), "modal-snapshots", "slot-2")), "nothing changed: no second copy");

        File.WriteAllText(Options("one"), "fov:110\nmusic:0.5\n");
        box.RenderPage();
        check(All(bridge.Page!).Any(n => n.Badges.Contains("1 difference from now")), "its page says how a copy differs from now");
        box.Press("page", FnOf(bridge.Page!, "Put it back"));
        var ask = bridge.Popups.Last();
        check(ask.Popup.Text.Contains("fov"), $"it asks first, naming what changes ({ask.Popup.Text})");
        check(File.ReadAllText(Options("one")).Contains("fov:110"), "asking changes nothing yet");
        box.Press("popup:" + ask.Id, ask.Popup.Buttons.Last().OnPress!.Value);
        check(File.ReadAllText(Options("one")) == "fov:70\nmusic:0.5\n", "put back: the file is as it was");
        check(File.ReadAllText(Path.Combine(bridge.Dir("one"), "modal-snapshots", "slot-2", "options.txt")).Contains("fov:110"), "and what was there is saved first, so it can be undone");

        box.Raise("gameStarted", new { instance = "First", version = "1.21.1", loader = "Fabric" });
        File.WriteAllText(Options("one"), "fov:30\n");
        box.RenderPage();
        box.Press("page", FnOf(bridge.Page!, "Put it back"));
        ask = bridge.Popups.Last();
        box.Press("popup:" + ask.Id, ask.Popup.Buttons.Last().OnPress!.Value);
        check(File.ReadAllText(Options("one")) == "fov:30\n" && bridge.Notes.Last().StartsWith("Close the game first"), "while its game is open it refuses (the game would write over it)");
        box.Raise("gameStopped", Game("First", 5));

        var picker = All(bridge.Page!).First(n => n.Type == "select" && n.Title == "Instance");
        box.Press("page", picker.OnPress!.Value, "\"Second\"");
        check(All(bridge.Page!).Any(n => n.Type == "hero" && n.Title == "Second"), "the picker chooses the instance");
        picker = All(bridge.Page!).First(n => n.Type == "select" && n.Title == "Instance");
        box.Press("page", picker.OnPress!.Value, "\"First\"");
        var window = All(bridge.Page!).First(n => n.Type == "select" && n.Title == "Size when it opens");
        box.Press("page", window.OnPress!.Value, "\"1920 × 1080\"");
        check(bridge.Actions.Any(a => a.Name == "instances.setWindowSize" && a.Args == "[\"one\",1920,1080]"), "it asks Modal for a game window size");
        var copyButton = All(bridge.Page!).First(n => n.Type == "item" && n.Title == "Second").Children.First(n => n.Text == "Copy here");
        box.Press("page", copyButton.OnPress!.Value);
        check(File.ReadAllText(Options("two")) == "fov:30\n" && File.ReadAllText(Path.Combine(bridge.Dir("two"), "modal-snapshots", "slot-1", "options.txt")) == "fov:90\n", "copying to another instance saves that one first");

        for (var i = 0; i < 6; i++)
        {
            File.WriteAllText(Options("one"), $"fov:{i}\n");
            box.Raise("gameStopped", Game("First", 5));
        }
        var slots = Directory.GetDirectories(Path.Combine(bridge.Dir("one"), "modal-snapshots")).Length;
        check(slots == 3, $"it keeps as many copies as asked ({slots} of 3)");
        check(File.ReadAllText(Path.Combine(bridge.Dir("one"), "modal-snapshots", "slot-1", "options.txt")).StartsWith("fov:") && bridge.Logs.All(l => !l.StartsWith("Error")), "with no errors along the way");
        box.Dispose();
    }

    private static void PatchNotes(ModuleSource source, string temp, Func<ModuleStorage> newStorage, Action<bool, string> check)
    {
        Console.WriteLine("patch notes:");
        static string Feed(params (string Version, string Type)[] entries) => JsonSerializer.Serialize(new
        {
            status = 200,
            text = JsonSerializer.Serialize(new { entries = entries.Select(e => new { title = "Minecraft " + e.Version, version = e.Version, type = e.Type, date = "2026-10-27T13:40:29.000Z", contentPath = $"javaPatchNotes/{e.Version}.json", image = new { url = "/v2/images/" + e.Version + ".jpg" } }) }),
        });
        var storage = newStorage();
        var bridge = new Bridge(temp);
        bridge.Games["a"] = "Survival";
        var box = new ModuleSandbox(source, bridge, storage, new Dictionary<string, string>());
        box.Start();
        check(bridge.Requests.Single().Url == "https://launchercontent.mojang.com/v2/javaPatchNotes.json", "it checks Mojang's feed as it starts");
        box.CompleteHttp(bridge.Requests[0].Id, false, "You haven't agreed to its sites yet");
        check(bridge.Logs.Last().Contains("Didn't check") && bridge.Notes.Count == 0, "not agreed yet: it waits, without complaining");

        box.Search("", 1);
        box.CompleteHttp(bridge.Requests[1].Id, true, Feed(("26.4-snapshot-6", "snapshot"), ("26.3", "release"), ("26.3-rc-1", "snapshot")));
        var results = ModuleResult.ParseList(bridge.ResultsJson!);
        check(results.Count == 3 && results[0].Image == "https://launchercontent.mojang.com/v2/images/26.4-snapshot-6.jpg" && results[1].Badges.Contains("Release"), "its tab lists versions, with pictures from Mojang's site");
        check(bridge.CardTitle == "Minecraft 26.3" && bridge.CardText!.Contains("26.4-snapshot-6"), $"Home shows the newest ({bridge.CardText})");
        check(bridge.Notes.Count == 0, "the first look tells you nothing: everything would be new");
        box.Search("rc", 2);
        check(ModuleResult.ParseList(bridge.ResultsJson!).Single().Title == "Minecraft 26.3-rc-1", "searching narrows it, without asking Mojang again");

        box.Search("", 3); // (what's on screen now: an older search's buttons are gone with it)
        results = ModuleResult.ParseList(bridge.ResultsJson!);
        box.Press("discover", results[1].Actions[0].OnPress!.Value);
        box.CompleteHttp(bridge.Requests[2].Id, true, JsonSerializer.Serialize(new { status = 200, text = JsonSerializer.Serialize(new { body = "<p>Stay &amp; build!</p><h1>New Features</h1><ul><li>Bricks</ul><h2>Snow <b>Bricks</b></h2><p>x" }) }));
        var popup = bridge.Popups.Single().Popup;
        check(popup.Title == "Minecraft 26.3" && popup.Text == "Stay & build!" && All(popup.Body!).Any(n => n.Title == "Snow Bricks"), $"reading one shows its opening and what's in it ({popup.Text})");

        check(All(popup.Body!).Any(n => n.Type == "notice" && n.Text.Contains("Survival")), "and which of your instances are behind it");
        box.Press("popup:" + bridge.Popups.Single().Id, popup.Buttons.First(b => b.Text == "Try it with a modpack").OnPress!.Value);
        check(bridge.Actions.Any(a => a.Name == "instances.addModpack" && a.Args.Contains("fabulously-optimized")), "it can ask Modal to add a modpack, which asks you");

        box.Raise("gameStopped", Game("A", 10));
        box.CompleteHttp(bridge.Requests[3].Id, true, Feed(("26.4", "release"), ("26.4-snapshot-6", "snapshot"), ("26.3", "release")));
        check(bridge.Actions.Last(a => a.Name == "sidebar.line").Args.Contains("Minecraft 26.4"), "a new release you haven't read goes in the sidebar");
        check(bridge.Notes.SingleOrDefault()?.StartsWith("Minecraft 26.4 is out") == true, $"a new release: it tells you ({bridge.Notes.SingleOrDefault()})");
        box.Raise("gameStopped", Game("A", 10));
        box.CompleteHttp(bridge.Requests[4].Id, true, Feed(("26.5-snapshot-1", "snapshot"), ("26.4", "release")));
        check(bridge.Notes.Count == 1, "a new snapshot: only if you asked to hear about those");
        box.Dispose();

        var releases = new Bridge(temp);
        var only = new ModuleSandbox(source, releases, storage, new Dictionary<string, string> { ["show"] = "Releases only", ["pictures"] = "false" });
        only.Start();
        only.Search("", 1);
        foreach (var (id, _) in releases.Requests.ToList()) only.CompleteHttp(id, true, Feed(("26.5-snapshot-1", "snapshot"), ("26.4", "release")));
        var filtered = ModuleResult.ParseList(releases.ResultsJson!);
        check(filtered.Count == 1 && filtered[0].Image is null, "the options narrow it to releases, without pictures");
        only.Dispose();
    }
}
