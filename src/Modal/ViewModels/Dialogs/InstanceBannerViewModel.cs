using System.Collections.ObjectModel;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Modal.Controls;
using Modal.Core.Worlds;
using Modal.Services;

namespace Modal.ViewModels.Dialogs;

/// <summary>
/// Sets an instance's banner: pick a screenshot and frame the part to show. It replaces the modpack's banner, if the
/// instance has one; removing it goes back to that.
/// </summary>
public sealed partial class InstanceBannerViewModel : DialogViewModel
{
    /// <summary>The banner's shape (width ÷ height). The page shows it a little wider or narrower depending on the window.</summary>
    public const double BannerAspect = 6;

    private const int MaxPictures = 80;
    private const int OutputWidth = 1800;

    private readonly AppServices _services;
    private readonly InstanceViewModel _instance;
    private readonly string? _initialPicture;
    private List<Screenshot> _screenshots = new();
    private int _loadId;

    private InstanceBannerViewModel(AppServices services, InstanceViewModel instance, string? picture)
    {
        _services = services;
        _instance = instance;
        _initialPicture = picture;
    }

    /// <summary>Opens the editor for an instance, starting from a screenshot if one is given.</summary>
    public static Task ShowAsync(AppServices services, InstanceViewModel instance, string? picture = null) =>
        services.Dialogs.ShowAsync(new InstanceBannerViewModel(services, instance, picture));

    public string Subtitle => $"Pick a screenshot or a picture, and the part of it to show at the top of {_instance.Name}'s page.";

    public bool HasExisting => _instance.Model.BannerPath is not null;

    // ------------------------------------------------------------ pictures

    public ObservableCollection<PictureChoice> Pictures { get; } = new();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PicturesTitle))]
    private bool _allInstances;

    public string PicturesTitle => AllInstances ? "Screenshots from every instance" : $"Screenshots from {_instance.Name}";

    public bool HasPictures => Pictures.Count > 0;
    public string NoPicturesText => AllInstances
        ? "No screenshots yet. Press F2 in the game to take one."
        : $"No screenshots in {_instance.Name} yet. Press F2 in the game to take one, or show every instance's.";

    partial void OnAllInstancesChanged(bool value) => FillPictures();

    public override void OnOpened() => _ = OpenAsync();

    private async Task OpenAsync()
    {
        _screenshots = await Task.Run(() => ScreenshotLibrary.List(_services.InstanceStore.All.Select(i => i.Model)).ToList());
        // With nothing in this instance, or a picture from another one, start with everyone's.
        if (_screenshots.Count > 0 && (!_screenshots.Any(IsOwn) || (_initialPicture is not null && !_screenshots.Any(s => IsOwn(s) && s.Path == _initialPicture))))
            AllInstances = true;
        FillPictures();
        if ((_initialPicture ?? Pictures.FirstOrDefault()?.Path) is { } first) await LoadPictureAsync(first);
    }

    private bool IsOwn(Screenshot shot) => shot.Instance == _instance.Model;

    private void FillPictures()
    {
        Pictures.Clear();
        foreach (var s in (AllInstances ? _screenshots : _screenshots.Where(IsOwn)).Take(MaxPictures))
        {
            var label = (AllInstances ? s.Instance.Config.Name + " · " : "") + s.Taken.ToString("d MMM yyyy, HH:mm");
            Pictures.Add(new PictureChoice(s.Path, label) { IsSelected = s.Path == ImagePath });
        }
        OnPropertyChanged(nameof(HasPictures));
        OnPropertyChanged(nameof(NoPicturesText));
    }

    [RelayCommand]
    private Task PickAsync(PictureChoice choice) => LoadPictureAsync(choice.Path);

    /// <summary>Any picture on the PC instead of a screenshot.</summary>
    [RelayCommand]
    private async Task ChooseFileAsync()
    {
        if (_services.MainWindow?.StorageProvider is not { } storage) return;
        var files = await storage.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Choose a picture for " + _instance.Name + "'s banner",
            AllowMultiple = false,
            FileTypeFilter = new[] { new FilePickerFileType("Pictures") { Patterns = new[] { "*.png", "*.jpg", "*.jpeg", "*.webp", "*.bmp" } } },
        });
        if (files.Count > 0 && files[0].TryGetLocalPath() is { } path) await LoadPictureAsync(path);
    }

    // ------------------------------------------------------------ the picture and its frame

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSource))]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    private Bitmap? _source;

    [ObservableProperty] private string? _imagePath;
    [ObservableProperty] private bool _isLoading;
    [ObservableProperty] private string? _error;
    [ObservableProperty] private Rect _crop = new(0, 0, 1, 1);

    public bool HasSource => Source is not null;

    private async Task LoadPictureAsync(string path)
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
            Crop = CropBox.Fit(bitmap.PixelSize, BannerAspect);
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
    private async Task SaveAsync()
    {
        if (Source is not { } source) return;
        try
        {
            // The chosen part, at up to 1800 px wide (enough for the page on a large screen), as its own file, so the
            // banner survives the screenshot being deleted.
            var crop = PixelCrop(source);
            var width = Math.Min(OutputWidth, crop.Width);
            var height = Math.Max(1, (int)Math.Round(width / BannerAspect));
            var path = _instance.Model.NewBannerPath();
            using (var target = new RenderTargetBitmap(new PixelSize(width, height)))
            {
                using (var ctx = target.CreateDrawingContext())
                    ctx.DrawImage(source, new Rect(crop.X, crop.Y, crop.Width, crop.Height), new Rect(0, 0, width, height));
                target.Save(path);
            }
            _instance.Model.SetBanner(path);
            _services.Instances.Save(_instance.Model);
            await ApplyAsync();
            _services.Toasts.Success($"{_instance.Name} has a new banner", "It's at the top of the instance's page and on Home.");
            Close(true);
        }
        catch (Exception ex)
        {
            Error = "Couldn't save the banner: " + ex.Message;
        }
    }

    [RelayCommand]
    private async Task RemoveAsync()
    {
        _instance.Model.ClearBanner();
        _services.Instances.Save(_instance.Model);
        await ApplyAsync();
        _services.Toasts.Info($"Removed {_instance.Name}'s banner", _instance.HasBanner ? "It shows its modpack's banner again." : "It has no banner now.");
        Close(false);
    }

    private async Task ApplyAsync()
    {
        await _instance.LoadBannerAsync();
        _services.InstanceStore.NotifyChanged();
    }

    [RelayCommand]
    private void Cancel() => Close();

    public override void OnClosed() => ++_loadId;
}
