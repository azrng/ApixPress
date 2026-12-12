using ApixPress.App.Services.Implementations;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ApixPress.App.ViewModels;

public sealed record BackgroundPresetOption(string Id, string DisplayName);

public sealed partial class BackgroundSettingsViewModel : ObservableObject, IDisposable
{
    private readonly Func<Task<string?>> _chooseAsync;
    private readonly Func<string, Task<Bitmap?>>? _loadAsync;
    private readonly Func<string, int, bool, Task<bool>>? _saveAsync;
    private readonly Action<string>? _cleanup;
    private readonly SemaphoreSlim _saveGate = new(1, 1);
    private string _selectedId = string.Empty;
    private string _savedId = string.Empty;
    private int _selectionRevision;
    private int _saveRevision;
    private bool _loadingSettings;
    private bool _disposed;

    internal BackgroundSettingsViewModel(Func<Task<string?>> chooseAsync,
        Func<string, Task<Bitmap?>>? loadAsync = null, Func<string, int, bool, Task<bool>>? saveAsync = null,
        Action<string>? cleanup = null, IReadOnlyList<BackgroundPresetOption>? presets = null)
    {
        _chooseAsync = chooseAsync;
        _loadAsync = loadAsync;
        _saveAsync = saveAsync;
        _cleanup = cleanup;
        Presets = presets ?? [];
    }

    public IReadOnlyList<BackgroundPresetOption> Presets { get; }
    public bool HasPresetChoices => Presets.Count > 0;

    [ObservableProperty]
    private BackgroundPresetOption? selectedPreset;

