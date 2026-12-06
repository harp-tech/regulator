using System;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Harp.Regulator.ViewModels;

namespace Harp.Regulator.Views;

internal partial class MainView : UserControl
{
    public MainView()
    {
        InitializeComponent();
    }

    private async void OnAboutClick(object? sender, RoutedEventArgs e)
    {
        if (TopLevel.GetTopLevel(this) is not Window owner)
            return;

        var about = new About { DataContext = new AboutViewModel() };
        await about.ShowDialog(owner);
    }

    private async void OnChooseFirmwareFileClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not MainViewModel { SelectedPort: { } port })
            return;

        var path = await PickFirmwareFileAsync();
        if (path is not null)
            port.SelectFirmwareFile(path);
    }

    private async void OnLoadFirmwareFileClick(object? sender, RoutedEventArgs e)
    {
        if (sender is not MenuItem { DataContext: ComPortViewModel port } || DataContext is not MainViewModel main)
            return;

        var path = await PickFirmwareFileAsync();
        if (path is null)
            return;

        main.ShowFirmwareMode.Execute().Subscribe();
        await main.SelectPortAsync(port);
        port.SelectFirmwareFile(path);
    }

    private async Task<string?> PickFirmwareFileAsync()
    {
        var storage = TopLevel.GetTopLevel(this)?.StorageProvider;
        if (storage is null)
            return null;

        var files = await storage.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Choose a firmware image",
            AllowMultiple = false,
            FileTypeFilter = [new FilePickerFileType("Firmware images") { Patterns = ["*.hex", "*.uf2"] }]
        });
        return files.Count > 0 ? files[0].TryGetLocalPath() : null;
    }

    private async void OnCopyPortClick(object? sender, RoutedEventArgs e)
    {
        if (sender is not MenuItem { DataContext: ComPortViewModel port })
            return;

        var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
        if (clipboard is null)
            return;

        await clipboard.SetTextAsync(port.ToString());
    }
}
