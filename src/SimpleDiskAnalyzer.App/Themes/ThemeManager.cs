using System.Windows;
using System.Windows.Media;

namespace SimpleDiskAnalyzer.App.Themes;

public enum AccentSeed
{
    Violet,
    Ocean,
    Teal,
    Terracotta
}

public static class ThemeManager
{
    private static ResourceDictionary? _activeColorDict;

    public static bool IsDarkMode { get; private set; }
    public static AccentSeed CurrentAccent { get; private set; } = AccentSeed.Violet;

    public static void ApplyTheme(bool isDarkMode, AccentSeed accent)
    {
        IsDarkMode = isDarkMode;
        CurrentAccent = accent;

        var app = Application.Current;
        if (app is null)
        {
            return;
        }

        string uri = isDarkMode
            ? "pack://application:,,,/Themes/Material3Dark.xaml"
            : "pack://application:,,,/Themes/Material3Light.xaml";

        var newDict = new ResourceDictionary { Source = new Uri(uri, UriKind.Absolute) };
        ApplyAccentOverrides(newDict, isDarkMode, accent);

        var merged = app.Resources.MergedDictionaries;
        for (int i = merged.Count - 1; i >= 0; i--)
        {
            ResourceDictionary existing = merged[i];
            string? src = existing.Source?.OriginalString;
            if (ReferenceEquals(existing, _activeColorDict) ||
                (src is not null && (src.Contains("Material3Light.xaml", StringComparison.OrdinalIgnoreCase) ||
                                     src.Contains("Material3Dark.xaml", StringComparison.OrdinalIgnoreCase))))
            {
                merged.RemoveAt(i);
            }
        }

        merged.Insert(0, newDict);
        _activeColorDict = newDict;
    }

    private static void ApplyAccentOverrides(ResourceDictionary dict, bool dark, AccentSeed accent)
    {
        if (accent == AccentSeed.Violet)
        {
            return; // Default in XAML
        }

        (Color primary, Color onPrimary, Color container, Color onContainer, Color secContainer, Color onSecContainer) =
            (accent, dark) switch
            {
                (AccentSeed.Ocean, false) => (
                    Color.FromRgb(0x0B, 0x57, 0xD0),
                    Colors.White,
                    Color.FromRgb(0xD3, 0xE3, 0xFD),
                    Color.FromRgb(0x04, 0x1E, 0x49),
                    Color.FromRgb(0xC2, 0xE7, 0xFF),
                    Color.FromRgb(0x00, 0x1D, 0x35)),
                (AccentSeed.Ocean, true) => (
                    Color.FromRgb(0xA8, 0xC7, 0xFA),
                    Color.FromRgb(0x06, 0x2E, 0x6F),
                    Color.FromRgb(0x08, 0x42, 0xA0),
                    Color.FromRgb(0xD3, 0xE3, 0xFD),
                    Color.FromRgb(0x00, 0x4A, 0x77),
                    Color.FromRgb(0xC2, 0xE7, 0xFF)),
                (AccentSeed.Teal, false) => (
                    Color.FromRgb(0x00, 0x6A, 0x60),
                    Colors.White,
                    Color.FromRgb(0x9E, 0xF2, 0xE4),
                    Color.FromRgb(0x00, 0x20, 0x1C),
                    Color.FromRgb(0xCC, 0xE8, 0xE2),
                    Color.FromRgb(0x05, 0x20, 0x1C)),
                (AccentSeed.Teal, true) => (
                    Color.FromRgb(0x82, 0xD5, 0xC8),
                    Color.FromRgb(0x00, 0x37, 0x31),
                    Color.FromRgb(0x00, 0x50, 0x48),
                    Color.FromRgb(0x9E, 0xF2, 0xE4),
                    Color.FromRgb(0x33, 0x4B, 0x47),
                    Color.FromRgb(0xCC, 0xE8, 0xE2)),
                (AccentSeed.Terracotta, false) => (
                    Color.FromRgb(0x9C, 0x41, 0x28),
                    Colors.White,
                    Color.FromRgb(0xFF, 0xDB, 0xD1),
                    Color.FromRgb(0x3A, 0x0B, 0x01),
                    Color.FromRgb(0xF5, 0xDD, 0xD6),
                    Color.FromRgb(0x2C, 0x15, 0x0F)),
                (AccentSeed.Terracotta, true) => (
                    Color.FromRgb(0xFF, 0xB5, 0xA0),
                    Color.FromRgb(0x5E, 0x17, 0x03),
                    Color.FromRgb(0x7D, 0x2B, 0x14),
                    Color.FromRgb(0xFF, 0xDB, 0xD1),
                    Color.FromRgb(0x5D, 0x3F, 0x37),
                    Color.FromRgb(0xF5, 0xDD, 0xD6)),
                _ => throw new ArgumentOutOfRangeException(nameof(accent))
            };

        dict["M3PrimaryColor"] = primary;
        dict["M3OnPrimaryColor"] = onPrimary;
        dict["M3PrimaryContainerColor"] = container;
        dict["M3OnPrimaryContainerColor"] = onContainer;
        dict["M3SecondaryContainerColor"] = secContainer;
        dict["M3OnSecondaryContainerColor"] = onSecContainer;

        dict["M3Primary"] = new SolidColorBrush(primary);
        dict["M3OnPrimary"] = new SolidColorBrush(onPrimary);
        dict["M3PrimaryContainer"] = new SolidColorBrush(container);
        dict["M3OnPrimaryContainer"] = new SolidColorBrush(onContainer);
        dict["M3SecondaryContainer"] = new SolidColorBrush(secContainer);
        dict["M3OnSecondaryContainer"] = new SolidColorBrush(onSecContainer);
    }
}
