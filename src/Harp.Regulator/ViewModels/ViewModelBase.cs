using System;
using System.Reactive.Linq;
using Avalonia;
using Avalonia.Platform;
using Avalonia.Styling;
using ReactiveUI.Binding.Reactive;
using ReactiveUI.Reactive;
using ReactiveUI.SourceGenerators;

namespace Harp.Regulator.ViewModels;

internal partial class ViewModelBase : ReactiveObject
{
    [Reactive] public partial bool IsDarkMode { get; set; }

    public ViewModelBase()
    {
        // Get the current theme on Application.Current!.RequestedTheme
        var currentTheme = Application.Current!.RequestedThemeVariant;
        IsDarkMode = currentTheme == ThemeVariant.Dark ||
                     (currentTheme == ThemeVariant.Default && IsSystemInDarkMode());

        // Subscribe to changes in IsDarkMode
        this.WhenAnyValue(x => x.IsDarkMode)
            .Skip(1) // Skip the initial value to avoid unnecessary theme change on initialization
            .Subscribe(isDarkMode => Application.Current!.RequestedThemeVariant = isDarkMode ? ThemeVariant.Dark : ThemeVariant.Light);
    }

    private static bool IsSystemInDarkMode()
    {
        // detect using avalonia if system is in dark mode
        var colors = Application.Current!.PlatformSettings!.GetColorValues();
        return colors.ThemeVariant == PlatformThemeVariant.Dark;
    }
}
