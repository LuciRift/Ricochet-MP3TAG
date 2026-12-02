using Microsoft.UI.Xaml;
using Windows.Storage.Pickers;

namespace Ricochet.Mp3Tag.Services;

/// <summary>
/// The Windows file and folder pickers, tied to the window. An unpackaged app
/// has to hand each picker its window handle or it throws.
/// </summary>
public sealed class Pickers(Window window)
{
    private T Init<T>(T picker)
    {
        WinRT.Interop.InitializeWithWindow.Initialize(picker!, WinRT.Interop.WindowNative.GetWindowHandle(window));
        return picker;
    }

    public async Task<string?> FolderAsync()
    {
        var picker = Init(new FolderPicker { SuggestedStartLocation = PickerLocationId.MusicLibrary });
        picker.FileTypeFilter.Add("*");
        var folder = await picker.PickSingleFolderAsync();
        return folder?.Path;
    }

    public async Task<string?> OpenFileAsync(IReadOnlyList<string> extensions)
    {
        var picker = Init(new FileOpenPicker { SuggestedStartLocation = PickerLocationId.MusicLibrary });
        foreach (var e in extensions) picker.FileTypeFilter.Add(e);
        if (extensions.Count == 0) picker.FileTypeFilter.Add("*");
        var file = await picker.PickSingleFileAsync();
        return file?.Path;
    }

    public async Task<IReadOnlyList<string>> OpenFilesAsync(IReadOnlyList<string> extensions)
    {
        var picker = Init(new FileOpenPicker { SuggestedStartLocation = PickerLocationId.MusicLibrary });
        foreach (var e in extensions) picker.FileTypeFilter.Add(e);
        if (extensions.Count == 0) picker.FileTypeFilter.Add("*");
        var files = await picker.PickMultipleFilesAsync();
        return files.Select(f => f.Path).ToList();
    }

    /// <summary>Asks where to save; the type list comes from the suggested
    /// name's extension.</summary>
    public async Task<string?> SaveFileAsync(string suggestedName, string? folder = null)
    {
        var picker = Init(new FileSavePicker { SuggestedStartLocation = PickerLocationId.MusicLibrary });
        var ext = Path.GetExtension(suggestedName);
        if (string.IsNullOrEmpty(ext)) ext = ".txt";
        picker.FileTypeChoices.Add(ext.TrimStart('.').ToUpperInvariant() + " file", [ext]);
        picker.SuggestedFileName = Path.GetFileNameWithoutExtension(suggestedName);
        var file = await picker.PickSaveFileAsync();
        return file?.Path;
    }
}
