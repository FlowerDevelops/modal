using System.Collections.ObjectModel;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Modal.Controls;
using Modal.Core.Worlds;
using Modal.Services;

namespace Modal.ViewModels.Dialogs;

/// <summary>A picture to choose from in the banner editor (a screenshot, or a file picked from the PC).</summary>
public sealed partial class PictureChoice(string path, string label) : ObservableObject
{
    public string Path { get; } = path;
    public string Label { get; } = label;

    [ObservableProperty] private bool _isSelected;
}

/// <summary>
/// Sets a world's banner: pick a screenshot (or any picture), frame the part to show, and see the card's header as it
/// will look. Opened from a world card it edits that world; opened from a screenshot it asks which world.
/// </summary>
public sealed partial class BannerEditorViewModel : DialogViewModel
{
    /// <summary>The banner's shape (width ÷ height). Cards show it a little wider or narrower depending on the window.</summary>
    public const double BannerAspect = 3;

    private const int MaxPictures = 80;
    private const int OutputWidth = 1500;

    private readonly AppServices _services;
    private List<Screenshot> _screenshots = new();
    private int _loadId;

    private BannerEditorViewModel(AppServices services, IReadOnlyList<WorldEntry> worlds, WorldEntry? world, string? picture)
    {
        _services = services;
        Worlds = worlds;
        CanPickWorld = world is null;
        _selectedWorld = world ?? PreferredWorld(worlds, picture);
        _initialPicture = picture;
    }

    private readonly string? _initialPicture;

    /// <summary>Opens the editor for a world (its card's "Change banner"), or for a screenshot (asks which world).</summary>
    public static async Task ShowAsync(AppServices services, WorldEntry? world, string? picture = null)
    {
        var worlds = await WorldCatalog.LoadAsync(services.InstanceStore.All);
        if (worlds.Count == 0)
        {
            services.Toasts.Info("No worlds yet", "Play an instance and create a world first, then give it a banner.");
            return;
        }
        // The card's entry may be an older reading of the same world: use the fresh one.
        var match = world is null ? null : worlds.FirstOrDefault(w => w.World.Path == world.World.Path) ?? world;
        await services.Dialogs.ShowAsync(new BannerEditorViewModel(services, worlds, match, picture));
    }

    /// <summary>For a screenshot: the most recently played world of the instance it was taken in.</summary>
    private static WorldEntry PreferredWorld(IReadOnlyList<WorldEntry> worlds, string? picture)
    {
        if (picture is not null)
        {
            var folder = System.IO.Path.GetDirectoryName(System.IO.Path.GetDirectoryName(picture));
            var inInstance = worlds.FirstOrDefault(w => string.Equals(w.Instance.Model.GameDirectory, folder, StringComparison.OrdinalIgnoreCase));
            if (inInstance is not null) return inInstance;
        }
        return worlds[0];
    }

    public IReadOnlyList<WorldEntry> Worlds { get; }

