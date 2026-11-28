using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using CommunityToolkit.Mvvm.Input;
using Modal.Core;
using Modal.Core.Instances;
using Modal.Core.Loaders;
using Modal.Core.Mods;
using Modal.Core.Settings;
using Modal.Services;
using Modal.ViewModels;
using Modal.ViewModels.Pages;

namespace Modal.Snapshots.Demo;

/// <summary>
/// The demo video: Modal used by hand, recorded frame by frame (<see cref="Recorder"/>), then framed, zoomed and
/// captioned (<see cref="Compositor"/>) over a soundtrack composed for it (tools/demo-video). Discover shows only the
/// website's public-domain projects (FakeModrinth), and the mods installed and dropped in are public-domain ones.
///
///   --demo stills   the script, saving a picture every quarter second (no video), to check it
///   --demo record   the script, recorded (app.mkv + timeline.json)
///   --demo compose  the finished video from the recording and the soundtrack
/// </summary>
static class DemoVideo
{
    /// <summary>The window: laid out like a 1280x800 window, drawn at twice that so the camera can zoom in sharply.</summary>
    public const double Ui = 2.0;
    public const int LayoutWidth = 1280, LayoutHeight = 800;

    /// <summary>The soundtrack's tempo: everything lands on its bars and beats.</summary>
    public const double Bpm = 110;
    public const double Beat = 60 / Bpm, BarLength = 4 * Beat;

    /// <summary>When bar <paramref name="bar"/> (1-based, fractions for beats) starts.</summary>
    public static double B(double bar) => (bar - 1) * BarLength;

    /// <summary>Public-domain mods (no required dependencies) for 1.21.11: two already in the instance, one to drop in.</summary>
    private static readonly string[] Installed = { "SeCuopwJ", "xIpcAYJL" };
    public const string DroppedMod = "8qkXwOnk";

    private static readonly string Files = Path.Combine(Path.GetTempPath(), "modal-demo-files");