    partial void OnSelectedPresetChanged(BackgroundPresetOption? value)
    {
        if (value is not null && (!HasImage || value.Id != _selectedId) && !_disposed)
            _ = SelectPresetAsync(value.Id);
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasAdditionalPageBackground), nameof(CanReset))]
    private bool hasImage;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasAdditionalPageBackground))]
    private bool showOnAdditionalPages;

    [ObservableProperty]
    private Bitmap? image;

    [ObservableProperty]
    private string imageStatus = "未选择图片";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(OverlayOpacity))]
    [NotifyPropertyChangedFor(nameof(OverlayText))]
    private double overlayPercent = 75;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanReset))]
    private bool isLoading;

    [ObservableProperty]
    private string error = string.Empty;

    [ObservableProperty]
    private bool hasSaveError;

    public double OverlayOpacity => OverlayPercent / 100;
    public string OverlayText => $"{OverlayPercent:0}%";

    public bool HasAdditionalPageBackground => ShowOnAdditionalPages && HasImage;
    public bool CanReset => HasImage || IsLoading || _selectedId.Length > 0;

    internal async Task LoadAsync(string? id, int overlay, bool showOnAdditionalPages = false)
    {
        if (_disposed) return;
        _savedId = id ?? string.Empty;
        _selectedId = _savedId;
        OnPropertyChanged(nameof(CanReset));
        _loadingSettings = true;
        OverlayPercent = overlay is >= 50 and <= 90 ? overlay : 75;
        ShowOnAdditionalPages = showOnAdditionalPages;
        _loadingSettings = false;
        if (!string.IsNullOrEmpty(id))
            await ApplyAsync(id, save: false);
    }

    partial void OnOverlayPercentChanged(double value)
    {
        if (!_disposed && !_loadingSettings && HasImage)
            _ = SaveAsync();
    }

    partial void OnShowOnAdditionalPagesChanged(bool value)
    {
        if (!_disposed && !_loadingSettings)
            _ = SaveAsync();
    }

    [RelayCommand]
    private async Task ChooseAsync()
    {
        if (_disposed) return;
        var revision = ++_selectionRevision;
        Error = string.Empty;
        IsLoading = true;
        try
        {
            var selected = await _chooseAsync();
            if (selected is not null && revision == _selectionRevision)
                await ApplyAsync(selected, save: true, revision);
            else if (selected is not null)
                _cleanup?.Invoke(selected);
        }
        catch (InvalidDataException exception)
        {
            if (revision == _selectionRevision)
                Error = exception.Message;
        }
        catch (Exception)
        {
            if (revision == _selectionRevision)
                Error = "无法读取图片，请选择有效的 PNG、JPEG 或 WebP 图片。";
        }
        finally
        {
            if (revision == _selectionRevision)
                IsLoading = false;
        }
    }

    [RelayCommand]
    private Task SelectPresetAsync() => SelectPresetAsync(BackgroundImageStore.PresetId);

    private async Task SelectPresetAsync(string id)
    {
        if (_disposed) return;
        var revision = ++_selectionRevision;
        IsLoading = true;
        try { await ApplyAsync(id, save: true, revision); }
        finally { if (revision == _selectionRevision) IsLoading = false; }
    }

    private async Task ApplyAsync(string selected, bool save, int? revision = null)
    {
        var currentRevision = revision ?? ++_selectionRevision;
        try
        {
            var bitmap = _loadAsync is null ? null : await _loadAsync(selected);
            if (currentRevision != _selectionRevision)
            {
                bitmap?.Dispose();
                if (save && selected != _savedId && selected != _selectedId)
                    _cleanup?.Invoke(selected);
                return;
            }
            var previous = Image;
            Image = bitmap;
            _selectedId = selected;
            HasImage = true;
            SelectedPreset = Presets.FirstOrDefault(preset => preset.Id == selected);
            ImageStatus = SelectedPreset?.DisplayName ?? (selected == BackgroundImageStore.PresetId ? "内置背景" : "已选择自定义图片");
            Error = string.Empty;
            previous?.Dispose();
            if (save) await SaveAsync();
        }
        catch (Exception)
        {
            if (save && selected != _savedId && selected != _selectedId)
                _cleanup?.Invoke(selected);
            if (currentRevision == _selectionRevision)
            {
                Error = "无法读取背景图片，请重新选择。";
                SelectedPreset = HasImage ? Presets.FirstOrDefault(preset => preset.Id == _selectedId) : null;
            }
        }
    }

    [RelayCommand]
    private void Reset()
    {
        if (_disposed) return;
        ++_selectionRevision;
        IsLoading = false;
        HasImage = false;
        var previous = Image;
        Image = null;
        previous?.Dispose();
        _selectedId = string.Empty;
        SelectedPreset = null;
        ImageStatus = "未选择图片";
        Error = string.Empty;
        OnPropertyChanged(nameof(CanReset));
        _ = SaveAsync();
    }

    [RelayCommand]
    private async Task SaveAsync()
    {
        if (_disposed || _saveAsync is null) return;
        var revision = ++_saveRevision;
        var id = _selectedId;
        var overlay = (int)Math.Round(OverlayPercent);
        var showOnAdditionalPages = ShowOnAdditionalPages;
        await _saveGate.WaitAsync();
        try
        {
            var saved = await _saveAsync(id, overlay, showOnAdditionalPages);
            if (saved)
            {
                var previous = _savedId;
                _savedId = id;
                if (previous != id && previous != _selectedId)
                    _cleanup?.Invoke(previous);
            }
            else if (revision != _saveRevision && id != _savedId && id != _selectedId)
                _cleanup?.Invoke(id);
            if (!_disposed && revision == _saveRevision) HasSaveError = !saved;
        }
        catch (Exception)
        {
            if (!_disposed && revision == _saveRevision) HasSaveError = true;
        }
        finally { _saveGate.Release(); }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        ++_selectionRevision;
        HasImage = false;
        var previous = Image;
        Image = null;
        previous?.Dispose();
        _ = DisposeSaveGateAsync();
    }

    private async Task DisposeSaveGateAsync()
    {
        // 已排队的写入必须完成后才能释放锁。
        await _saveGate.WaitAsync();
        _saveGate.Release();
        _saveGate.Dispose();
    }
}