    /// <summary>Opened from a screenshot, the world is chosen here.</summary>
    public bool CanPickWorld { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(WorldName), nameof(Subtitle), nameof(HasExisting), nameof(PicturesTitle), nameof(WorldIconPath))]
    private WorldEntry _selectedWorld;

    public string WorldName => SelectedWorld.World.Name;
    public string? WorldIconPath => SelectedWorld.World.IconPath;
    public string Subtitle => $"Pick a screenshot and the part of it to show on {SelectedWorld.World.Name}'s card.";

    public bool HasExisting => _services.Banners.Get(SelectedWorld.Instance.Model.Id, SelectedWorld.World.Folder) is not null;

    partial void OnSelectedWorldChanged(WorldEntry value)
    {
        FillPictures();
        _ = RestoreAsync();
    }

    // ------------------------------------------------------------ pictures

    public ObservableCollection<PictureChoice> Pictures { get; } = new();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PicturesTitle))]
    private bool _allInstances;

    public string PicturesTitle => AllInstances ? "Screenshots from every instance" : $"Screenshots from {SelectedWorld.Instance.Name}";

    public bool HasPictures => Pictures.Count > 0;
    public string NoPicturesText => AllInstances
        ? "No screenshots yet. Press F2 in the game to take one, or choose a picture file."
        : $"No screenshots in {SelectedWorld.Instance.Name} yet. Show every instance's, or choose a picture file.";

    partial void OnAllInstancesChanged(bool value) => FillPictures();

    public override void OnOpened() => _ = OpenAsync();

    private async Task OpenAsync()
    {
        _screenshots = await Task.Run(() => ScreenshotLibrary.List(_services.InstanceStore.All.Select(i => i.Model)).ToList());
        // With nothing in this instance, start with everyone's.
        if (!_screenshots.Any(s => s.Instance == SelectedWorld.Instance.Model) && _screenshots.Count > 0) AllInstances = true;
        FillPictures();
        await RestoreAsync();
    }

    private void FillPictures()
    {
        var selected = ImagePath;
        Pictures.Clear();
        var list = AllInstances ? _screenshots : _screenshots.Where(s => s.Instance == SelectedWorld.Instance.Model);
        foreach (var s in list.Take(MaxPictures))
        {
            var label = (AllInstances ? s.Instance.Config.Name + " · " : "") + s.Taken.ToString("d MMM yyyy, HH:mm");
            Pictures.Add(new PictureChoice(s.Path, label) { IsSelected = s.Path == selected });
        }
        OnPropertyChanged(nameof(HasPictures));
        OnPropertyChanged(nameof(NoPicturesText));
    }

    /// <summary>Shows the world's banner as it was made (its picture and frame), or a fresh start with a screenshot.</summary>
    private async Task RestoreAsync()
    {
        var banner = _services.Banners.Get(SelectedWorld.Instance.Model.Id, SelectedWorld.World.Folder);
        if (_initialPicture is not null && ImagePath is null)
        {
            await LoadPictureAsync(_initialPicture, null);
        }
        else if (banner?.Source is { } source && File.Exists(source))
        {
            await LoadPictureAsync(source, new Rect(banner.X, banner.Y, banner.Width, banner.Height));
        }
        else if (ImagePath is null)
        {
            var first = Pictures.FirstOrDefault()?.Path;
            if (first is not null) await LoadPictureAsync(first, null);
        }
    }

    [RelayCommand]
    private Task PickAsync(PictureChoice choice) => LoadPictureAsync(choice.Path, null);

    [RelayCommand]
    private async Task ChooseFileAsync()
    {
        if (_services.MainWindow?.StorageProvider is not { } storage) return;
        var files = await storage.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Choose a picture for the banner",
            AllowMultiple = false,
            FileTypeFilter = new[] { new FilePickerFileType("Pictures") { Patterns = new[] { "*.png", "*.jpg", "*.jpeg", "*.webp", "*.bmp" } } },
        });
        if (files.Count > 0 && files[0].TryGetLocalPath() is { } path) await LoadPictureAsync(path, null);
    }

    // ------------------------------------------------------------ the picture and its frame

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSource), nameof(SizeText))]
    private Bitmap? _source;

    [ObservableProperty] private string? _imagePath;
    [ObservableProperty] private bool _isLoading;
    [ObservableProperty] private string? _error;

    public bool HasSource => Source is not null;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SizeText))]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    private Rect _crop = new(0, 0, 1, 1);

    /// <summary>The header of the world's card, as the frame makes it.</summary>
    [ObservableProperty] private IImage? _preview;

    /// <summary>"1200 × 400 px from the screenshot".</summary>
    public string SizeText => Source is { } s
        ? $"{(int)(Crop.Width * s.PixelSize.Width)} × {(int)(Crop.Height * s.PixelSize.Height)} px of {s.PixelSize.Width} × {s.PixelSize.Height}"
        : "";

    partial void OnCropChanged(Rect value) => UpdatePreview();

    private async Task LoadPictureAsync(string path, Rect? crop)
    {
        var id = ++_loadId;
        IsLoading = true;
        Error = null;
        try
        {
            var bitmap = await Task.Run(() =>
            {
                using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                return new Bitmap(stream);
            });
            if (id != _loadId)
            {
                bitmap.Dispose();
                return;
            }
            var old = Source;
            ImagePath = path;
            Source = bitmap;
            Crop = crop is { Width: > 0, Height: > 0 } c ? c : CropBox.Fit(bitmap.PixelSize, BannerAspect);
            UpdatePreview();
            old?.Dispose();
            foreach (var p in Pictures) p.IsSelected = p.Path == path;
        }
        catch (Exception)
        {
            if (id == _loadId) Error = "Couldn't open that picture. Try another one.";
        }
        finally
        {
            if (id == _loadId) IsLoading = false;
        }
    }

    private void UpdatePreview()
    {
        if (Source is not { } s)
        {
            Preview = null;
            return;
        }
        Preview = new CroppedBitmap(s, PixelCrop(s));
    }

    private PixelRect PixelCrop(Bitmap s)
    {
        var x = (int)Math.Round(Crop.X * s.PixelSize.Width);
        var y = (int)Math.Round(Crop.Y * s.PixelSize.Height);
        var w = Math.Max(1, Math.Min(s.PixelSize.Width - x, (int)Math.Round(Crop.Width * s.PixelSize.Width)));
        var h = Math.Max(1, Math.Min(s.PixelSize.Height - y, (int)Math.Round(Crop.Height * s.PixelSize.Height)));
        return new PixelRect(x, y, w, h);
    }

    [RelayCommand]
    private void Center()
    {
        if (Source is { } s) Crop = CropBox.Fit(s.PixelSize, BannerAspect);
    }

    // ------------------------------------------------------------ saving

    private bool CanSave() => Source is not null;

    [RelayCommand(CanExecute = nameof(CanSave))]
    private void Save()
    {
        if (Source is not { } source) return;
        var world = SelectedWorld;
        try
        {
            // The chosen part, at up to 1500 px wide (enough for a card on a large screen), as its own file.
            var crop = PixelCrop(source);
            var width = Math.Min(OutputWidth, crop.Width);
            var height = Math.Max(1, (int)Math.Round(width / BannerAspect));
            var path = _services.Banners.NewImagePath(world.Instance.Model.Id, world.World.Folder);
            using (var target = new RenderTargetBitmap(new PixelSize(width, height)))
            {
                using (var ctx = target.CreateDrawingContext())
                    ctx.DrawImage(source, new Rect(crop.X, crop.Y, crop.Width, crop.Height), new Rect(0, 0, width, height));
                target.Save(path);
            }
            _services.Banners.Set(world.Instance.Model.Id, world.World.Folder, path, ImagePath, Crop.X, Crop.Y, Crop.Width, Crop.Height);
            _services.Toasts.Success($"{world.World.Name} has a new banner", "It's on the world's card on Home.");
            Close(true);
        }
        catch (Exception ex)
        {
            Error = "Couldn't save the banner: " + ex.Message;
        }
    }

    [RelayCommand]
    private void Remove()
    {
        _services.Banners.Remove(SelectedWorld.Instance.Model.Id, SelectedWorld.World.Folder);
        _services.Toasts.Info($"Removed {SelectedWorld.World.Name}'s banner", "The card shows the world's icon again.");
        Close(false);
    }

    [RelayCommand]
    private void Cancel() => Close();

    public override void OnClosed()
    {
        ++_loadId;
        // The preview still points at the picture until the view lets go of it; dropping it is enough.
        Preview = null;
    }
}