    /// <summary>The instance the video adds mods to (the one Home features: played last).</summary>
    public static void Seed(string root, string freeContentFile)
    {
        var paths = new ModalPaths(root);
        var manager = new InstanceManager(paths);
        var survival = manager.Create("Weekend Survival", "1.21.11", LoaderType.Fabric, "0.19.2", null);
        survival.Config.LastPlayed = DateTimeOffset.Now.AddMinutes(-35);
        survival.Config.PlaytimeSeconds = 31 * 3600 + 20 * 60;
        manager.Save(survival);

        using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(freeContentFile));
        var listed = doc.RootElement.GetProperty("discover").EnumerateArray().Concat(doc.RootElement.GetProperty("recommended").EnumerateArray())
            .ToDictionary(p => p.GetProperty("id").GetString()!, p => p);
        Directory.CreateDirectory(survival.ModsDirectory);
        var index = ModInstaller.LoadIndex(survival);
        var days = 9;
        foreach (var id in Installed)
        {
            var (file, versionId, versionName) = Jar(id);
            File.Copy(file, Path.Combine(survival.ModsDirectory, Path.GetFileName(file)), overwrite: true);
            var p = listed[id];
            index[Path.GetFileName(file)] = new ModRecord
            {
                Source = ModSource.Modrinth, ProjectId = id, VersionId = versionId, VersionName = versionName,
                Title = p.GetProperty("title").GetString()!, IconUrl = p.GetProperty("iconSource").GetString(),
                WebUrl = p.GetProperty("page").GetString(), InstalledAt = DateTimeOffset.Now.AddDays(-(days += 5)),
            };
        }
        ModInstaller.SaveIndex(survival, index);
    }

    /// <summary>A public-domain mod's real file for Fabric 1.21.11, from Modrinth (kept between runs).</summary>
    public static (string File, string VersionId, string VersionName) Jar(string projectId)
    {
        Directory.CreateDirectory(Files);
        var note = Path.Combine(Files, projectId + ".txt");
        if (File.Exists(note) && File.ReadAllLines(note) is [var f, var v, var n] && File.Exists(f)) return (f, v, n);
        using var http = new HttpClient();
        http.DefaultRequestHeaders.UserAgent.ParseAdd("ModalLauncher/demo-video");
        var json = http.GetStringAsync($"https://api.modrinth.com/v2/project/{projectId}/version?loaders=%5B%22fabric%22%5D&game_versions=%5B%221.21.11%22%5D").GetAwaiter().GetResult();
        var version = System.Text.Json.JsonDocument.Parse(json).RootElement[0];
        var fileInfo = version.GetProperty("files")[0];
        var path = Path.Combine(Files, fileInfo.GetProperty("filename").GetString()!);
        File.WriteAllBytes(path, http.GetByteArrayAsync(fileInfo.GetProperty("url").GetString()).GetAwaiter().GetResult());
        var result = (path, version.GetProperty("id").GetString()!, version.GetProperty("version_number").GetString()!);
        File.WriteAllLines(note, new[] { result.Item1, result.Item2, result.Item3 });
        return result;
    }

    public static int Run(string[] args, string output, Window window, MainWindowViewModel vm, AppServices services, FakeModrinth site)
    {
        var mode = args[Array.IndexOf(args, "--demo") + 1];
        site.AllVersions = true;
        services.Settings.Current.ReduceMotion = false;
        services.Settings.Current.LinesLayout = true;
        services.Settings.Current.SkinEditorHintSeen = true;
        // Saved, so Modal takes them up as it would (its own smooth scrolling and page transitions included).
        services.Settings.Save();
        vm.IsLinesLayout = true;
        // Every instance with Modal's default icon (its letter), except those with a picture of their own.
        foreach (var instance in services.InstanceStore.All.Where(i => i.Model.Config.Icon is not null))
        {
            instance.Model.Config.Icon = null;
            services.Instances.Save(instance.Model);
            instance.ReloadIcon();
        }
        Modal.Controls.Collapsible.Animate = true;
        window.Width = LayoutWidth * Ui;
        window.Height = LayoutHeight * Ui;
        UiScale.Initialize(services.Settings, null);
        UiScale.Set(Ui);
        vm.OpenHome();

        void Pump(int ms)
        {
            using var stop = new CancellationTokenSource(ms);
            Avalonia.Threading.Dispatcher.UIThread.MainLoop(stop.Token);
        }
        Pump(3000);

        if (mode == "compose") return Compositor.Run(args, output);
        if (mode == "survey") return Survey(args, output, window, vm, services, Pump);

        Recorder.UseVideoPace();
        var dir = Path.Combine(output, "take");
        if (Directory.Exists(dir)) foreach (var f in Directory.GetFiles(dir, "still-*.png")) File.Delete(f);
        var ffmpeg = mode == "record" ? Ffmpeg() : null;
        var every = args.Contains("--every") ? int.Parse(args[Array.IndexOf(args, "--every") + 1]) : 15;
        using (var rec = new Recorder(window, dir, Ui, Start, ffmpeg) { Stills = mode == "stills" ? f => f % every == 0 : null })
        {
            new Script(rec, window, vm, services, site).Play();
        }
        return 0;
    }

    /// <summary>The video time the recording starts (the window rises into view from here).</summary>
    public static double Start => B(3) + 0.25;

    public static string Ffmpeg()
    {
        foreach (var candidate in new[]
                 {
                     Environment.GetEnvironmentVariable("MODAL_FFMPEG"),
                     Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Impressive Motion Graphics", "node_modules", "ffmpeg-static", "ffmpeg.exe"),
                 })
            if (!string.IsNullOrEmpty(candidate) && File.Exists(candidate)) return candidate;
        throw new FileNotFoundException("ffmpeg not found; set MODAL_FFMPEG");
    }

    private static int Survey(string[] args, string output, Window window, MainWindowViewModel vm, AppServices services, Action<int> pump)
    {
        var dir = Path.Combine(output, "survey");
        Directory.CreateDirectory(dir);
        void Shot(string name, int settle = 1200)
        {
            pump(settle);
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
#pragma warning disable CS0618
            window.CaptureRenderedFrame()?.Save(Path.Combine(dir, name + ".png"));
#pragma warning restore CS0618
            Console.WriteLine("survey " + name);
        }
        vm.OpenDiscover();
        Shot("01-discover", 3000);
        return 0;
    }

    public static T? Find<T>(Visual root, Func<T, bool> which) where T : Visual =>
        root.GetVisualDescendants().OfType<T>().FirstOrDefault(c => c.IsEffectivelyVisible && which(c));

    /// <summary>
    /// The story, bar by bar (110 BPM; a bar is 2.18 s). 1–3 the title, 4–6 Home's picks, 7–11 a mod from Discover,
    /// 12–15 a modpack, 16–19 a file dropped in, 20–24 Light, Cards and languages, 25–29 a skin, 30–33 Play, 34– the end.
    /// </summary>
    private sealed class Script(Recorder rec, Window window, MainWindowViewModel vm, AppServices services, FakeModrinth site)
    {
        private T Must<T>(Func<T, bool> which, string what) where T : Visual
        {
            // Some things appear after an animation or a timer (video time), others after a download (real time).
            for (var i = 0; i < 260; i++)
            {
                foreach (var root in VideoClock.TopLevels(window))
                    if (Find(root, which) is { } found) return found;
                if (i < 100) rec.Step(); else rec.SettleFor(25);
            }
            throw new InvalidOperationException("not found: " + what);
        }

        private Control Text(string text, Visual? within = null) =>
            within is null ? Must<TextBlock>(t => t.Text == text, text) : Find<TextBlock>(within, t => t.Text == text) ?? throw new InvalidOperationException("not found: " + text);

        private Control Nav(string title) =>
            Must<ListBoxItem>(i => i.GetVisualAncestors().OfType<ListBox>().Any(l => l.Name == "NavList") && Find<TextBlock>(i, t => t.Text == title) is not null, "nav " + title);

        private Button ButtonWith(string text, Visual? within = null) =>
            within is null
                ? Must<Button>(b => Find<TextBlock>(b, t => t.Text == text) is not null, "button " + text)
                : Find<Button>(within, b => Find<TextBlock>(b, t => t.Text == text) is not null) ?? throw new InvalidOperationException("no button " + text);

        private Control Named(string name) => Must<Control>(c => c.Name == name, name);

        /// <summary>Lets a page finish its short load (skeletons, on video time) before anything on it is aimed at.</summary>
        private void Ready(PageViewModel? page = null)
        {
            page ??= vm.CurrentPage;
            for (var i = 0; i < 90 && page is { IsWarmingUp: true }; i++) rec.Step();
        }

        private Rect Box(Visual v) => rec.Box(v);

        private static Rect Grow(Rect r, double by) => r.Inflate(by);

        private static Rect Union(Rect a, Rect b) => a.Union(b);

        private void Caption(string text, string sub, double from, double until, string side = "left") =>
            rec.EventAt(from, "caption", ("text", text), ("sub", sub), ("until", until), ("side", side));

        private void Pose(string pose, double at, double speed = 1) => rec.EventAt(at, "camera", ("pose", pose), ("speed", speed));

        private void Focus(Rect area, double zoom, double at, double speed = 1) => rec.Camera(area, zoom, speed, at);

        public void Play()
        {
            var d = vm.Discover;
            // Searches land at once (their wait runs on real time); page skeletons still show, on video time, as in the app.
            rec.Busy.Add(() => vm.CurrentPage == d && d.IsLoading);

            // ------------------------------------------------ 1–3: the title (the window rises at the end of bar 3)
            rec.CursorHidden = true;
            rec.Jump(new Point(window.Width * 0.66, window.Height * 0.62));
            Pose("intro", rec.Start);
            Pose("right", B(4) - 0.15, speed: 0.8);

            // ------------------------------------------------ 4–6: Home, and its picks
            // A caption takes a quarter bar to leave; the camera only zooms in once it has gone (it would run over it).
            Caption("Recommendations, worked out on your PC.", "Modal asks Modrinth for the same lists everyone gets, then picks for you here.", B(4) + 0.1, B(5.5));
            rec.Until(B(4) + 0.3);
            rec.CursorHidden = false;
            var home = Named("HomeScroller");
            rec.MoveTo(rec.On(home, 0.55, 0.55));
            rec.Until(B(4.75));
            rec.Wheel(9, 0.9);
            var recs = Named("RecommendationList");
            rec.Wait(0.4);
            Focus(Box(recs).Intersect(new Rect(0, 0, window.Width, window.Height)), 1.3, B(5.75), speed: 0.9);
            rec.MoveTo(rec.On(recs, 0.2, 0.25));

            // ------------------------------------------------ 7–11: a mod from Discover
            Pose("right", B(6.75));
            Caption("Find mods on Modrinth and CurseForge.", "Install picks the version that fits your instance.", B(7) + 0.1, B(8.5));
            rec.Click(Nav("Discover"), at: B(7));
            rec.Settle(() => d.Results.OfType<ModResultViewModel>().Any());
            var search = Must<TextBox>(t => (t.PlaceholderText ?? "").StartsWith("Search mods"), "search");
            rec.Click(search, 0.3, 0.5, at: B(7.75));
            rec.Wait(0.15);
            rec.Type("climb");
            rec.Settle(() => d.Results.OfType<ModResultViewModel>().Count() == 1 && !d.IsLoading);
            var row = Must<ListBoxItem>(i => i.DataContext is ModResultViewModel m && m.Hit.Title == "Better Climbing", "climbing row");
            Focus(Union(Box(search), Box(row)), 1.55, B(8.75));
            rec.Click(ButtonWith("Details", row), at: B(9));
            var panel = Named("ProjectPanel");
            rec.Wait(0.35);
            Focus(Grow(Box(panel), 20), 1.6, B(9.25));
            var panelInstall = Must<Button>(b => b.GetVisualAncestors().Contains(panel) && Find<TextBlock>(b, t => t.Text == "Install") is not null, "panel install");
            rec.Click(panelInstall, at: B(9.75));
            var dialog = Named("DialogCard");
            rec.Wait(0.3);
            Focus(Grow(Box(dialog), 30), 1.7, B(10));
            rec.Click(ButtonWith("Install", dialog), at: B(10.5));
            rec.Settle(() => services.Toasts.Items.Any(t => t.Title.Contains("Better Climbing")), 30000);
            rec.Wait(0.25);
            var toasts = Named("ToastList");
            Focus(Grow(Box(toasts), 40), 1.8, B(10.75));
            rec.MoveTo(rec.On(row, 0.45, 0.5));

            // ------------------------------------------------ 12–15: a modpack, as an instance of its own
            // The search is cleared first (it would carry over to the Modpacks tab).
            Pose("right", B(11.25));
            rec.Click(search, 0.6, 0.5, at: B(11.3));
            rec.Wait(0.1);
            rec.Key(Key.A, PhysicalKey.A, RawInputModifiers.Control);
            rec.Wait(0.12);
            rec.Key(Key.Back, PhysicalKey.Backspace);
            rec.Settle(() => d.Results.OfType<ModResultViewModel>().Count() > 1 && !d.IsLoading);
            Caption("Every modpack gets its own instance.", "It shows up at once and fills in as its mods download.", B(12) + 0.1, B(13.4));
            rec.Click(Text("Modpacks", Named("DiscoverBody").GetVisualParent() ?? window), at: B(12));
            ModResultViewModel? card = null;
            rec.Settle(() => (card = d.Results.OfType<ModResultViewModel>().FirstOrDefault(r => r.Hit.ProjectId == site.StoryPack)) is not null);
            var packRow = Must<ListBoxItem>(i => ReferenceEquals(i.DataContext, card), "pack row");
            var packInstall = Find<Button>(packRow, b => ReferenceEquals(b.Command, card!.InstallCommand))!;
            site.HoldFiles = true;
            rec.Click(packInstall, at: B(12.75));
            InstanceViewModel? pack = null;
            rec.Settle(() => (pack = services.InstanceStore.All.FirstOrDefault(x => x.Model.Config.ModpackProjectId == site.StoryPack)) is not null);
            // The download's pace: the progress follows the music (to 45% by bar 14, done by bar 15.5).
            void FillTo(double percent, double until)
            {
                var from = pack!.Progress;
                var start = rec.Now;
                while (rec.Now < until)
                {
                    var want = from + (percent - from) * Math.Clamp((rec.Now - start) / (until - start), 0, 1);
                    var stop = DateTime.UtcNow.AddMilliseconds(400);
                    while (pack.Progress < want && DateTime.UtcNow < stop)
                    {
                        if (site.FilesWaiting > 0 && !site.ReleasePending) site.ReleaseFiles(1);
                        rec.SettleFor(3);
                    }
                    rec.Step();
                }
            }
            rec.Wait(0.25);
            var activity = Must<Modal.UI.Controls.SquircleBorder>(b => b.Classes.Contains("card") && b.GetVisualAncestors().OfType<Modal.UI.Controls.SquircleBorder>().Any(s => s.Classes.Contains("sidebar")), "sidebar activity");
            Focus(Grow(Union(Box(activity), Box(Nav("Home"))), 30), 1.75, B(13.65));
            FillTo(28, B(14) - 1.0);
            rec.Click(Nav("Home"), at: B(14));
            Ready();
            var hero = Must<Grid>(g => g.Classes.Contains("hero-body"), "hero");
            Focus(Grow(Box(hero), 40), 1.45, B(14.25));
            FillTo(97, B(15.25));
            site.HoldFiles = false;
            site.ReleaseFiles(100_000);
            rec.Settle(() => services.Toasts.Items.Any(t => t.Title.StartsWith("Installed " + pack!.Name)), 60000);
            rec.Until(B(15.75));

            // ------------------------------------------------ 16–19: a file dropped in
            Pose("left", B(15.75));
            Caption("Drop files straight in.", "Mods, resource packs, shaders and worlds each land where they belong.", B(16) + 0.1, B(17.75), side: "right");
            // The pack's toast has had its moment (a player would close it).
            foreach (var toast in services.Toasts.Items.ToList()) toast.DismissCommand.Execute(null);
            rec.Click(Nav("Instances"), at: B(16));
            Ready(vm.Library);
            var survival = services.InstanceStore.All.First(i => i.Name == "Weekend Survival");
            var instanceRow = Must<Control>(c => c.GetType().Name == "InstanceRow" && ReferenceEquals(c.DataContext, survival), "instance row");
            rec.Click(Text("Weekend Survival", instanceRow), at: B(16.75));
            Ready();
            var content = Named("ContentArea");
            rec.Wait(0.5);
            // The file waits on the desktop beside the window; the hand fetches it.
            var (jar, _, _) = Jar(DroppedMod);
            var file = Task.Run(() => window.StorageProvider.TryGetFileFromPathAsync(new Uri(jar))).GetAwaiter().GetResult()!;
            var data = new DataTransfer();
            var item = new DataTransferItem();
            item.Set(DataFormat.File, file);
            data.Add(item);
            var desk = new Point(window.Width * 1.16, window.Height * 0.72);
            rec.EventAt(B(17), "file", ("name", Path.GetFileName(jar)), ("x", desk.X), ("y", desk.Y));
            rec.Until(B(17.25));
            rec.MoveTo(desk);
            rec.Wait(0.12);
            rec.Event("click", ("x", desk.X), ("y", desk.Y), ("button", "Left"));
            var dropAt = rec.On(content, 0.5, 0.55);
            rec.DragFileIn(data, Path.GetFileName(jar), desk, dropAt, 1.25);
            rec.Settle(() => Directory.GetFiles(survival.Model.ModsDirectory, "*.jar").Length >= 4, 20000);
            // The list reads itself again behind its skeleton, the new mod first.
            var contentPage = (InstanceDetailViewModel)vm.CurrentPage!;
            rec.Settle(() => !contentPage.ShowSkeleton, 20000);
            rec.Wait(0.2);
            Focus(Grow(Box(content), 10).Intersect(new Rect(Box(content).X, Box(content).Y, Box(content).Width, 560)), 1.5, B(18.5));
            rec.MoveTo(rec.On(content, 0.62, 0.42));
            rec.Until(B(19.6));

            // ------------------------------------------------ 20–24: Light, Cards, and the languages
            Pose("right", B(19.6));
            Caption("Make it yours.", "Light or dark, lines or cards, and 19 languages.", B(20) + 0.1, B(22));
            // The theme changes spread out from the pointer in the video only (Modal itself switches straight over): said so.
            rec.EventAt(B(20.5), "note", ("text", "The theme change animation was added in editing."), ("until", B(22.4)));
            rec.Click(ButtonWith("Settings"), at: B(20));
            var settings = Must<Control>(c => c.DataContext is SettingsViewModel && c.GetType().Name == "SettingsView", "settings");
            var settingsVm = (SettingsViewModel)settings.DataContext!;
            rec.Wait(0.3);
            HideScale(settings);
            rec.Click(Text("Light", settings), at: B(20.75));
            rec.Event("reveal", ("x", rec.Cursor.X), ("y", rec.Cursor.Y), ("style", "circle"));
            rec.Click(Text("Cards", settings), at: B(21.5));
            rec.Event("reveal", ("x", rec.Cursor.X), ("y", rec.Cursor.Y), ("style", "circle"));
            rec.Wait(0.2);
            rec.Click(Text("Languages", settings), at: B(22.25));
            rec.Wait(0.3);
            var list = Must<Control>(c => c.DataContext is LanguageChoice && c.GetVisualAncestors().Contains(settings), "language");
            Focus(Grow(Box(settings), -40), 1.35, B(22.25) + 0.2);
            Control Language(string name) => Must<TextBlock>(t => t.Text == name && t.GetVisualAncestors().Contains(settings), name);
            rec.Click(Language("Español"), at: B(22.75));
            rec.Event("reveal", ("style", "fade"));
            // Down the list (the wheel over it) until France and Germany are in view.
            void Reach(string name)
            {
                var frame = Box(settings);
                for (var i = 0; i < 14; i++)
                {
                    var r = Box(Language(name));
                    if (r.Center.Y > frame.Top + 260 && r.Center.Y < frame.Bottom - 140) return;
                    if (!frame.Deflate(80).Contains(rec.Cursor)) rec.MoveTo(new Point(frame.Right - frame.Width * 0.3, frame.Center.Y + frame.Height * 0.15));
                    rec.Wheel(r.Center.Y > frame.Bottom - 140 ? 1 : -1, 0.09);
                    rec.Wait(0.06);
                }
            }
            rec.Wait(0.25);
            Reach("Deutsch");
            rec.Click(Language("Français"), at: B(23.5));
            rec.Event("reveal", ("style", "fade"));
            rec.Click(Language("Deutsch"), at: B(24));
            rec.Event("reveal", ("style", "fade"));
            rec.Wait(0.3);
            var close = Must<Button>(b => b.GetVisualAncestors().Contains(settings) && b.Classes.Contains("close") || (b.GetVisualAncestors().Contains(settings) && Find<Modal.UI.Controls.LucideIcon>(b, i => i.Kind == Modal.UI.Icons.LucideIconKind.X) is not null), "close");
            Pose("right", B(24.35));
            rec.Click(close, at: B(24.55));
            rec.Wait(0.3);
            // Back to how this player keeps it (Dark, Lines, English), under a cut.
            rec.Event("reveal", ("style", "cut"));
            settingsVm.SelectedTheme = "Dark";
            settingsVm.SelectedLayout = "Lines";
            settingsVm.PickLanguageCommand.Execute(settingsVm.Languages.First(l => l.Code == "en-US"));
            rec.Wait(0.05);

            // ------------------------------------------------ 25–29: a skin, drawn
            Caption("Draw your own skin.", "Paint straight onto the figure, then turn it to see every side.", B(25) + 0.1, B(26.4));
            rec.Click(Nav("Skins"), at: B(25.25));
            Ready();
            rec.Click(ButtonWith("Edit"), at: B(26));
            Ready();
            var painter = Named("Painter");
            var toolbar = Named("Toolbar");
            Focus(Grow(Union(Box(toolbar), Box(painter)), 0), 1.25, B(26.65));
            var editor = (SkinEditorViewModel)vm.CurrentPage!;
            // Amber from the starting palette (the picker closes with Esc), the fill tool, and the shirt filled.
            var swatch = Must<Button>(b => b.GetVisualAncestors().Contains(toolbar) && ToolTip.GetTip(b) is "Colour" or "Color", "colour");
            rec.Click(swatch, at: B(26.75));
            rec.Wait(0.3);
            var colour = Must<Button>(b => b.Command == editor.PickSwatchCommand && b.CommandParameter is Avalonia.Media.Color c && c.R > 200 && c.G > 120 && c.B < 120, "amber swatch");
            rec.Click(colour, at: B(27.25));
            rec.Wait(0.12);
            rec.Key(Key.Escape, PhysicalKey.Escape);
            if (editor.IsPanelOpen) editor.ClosePanelCommand.Execute(null);
            var fill = Must<Button>(b => b.GetVisualAncestors().Contains(toolbar) && b.Command == editor.SetToolCommand && b.CommandParameter is "Fill", "fill tool");
            rec.Click(fill, at: B(27.75));
            // Where the figure stands at this window size (drawn in 3D, so measured from the picture): the front of the
            // shirt is about x 1380-1596, y 690-1030.
            Focus(new Rect(1250, 560, 480, 560), 1.7, B(27.9));
            rec.Click(new Point(1492, 905), at: B(28.25));
            rec.Wait(0.25);
            // Turned by a right-drag beside it, to see the new shirt from the side.
            Focus(Grow(Box(painter), -80), 1.25, B(28.6));
            rec.Drag(new[] { new Point(1830, 990), new Point(2040, 975), new Point(2200, 985) }, 0.75, MouseButton.Right);
            var more = Named("MoreButton");
            rec.Click(more, at: B(29.5));
            rec.Wait(0.3);
            rec.Click(Text("Save"), at: B(29.85));

            // ------------------------------------------------ 30–33: Play
            Pose("right", B(30.1));
            Caption("Then press Play.", "Modal fetches the game, Fabric and the right Java for you.", B(30.25) + 0.1, B(31.75));
            rec.Click(Nav("Home"), at: B(30.5));
            Ready();
            hero = Must<Grid>(g => g.Classes.Contains("hero-body"), "hero");
            var play = Find<Button>(hero.GetVisualParent()!.GetVisualParent() ?? hero, b => Find<TextBlock>(b, t => t.Text == "Play") is not null)
                       ?? ButtonWith("Play");
            var started = false;
            // Play's own command would download Minecraft and start it: here the press only starts the stages below.
            play.Command = new RelayCommand(() => started = true);
            rec.Click(play, at: B(31.25));
            // Seen from the side as it's pressed; the zoom waits for the caption to go.
            Focus(Grow(Box(hero), 40), 1.5, B(32));
            var now = services.InstanceStore.All.First(i => ReferenceEquals(i, pack));
            if (!started) Console.WriteLine("  play didn't press");
            now.State = InstanceState.Preparing;
            void Stage(string stage, double? fraction, string? detail, double until)
            {
                now.Report(new Modal.Core.Launch.LaunchProgress(stage, fraction, detail));
                rec.Until(until);
            }
            void Count(string stage, int total, double from, double to, double until)
            {
                var start = rec.Now;
                while (rec.Now < until)
                {
                    var f = from + (to - from) * Math.Clamp((rec.Now - start) / (until - start), 0, 1);
                    now.Report(new Modal.Core.Launch.LaunchProgress(stage, f, $"{(int)(f * total)} of {total} files"));
                    rec.Step(2);
                }
            }
            // The hand leaves the button (it reads Cancel while the game gets ready).
            rec.Wait(0.15);
            var aside = rec.On(hero, 0.42, 0.95);
            Stage("Signing in", null, null, rec.Now);
            rec.MoveTo(aside);
            Stage("Signing in", null, null, B(31.5));
            Stage("Checking Minecraft " + now.GameVersion, null, null, B(31.75));
            Count("Downloading Java 21", 402, 0.05, 1, B(32.2));
            Stage($"Installing {now.LoaderName} {now.LoaderVersion}", null, null, B(32.45));
            Count("Downloading libraries", 78, 0.1, 1, B(32.75));
            Count("Downloading assets", 3862, 0.04, 1, B(33.35));
            Stage("Starting Minecraft", null, null, B(33.7));
            now.State = InstanceState.Running;
            now.Model.Config.LastPlayed = DateTimeOffset.Now;
            now.Refresh();
            rec.Until(B(34));

            // ------------------------------------------------ 34–: the end (the window recedes)
            Pose("outro", B(34) + 0.1);
            rec.CursorHidden = true;
            rec.Until(B(35.5));
        }

        /// <summary>The interface size reads 200% here (the recording's own); a player's reads 100%.</summary>
        private static void HideScale(Control settings)
        {
            foreach (var t in settings.GetVisualDescendants().OfType<TextBlock>().Where(t => t.Text == "200%"))
                t.Text = "100%";
        }
    }
}
