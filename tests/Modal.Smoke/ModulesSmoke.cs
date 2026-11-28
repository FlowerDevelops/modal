using System.IO.Compression;
using System.Text;
using Modal.Core;
using Modal.Core.Modules;

namespace Modal.Smoke;

/// <summary>
/// Settings › Modules without a window: .modalmodule files read (and turned down, in words), added and removed, and
/// scripts in the sandbox: what they can reach, what they can't, and that one misbehaving is stopped.
/// </summary>
internal static class ModulesSmoke
{
    private static int _failures;

    public static int Run()
    {
        _failures = 0;
        var temp = Path.Combine(Path.GetTempPath(), "modal-modules-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(temp);
        try
        {
            Packages(temp);
            Sandbox(temp);
            CatalogSmoke.Run(temp, Check);
            Api2(temp);
            Api3(temp);
        }
        finally
        {
            Directory.Delete(temp, recursive: true);
        }
        return _failures;
    }

    private static void Check(bool ok, string what)
    {
        Console.WriteLine($"  {(ok ? "ok  " : "FAIL")} {what}");
        if (!ok) _failures++;
    }

    private const string GoodManifest = """
        { "id": "dev.test.sample", "name": "Sample", "version": "1.0.0", "author": "tester", "api": 1, "main": "main.js",
          "permissions": ["events", "notify", "storage", "home.card"],
          "options": [ { "key": "mode", "label": "Mode", "type": "choice", "choices": ["Calm", "Loud"], "default": "Loud" },
                       { "key": "on", "label": "On", "type": "toggle", "default": true } ] }
        """;

    private static string Zip(string dir, string name, params (string Name, string Text)[] entries)
    {
        var path = Path.Combine(dir, name);
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        foreach (var (entryName, text) in entries)
        {
            using var stream = zip.CreateEntry(entryName).Open();
            stream.Write(Encoding.UTF8.GetBytes(text));
        }
        return path;
    }

    private static string? Refused(Action read)
    {
        try
        {
            read();
            return null;
        }
        catch (ModuleException ex)
        {
            return ex.Message;
        }
    }

    private static void Packages(string temp)
    {
        Console.WriteLine("packages:");
        var good = Zip(temp, "good.modalmodule", ("module.json", GoodManifest), ("main.js", "modal.log('hi');"), ("../../escape.js", "nope"), ("folder/extra.txt", "x"));
        var source = ModuleStore.ReadPackage(good);
        Check(source.Manifest.Id == "dev.test.sample" && source.Manifest.IsSupported && source.Code.Contains("hi"), "a good module is read");
        Check(source.Manifest.Options[0].DefaultValue == "Loud" && source.Manifest.Options[1].DefaultValue == "true", "option defaults read");

        string Why(params (string, string)[] entries) => Refused(() => ModuleStore.ReadPackage(Zip(temp, Guid.NewGuid().ToString("N") + ".modalmodule", entries))) ?? "(accepted)";
        Check(Refused(() => ModuleStore.ReadPackage(Zip(temp, "notes.zip", ("module.json", GoodManifest)))) is { } zip && zip.Contains(".zip"), "a .zip is turned down, naming its type");
        var damaged = Path.Combine(temp, "damaged.modalmodule");
        File.WriteAllText(damaged, "not a zip at all");
        Check(Refused(() => ModuleStore.ReadPackage(damaged)) is { } d && d.Contains("damaged"), "a damaged file is turned down");
        Check(Why(("main.js", "")).Contains("no module.json"), "no module.json: turned down");
        Check(Why(("module.json", "{ nope")).Contains("isn't valid JSON"), "broken JSON: turned down");
        Check(Why(("module.json", GoodManifest)).Contains("main.js"), "missing main.js: turned down");
        Check(Why(("module.json", GoodManifest.Replace("dev.test.sample", "Has Spaces")), ("main.js", "")).Contains("id"), "a bad id: turned down");
        Check(Why(("module.json", GoodManifest.Replace("\"Sample\"", "\"" + new string('N', 41) + "\"")), ("main.js", "")).Contains("longer than 40"), "a 41-character name: turned down");
        Check(Why(("module.json", GoodManifest.Replace("\"main.js\"", "\"../../evil.js\"")), ("main.js", "")).Contains("main"), "a main outside the module: turned down");
        Check(Why(("module.json", GoodManifest.Replace("\"main.js\"", "\"x:stream.js\"")), ("main.js", "")).Contains("main"), "a main naming a stream: turned down");
        Check(Why(("module.json", GoodManifest), ("main.js", new string('x', 600 * 1024))).Contains("bigger than 512 KB"), "a 600 KB script: turned down");
        var unsupported = ModuleStore.ReadPackage(Zip(temp, "net.modalmodule", ("module.json", GoodManifest.Replace("\"api\": 1", "\"api\": 99").Replace("\"home.card\"", "\"home.card\", \"minecraft.chat\"")), ("main.js", "")));
        Check(!unsupported.Manifest.IsSupported && unsupported.Manifest.UnknownPermissions.Single() == "minecraft.chat", "a module for a newer Modal reads, but isn't supported");
        var spaced = ModuleStore.ReadPackage(Zip(temp, "s.modalmodule", ("module.json", GoodManifest.Replace("\"Sample\"", "\"  Two\\n lines\\t here \"")), ("main.js", "")));
        Check(spaced.Manifest.Name == "Two lines here", $"a name with line breaks is one line (\"{spaced.Manifest.Name}\")");

        var paths = new ModalPaths(Path.Combine(temp, "home"));
        var store = new ModuleStore(paths);
        store.Install(source);
        var dir = Path.Combine(paths.Root, "modules", "dev.test.sample");
        Check(Directory.GetFiles(dir).Select(Path.GetFileName).OrderBy(n => n).SequenceEqual(new[] { "main.js", "module.json" }), "only module.json and main.js are kept");
        Check(!File.Exists(Path.Combine(temp, "escape.js")) && !File.Exists(Path.Combine(paths.Root, "escape.js")), "an entry pointing outside is never written");
        Check(store.LoadAll().Single().Manifest.Name == "Sample", "it's there after a restart");
        var storage = new ModuleStorage(store.DataFile("dev.test.sample"));
        storage.Set("k", "1");
        store.Install(source);
        Check(new ModuleStorage(store.DataFile("dev.test.sample")).Get("k") == "1", "updating keeps its data");
        store.Remove("dev.test.sample");
        Check(!Directory.Exists(dir) && !File.Exists(store.DataFile("dev.test.sample")), "removing takes it and its data away");
    }

    private sealed class Bridge : IModuleBridge
    {
        public readonly List<string> Logs = new();
        public readonly List<string> Notes = new();
        public string? CardTitle;
        public string? CardText;
        public void Log(string line) => Logs.Add(line);
        public void Notify(string title, string message) => Notes.Add(title + "|" + message);
        public void Card(string title, string text, string icon) => (CardTitle, CardText) = (title, text);
    }

    private static (ModuleSandbox Box, Bridge Bridge) Run(string temp, string code, string permissions = "\"events\", \"notify\", \"storage\", \"home.card\"")
    {
        var manifest = ModuleManifest.Parse(GoodManifest.Replace("\"events\", \"notify\", \"storage\", \"home.card\"", permissions));
        var bridge = new Bridge();
        var box = new ModuleSandbox(new ModuleSource(manifest, code), bridge, new ModuleStorage(Path.Combine(temp, Guid.NewGuid().ToString("N") + ".json")),
            new Dictionary<string, string> { ["mode"] = "Calm" });
        box.Start();
        return (box, bridge);
    }

    private static string? Stopped(Action run)
    {
        try
        {
            run();
            return null;
        }
        catch (ModuleException ex)
        {
            return ex.Message;
        }
    }

    private static void Sandbox(string temp)
    {
        Console.WriteLine("sandbox:");
        var (box, bridge) = Run(temp, """
            modal.log("options", modal.options.mode, modal.options.on);
            modal.on("gameStopped", (g) => {
              modal.storage.set("last", { name: g.instance, minutes: g.minutes });
              modal.notify("Played " + g.instance, g.minutes + " min");
              modal.home.card({ title: "Last: " + modal.storage.get("last").name, text: "" });
            });
            """);
        Check(bridge.Logs.FirstOrDefault() == "options Calm true", $"options reach it, changed and default ({bridge.Logs.FirstOrDefault()})");
        box.Raise("gameStopped", new { instance = "Survival", minutes = 42 });
        Check(bridge.Notes.SingleOrDefault() == "Played Survival|42 min", "an event runs its handler, which notifies");
        Check(bridge.CardTitle == "Last: Survival", "storage keeps a value and the card shows it");
        box.Dispose();

        var probe = Run(temp, """
            const out = [];
            out.push(typeof System, typeof importNamespace, typeof require, typeof process, typeof fetch, typeof XMLHttpRequest);
            out.push(typeof __h_log, typeof __h_notify, typeof __dispatch, typeof __h_set);
            try { eval("1"); out.push("eval ran"); } catch (e) { out.push("eval blocked"); }
            try { new Function("return 1")(); out.push("Function ran"); } catch (e) { out.push("Function blocked"); }
            try { modal.log.constructor("return this")(); out.push("constructor ran"); } catch (e) { out.push("constructor blocked"); }
            out.push(typeof modal.log.GetType, typeof modal.notify.Method);
            try { modal.extra = 1; out.push("modal changed"); } catch (e) { out.push("modal frozen"); }
            try { modal.storage.set("big", "x".repeat(70000)); out.push("stored 70 KB"); } catch (e) { out.push("70 KB refused"); }
            modal.log(out.join(","));
            """).Bridge.Logs.Last();
        var parts = probe.Split(',');
        Check(parts.Take(6).All(p => p == "undefined"), $"no .NET, Node, or web APIs ({string.Join(",", parts.Take(6))})");
        Check(parts.Skip(6).Take(4).All(p => p == "undefined"), $"the host's own functions are out of reach ({string.Join(",", parts.Skip(6).Take(4))})");
        Check(parts[10] == "eval blocked" && parts[11] == "Function blocked" && parts[12] == "constructor blocked", $"no code from strings ({parts[10]}, {parts[11]}, {parts[12]})");
        Check(parts[13] == "undefined" && parts[14] == "undefined", "functions given to it show nothing of .NET");
        Check(parts[15] == "modal frozen", "modal can't be changed");
        Check(parts[16] == "70 KB refused", "storing more than 64 KB is refused, and it can catch that");

        var limited = Run(temp, """
            const out = [typeof modal.notify, typeof modal.storage, typeof modal.home];
            try { modal.on("gameStarted", () => {}); out.push("listened"); } catch (e) { out.push("on refused"); }
            modal.log(out.join(","));
            """, "").Bridge.Logs.Last();
        Check(limited == "undefined,undefined,undefined,on refused", $"asking for nothing, it gets nothing ({limited})");

        Check(Stopped(() => Run(temp, "while (true) {}")) is { } loop && loop.Contains("stopped"), "a loop at start is stopped");
        var (looper, _) = Run(temp, "modal.on('gameStarted', () => { for (;;) {} });");
        var watch = System.Diagnostics.Stopwatch.StartNew();
        Check(Stopped(() => looper.Raise("gameStarted", new { })) is { } handlerLoop && handlerLoop.Contains("stopped") && watch.Elapsed < TimeSpan.FromSeconds(3),
            $"a loop in a handler is stopped ({watch.ElapsedMilliseconds} ms)");
        Check(Stopped(() => Run(temp, "const a = []; for (;;) a.push('x'.repeat(10000));")) is { } memory && memory.Contains("stopped"), "using too much memory is stopped");
        Check(Stopped(() => Run(temp, "function f() { return f(); } f();")) is { } deep && deep.Contains("stopped"), "endless recursion is stopped");
        Check(Stopped(() => Run(temp, "this is not javascript")) is { } syntax && syntax.Length > 0, $"a syntax error says so ({Stopped(() => Run(temp, "this is not javascript"))})");
        Check(Stopped(() => Run(temp, "modal.on('gameStarted', () => { throw new Error('boom'); }); ")) is null, "a handler can be set up");
        var (thrower, tb) = Run(temp, "modal.on('gameStarted', () => { throw new Error('boom'); });");
        thrower.Raise("gameStarted", new { });
        Check(tb.Logs.LastOrDefault()?.Contains("boom") == true, "an error in a handler is logged, and the module keeps running");
    }

    private sealed class Bridge3 : IModuleBridge
    {
        public readonly List<string> Logs = new();
        public readonly List<(int Id, string Name, string Args)> Actions = new();
        public string? SettingsJson;
        public void Log(string line) => Logs.Add(line);
        public void Notify(string title, string message) { }
        public void Card(string title, string text, string icon) { }
        public void SettingsPage(string json) => SettingsJson = json;
        public void Action(int id, string name, string argsJson) => Actions.Add((id, name, argsJson));
    }

    private static void Api3(string temp)
    {
        Console.WriteLine("module API 3:");
        Check(ModuleManifest.DangerPermissions.Single() == "instances.unsafe" && !ModuleManifest.WarningPermissions.Contains("instances.unsafe"), "only \"instances.unsafe\" is red");
        foreach (var p in new[] { "instances.manage", "instances.add", "instances.delete", "logs", "console" })
            Check(ModuleManifest.WarningPermissions.Contains(p), $"\"{p}\" is yellow");
        foreach (var p in new[] { "sidebar.edit", "settings.tab" })
            Check(ModuleManifest.KnownPermissions.Contains(p) && !ModuleManifest.WarningPermissions.Contains(p), $"\"{p}\" stays in Modal, with no warning");
        Check(Refused(() => ModuleManifest.Parse("""{ "id": "a.b", "name": "N", "version": "1.0.0", "api": 3, "main": "main.js", "permissions": ["settings.tab"] }""")) is not null, "\"settings.tab\" without describing its tab: turned down");

        const string Manifest = """{ "id": "dev.test.api3", "name": "Three", "version": "1.0.0", "api": 3, "main": "main.js", "permissions": [PERMS], "settings": { "title": "Three" } }""";
        const string Code = """
            const names = (o) => (o ? Object.keys(o).sort().join(",") : "none");
            modal.log("instances " + names(modal.instances));
            modal.log("logs " + names(modal.logs) + "; servers " + names(modal.servers) + "; unsafe " + names(modal.unsafe) + "; sidebar " + names(modal.sidebarEdit) + "; tab " + names(modal.settingsTab));
            globalThis.result = null;
            if (modal.instances && modal.instances.rename) modal.instances.rename("a", "New").then((r) => modal.log("renamed " + JSON.stringify(r)), (e) => modal.log("refused " + e.message));
            if (modal.settingsTab) modal.settingsTab.render(() => modal.ui.switch("On", true, (v) => modal.log("switched " + v)));
            """;
        ModuleSandbox Box(string perms, Bridge3 bridge)
        {
            var box = new ModuleSandbox(new ModuleSource(ModuleManifest.Parse(Manifest.Replace("PERMS", perms)), Code), bridge, null, new Dictionary<string, string>());
            box.Start();
            return box;
        }
        var nothing = new Bridge3();
        Box("\"settings.tab\"", nothing);
        Check(nothing.Logs[0] == "instances none" && nothing.Logs[1].StartsWith("logs none; servers none; unsafe none; sidebar none"), $"without the permissions those parts aren't there at all ({nothing.Logs[1]})");
        var manage = new Bridge3();
        var managed = Box("\"instances.manage\", \"settings.tab\"", manage);
        Check(!manage.Logs[0].Contains("delete") && !manage.Logs[0].Contains("addModpack"), $"managing can't delete or add instances ({manage.Logs[0]})");
        Check(manage.Actions.Single() is { Name: "instances.rename", Args: "[\"a\",\"New\"]" }, "what it does is asked for by name, for Modal to check");
        managed.CompleteAction(manage.Actions[0].Id, false, "too often");
        Check(manage.Logs.Last() == "refused too often", "Modal's refusal reaches it as an error it can read");
        var node = ModuleNode.Parse(manage.SettingsJson!);
        Check(node.Type == "switch" && node.OnPress is not null, "its tab in Settings can have a switch");
        managed.Press("settings", node.OnPress!.Value, "true");
        Check(manage.Logs.Last() == "switched true", "the switch says which way it went");
        var everything = new Bridge3();
        Box("\"instances.manage\", \"instances.add\", \"instances.delete\", \"logs\", \"console\", \"instances.unsafe\", \"sidebar.edit\", \"settings.tab\"", everything);
        Check(everything.Logs[0].Contains("addModpack") && everything.Logs[0].Contains("delete") && everything.Logs[1].Contains("setJavaPath"), $"each permission adds its own part ({everything.Logs[1]})");

        // How big a modpack may be
        const long GB = 1024L * 1024 * 1024;
        Check(ModuleModpackRule.Refusal(11 * GB, 20 * GB) is not null, "11 GB with 20 GB free: turned down (under 250%)");
        Check(ModuleModpackRule.Refusal(11 * GB, 28 * GB) is null, "11 GB with 28 GB free: asked about (over 250%)");
        Check(ModuleModpackRule.Refusal(10 * GB, 11 * GB) is null, "exactly 10 GB isn't \"bigger than 10 GB\"");
        Check(ModuleModpackRule.Refusal(2 * GB, 1 * GB) is not null, "a small one that wouldn't fit: turned down");

        // The red permission's paths
        var game = Path.Combine(temp, "game3");
        Directory.CreateDirectory(Path.Combine(game, "logs"));
        Directory.CreateDirectory(Path.Combine(game, "crash-reports"));
        Check(ModuleFiles.ResolveAny(game, "mods/thing.jar") == Path.GetFullPath(Path.Combine(game, "mods", "thing.jar")), "a JAR in mods/ is a path it can ask for");
        foreach (var bad in new[] { "../outside.jar", "mods/../../outside.jar", "C:/Windows/thing.jar", "mods/run.exe", "start.bat", "a.dll", "x.ps1", "run.sh", "mods/thing.jar:stream", "" })
            Check(Refused(() => ModuleFiles.ResolveAny(game, bad)) is not null, $"\"{bad}\": turned down");
        var fakeJava = Path.Combine(temp, "java.exe");
        File.WriteAllText(fakeJava, "");
        var notJava = Path.Combine(temp, "virus.exe");
        File.WriteAllText(notJava, "");
        Check(ModuleFiles.ResolveJava(fakeJava) == Path.GetFullPath(fakeJava), "a file called java can be Java");
        Check(Refused(() => ModuleFiles.ResolveJava(notJava)) is not null && Refused(() => ModuleFiles.ResolveJava(Path.Combine(temp, "nope", "java.exe"))) is not null && Refused(() => ModuleFiles.ResolveJava("java")) is not null, "another program, a missing file or a bare name: turned down");

        // Logs
        File.WriteAllText(Path.Combine(game, "logs", "latest.log"), new string('x', 600 * 1024) + "END");
        File.WriteAllText(Path.Combine(game, "crash-reports", "crash-1.txt"), "Description: boom");
        File.WriteAllText(Path.Combine(game, "logs", "secret.key"), "no");
        using (var gz = new System.IO.Compression.GZipStream(File.Create(Path.Combine(game, "logs", "old.log.gz")), CompressionLevel.Fastest)) gz.Write(Encoding.UTF8.GetBytes("old log"));
        var logs = ModuleFiles.ListLogs(game).Select(l => l.Name).ToList();
        Check(logs.Contains("logs/latest.log") && logs.Contains("logs/old.log.gz") && logs.Contains("crash-reports/crash-1.txt") && !logs.Contains("logs/secret.key"), $"its logs are listed, nothing else ({string.Join(", ", logs)})");
        var tail = ModuleFiles.ReadLog(game, "logs/latest.log");
        Check(tail.EndsWith("END") && tail.Length <= 512 * 1024, $"a long log reads as its newest part ({tail.Length})");
        Check(ModuleFiles.ReadLog(game, "logs/old.log.gz") == "old log", "a previous, packed log reads");
        foreach (var bad in new[] { "../options.txt", "logs/../../x.log", "saves/x.log", "logs/secret.key", "logs/sub/x.log", "latest.log" })
            Check(Refused(() => ModuleFiles.ReadLog(game, bad)) is not null, $"reading \"{bad}\": turned down");
    }

    private const string Api2Manifest = """
        { "id": "dev.test.api2", "name": "Api Two", "version": "2.0.0", "api": 2, "main": "main.js",
          "permissions": ["popup", "sidebar", "discover", "network", "instances.read", "instances.files", "storage"],
          "network": ["api.example.com"],
          "sidebar": { "title": "Stats", "icon": "chart" },
          "discover": { "title": "Hangar", "placeholder": "Search plugins" } }
        """;

    private sealed class Bridge2 : IModuleBridge
    {
        public readonly List<string> Logs = new();
        public readonly List<(int Id, string Json)> Popups = new();
        public readonly List<(int Id, string Url)> Requests = new();
        public string? PageJson;
        public string? Answer;
        public string? Failure;
        public void Log(string line) => Logs.Add(line);
        public void Notify(string title, string message) { }
        public void Card(string title, string text, string icon) { }
        public void Popup(int id, string json) => Popups.Add((id, json));
        public void Page(string json) => PageJson = json;
        public void Results(int token, string json) => Answer = json;
        public void ResultsFailed(int token, string message) => Failure = message;
        public void Http(int id, string method, string url, string headersJson, string? body) => Requests.Add((id, url));
        public string Instances() => """[{"id":"a","name":"Survival","mods":["sodium.jar"]}]""";
    }

    private static void Api2(string temp)
    {
        Console.WriteLine("module API 2:");
        Check(Refused(() => ModuleManifest.Parse(Api2Manifest.Replace("\"network\": [\"api.example.com\"],", ""))) is { } noHosts && noHosts.Contains("go together"),
            "\"network\" without its sites: turned down");
        foreach (var host in new[] { "localhost", "192.168.1.1", "router.lan", "printer.local", "10.0.0.5" })
            Check(Refused(() => ModuleManifest.Parse(Api2Manifest.Replace("api.example.com", host))) is not null, $"a site of \"{host}\": turned down");
        Check(Refused(() => ModuleManifest.Parse(Api2Manifest.Replace("\"sidebar\": { \"title\": \"Stats\", \"icon\": \"chart\" },", ""))) is not null,
            "\"sidebar\" without describing its page: turned down");
        var manifest = ModuleManifest.Parse(Api2Manifest);
        Check(manifest.IsSupported && manifest.Sidebar?.Title == "Stats" && manifest.Discover?.Placeholder == "Search plugins", "an API 2 module reads");

        const string Code = """
            const out = [typeof modal.popup, typeof modal.sidebar, typeof modal.discover, typeof modal.http, typeof modal.instances, typeof modal.notify];
            modal.log("has " + out.join(","));
            let clicks = 0;
            modal.sidebar.render(() => modal.ui.column(
              modal.ui.heading("Stats"),
              modal.ui.text("Clicked " + clicks),
              modal.ui.button("More", () => { clicks++; modal.sidebar.refresh(); }, "primary")));
            modal.discover.search(async (query) => {
              const r = await modal.http.get("https://api.example.com/search?q=" + query);
              return r.json().hits.map((h) => ({ title: h.name, text: h.about, actions: [{ text: "Open", onPress: () => modal.popup({ title: h.name, buttons: [{ text: "OK" }] }) }] }));
            });
            modal.log("instances " + modal.instances.list().length + " " + modal.instances.list()[0].mods[0]);
            """;
        var bridge = new Bridge2();
        var all = new ModuleSandbox(new ModuleSource(manifest, Code), bridge, new ModuleStorage(Path.Combine(temp, "api2.json")), new Dictionary<string, string>());
        all.Start();
        Check(bridge.Logs[0] == "has function,object,object,object,object,undefined", $"allowed everything it asks: it has those, and not what it didn't ask for ({bridge.Logs[0]})");
        Check(bridge.Logs.Contains("instances 1 sodium.jar"), "instances.read: it sees the instances Modal hands it");

        var page = ModuleNode.Parse(bridge.PageJson!);
        var button = page.Children.Single(c => c.Type == "button");
        Check(page.Children.Count == 3 && page.Children[1].Text == "Clicked 0" && button.OnPress is not null, "its page arrives as parts, its button as a number");
        all.Press("page", button.OnPress!.Value);
        Check(ModuleNode.Parse(bridge.PageJson!).Children[1].Text == "Clicked 1", "pressing the button runs its function, which draws the page again");
        all.Press("page", 99999);
        Check(bridge.Logs.All(l => !l.StartsWith("Error")), "a number that isn't one of its functions does nothing");

        all.Search("lamps", 7);
        Check(bridge.Requests.Count == 1 && bridge.Requests[0].Url.EndsWith("q=lamps") && bridge.Answer is null, "a search asks the internet (through Modal) and waits");
        all.CompleteHttp(bridge.Requests[0].Id, true, """{"status":200,"text":"{\"hits\":[{\"name\":\"Lamp Plus\",\"about\":\"Lamps\"}]}"}""");
        var results = ModuleResult.ParseList(bridge.Answer ?? "{}");
        Check(results.Count == 1 && results[0].Title == "Lamp Plus" && results[0].Actions[0].OnPress is not null, "the answer settles its promise and its results arrive");
        all.Press("discover", results[0].Actions[0].OnPress!.Value);
        Check(bridge.Popups.Count == 1 && ModulePopup.Parse(bridge.Popups[0].Json).Title == "Lamp Plus", "a result's button opens its pop-up");
        all.Search("x", 8);
        all.CompleteHttp(bridge.Requests[1].Id, false, "It took longer than 15 seconds.");
        Check(bridge.Failure?.Contains("15 seconds") == true, $"a failed request reaches its search as an error ({bridge.Failure})");
        all.Dispose();

        var some = new Bridge2();
        var partial = new ModuleSandbox(new ModuleSource(manifest, Code.Replace("modal.log(\"instances", "// ")), some, null, new Dictionary<string, string>(),
            granted: new[] { "sidebar", "discover" });
        Check(Stopped(() => partial.Start()) is null, "with the internet switched off it still starts");
        partial.Search("x", 1);
        Check(some.Requests.Count == 0 && some.Failure is not null, $"and its search can't reach the internet ({some.Failure})");
        Check(some.Logs.FirstOrDefault() == "has undefined,object,object,undefined,undefined,undefined", $"switched off, a permission isn't there at all ({some.Logs.FirstOrDefault()})");

        var tree = ModuleNode.Parse("{\"type\":\"column\",\"children\":[" + string.Join(",", Enumerable.Repeat("{\"type\":\"text\",\"text\":\"x\"}", 2000)) + "]}");
        Check(tree.Children.Count < ModuleNode.MaxNodes, $"a page of 2000 parts is cut short ({tree.Children.Count})");
        var deep = "{\"type\":\"text\",\"text\":\"bottom\"}";
        for (var i = 0; i < 30; i++) deep = "{\"type\":\"column\",\"children\":[" + deep + "]}";
        var depth = 0;
        for (var n = ModuleNode.Parse(deep); n.Children.Count > 0; n = n.Children[0]) depth++;
        Check(depth <= ModuleNode.MaxDepth, $"parts 30 deep are cut at {ModuleNode.MaxDepth} ({depth})");
        Check(ModuleNode.Parse("{\"type\":\"script\",\"text\":\"x\"}").Type == "column", "a kind of part Modal doesn't know draws nothing");

        Console.WriteLine("instance files:");
        var game = Path.Combine(temp, "instances", "one", "minecraft");
        Directory.CreateDirectory(Path.Combine(game, "config"));
        Directory.CreateDirectory(Path.Combine(game, "mods"));
        ModuleFiles.Write(game, "config/sodium-options.json", "{\"quality\":2}");
        Check(ModuleFiles.Read(game, "config/sodium-options.json") == "{\"quality\":2}", "a config file is written and read back");
        foreach (var (path, why) in new[]
        {
            ("mods/evil.jar", "mods/"), ("mods/notes.txt", "mods/"), ("kubejs/server_scripts/a.json", "kubejs"), ("config/run.exe", "text files"),
            ("config/x.jar", "text files"), ("config/script.js", "text files"), ("../../escape.txt", "path"), ("C:/Windows/win.ini", "path"),
            ("config/../../../outside.txt", "path"), ("options.txt:stream", "path"),
        })
            Check(Refused(() => ModuleFiles.Write(game, path, "x")) is not null, $"writing {path}: refused");
        Check(!File.Exists(Path.Combine(temp, "instances", "escape.txt")) && !Directory.GetFiles(Path.Combine(game, "mods")).Any(), "nothing got outside, or into mods");
        Check(ModuleFiles.List(game, "").SequenceEqual(new[] { "config/" }), $"listing the top leaves out mods/ ({string.Join(", ", ModuleFiles.List(game, ""))})");

        Console.WriteLine("where requests may go:");
        foreach (var ip in new[] { "127.0.0.1", "10.1.2.3", "172.20.0.1", "192.168.0.10", "169.254.169.254", "100.64.1.1", "0.0.0.0", "::1", "fe80::1", "fd00::1", "::ffff:192.168.1.1" })
            Check(!ModuleNetwork.IsPublic(System.Net.IPAddress.Parse(ip)), $"{ip}: not the public internet");
        foreach (var ip in new[] { "93.184.216.34", "1.1.1.1", "2606:4700:4700::1111" })
            Check(ModuleNetwork.IsPublic(System.Net.IPAddress.Parse(ip)), $"{ip}: the public internet");
    }}

internal static class SandboxExtensions
{
    public static T Also<T>(this T value, Action<T> action)
    {
        action(value);
        return value;
    }
}