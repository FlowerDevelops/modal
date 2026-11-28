using System.Collections.ObjectModel;
using Avalonia.Platform.Storage;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Modal.Services;
using Modal.ViewModels.Dialogs;

namespace Modal.ViewModels.Pages;

public sealed partial class LibraryViewModel : PageViewModel
{
    private readonly AppServices _services;

    public LibraryViewModel(AppServices services)
    {
        _services = services;
        services.InstanceStore.All.CollectionChanged += (_, _) => Filter();
        Filter();
    }

    public ObservableCollection<InstanceViewModel> Items { get; } = new();

    [ObservableProperty]
    private string _search = "";

    [ObservableProperty]
    private bool _isEmpty;

    [ObservableProperty]
    private bool _hasNoMatches;

    public int Count => _services.InstanceStore.All.Count;

    /// <summary>Placeholder cards, one per instance about to show (up to 48), while the page warms up.</summary>
    public IReadOnlyList<int> SkeletonCards => Enumerable.Range(0, Math.Clamp(Items.Count, 1, 48)).ToList();

    partial void OnSearchChanged(string value) => Filter();

    public override void OnNavigatedTo()
    {
        foreach (var i in Items) i.Refresh();
    }

    private void Filter()
    {
        var all = _services.InstanceStore.All;
        var query = Search.Trim();
        var matches = all.Where(i => query.Length == 0
                                     || i.Name.Contains(query, StringComparison.CurrentCultureIgnoreCase)
                                     || i.GameVersion.Contains(query, StringComparison.OrdinalIgnoreCase)
                                     || i.LoaderName.Contains(query, StringComparison.OrdinalIgnoreCase))
                         .ToList();

        if (!matches.SequenceEqual(Items))
        {
            Items.Clear();
            foreach (var m in matches) Items.Add(m);
        }

        IsEmpty = all.Count == 0;
        HasNoMatches = !IsEmpty && Items.Count == 0;
        OnPropertyChanged(nameof(Count));
        OnPropertyChanged(nameof(SkeletonCards));
    }

    [RelayCommand]
    private async Task NewInstanceAsync()
    {
        var created = await NewInstanceViewModel.ShowAsync(_services);
        if (created is not null) _services.Navigator?.OpenInstance(created);
    }

    // ------------------------------------------------------------ importing modpacks (.mrpack)

    /// <summary>A modpack file is being dragged over the page: it shows where to let go.</summary>
    [ObservableProperty] private bool _isDropTarget;

    public static bool IsModpackFile(string path) => path.EndsWith(".mrpack", StringComparison.OrdinalIgnoreCase);

    [RelayCommand]
    private async Task ImportAsync()
    {
        var storage = _services.MainWindow?.StorageProvider;
        if (storage is null) return;
        var files = await storage.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Import a modpack",
            AllowMultiple = true,
            FileTypeFilter = new[] { new FilePickerFileType("Modrinth modpack") { Patterns = new[] { "*.mrpack" } } },
        });
        await ImportFilesAsync(files.Select(f => f.TryGetLocalPath()).OfType<string>());
    }

    /// <summary>
    /// Installs each <c>.mrpack</c> as a new instance (several at once, like installs from Discover); each shows up
    /// straight away with its progress. Other files are left alone, with a word about why.
    /// </summary>
    public async Task ImportFilesAsync(IEnumerable<string> paths)
    {
        var list = paths.ToList();
        var packs = list.Where(IsModpackFile).ToList();
        if (packs.Count < list.Count)
            _services.Toasts.Info("Only Modrinth modpacks (.mrpack) can be imported here",
                string.Join(", ", list.Where(p => !IsModpackFile(p)).Select(Path.GetFileName).Take(3)));
        await Task.WhenAll(packs.Select(p => _services.Modpacks.ImportAsync(p)));
    }
}
