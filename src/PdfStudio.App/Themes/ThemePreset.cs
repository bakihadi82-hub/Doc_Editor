using System.Text.Json;
using System.Text.Json.Serialization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Styling;
using CommunityToolkit.Mvvm.ComponentModel;
using PdfStudio.Core.Formats;
using SkiaSharp;

namespace PdfStudio.App.Themes;

public sealed record ThemePreset(
    string Id,
    string Name,
    string CategoryLabel,
    bool IsDark,
    string AppChromeHex,
    string RibbonSurfaceHex,
    string DeskCanvasHex,
    string PaperSurfaceHex,
    string PanelSurfaceHex,
    string StatusBarHex,
    string RulerBackgroundHex,
    string RulerActiveMarginHex,
    string HairlineBorderHex,
    string InputBorderHex,
    string TextPrimaryHex,
    string TextSecondaryHex,
    string TextDisabledHex,
    string ControlHoverHex,
    string ControlPressedHex,
    string ControlCheckedHex,
    string ControlCheckedBorderHex,
    string AccentHex,
    string AccentHoverHex,
    string AccentTextHex,
    string WarningBannerHex,
    string DangerHex,
    string PageBorderHex,
    string PageShadowHex,
    string BackstageRailHex)
{
    public SKColor PageBorderSkColor => ParseSkColor(PageBorderHex);
    public SKColor PageShadowSkColor => ParseSkColor(PageShadowHex);

    private static SKColor ParseSkColor(string hex)
    {
        var c = Color.Parse(hex);
        return new SKColor(c.R, c.G, c.B, c.A);
    }
}

public sealed partial class ThemeOptionViewModel : ObservableObject
{
    public ThemeOptionViewModel(ThemePreset preset)
    {
        Preset = preset;
    }

    public ThemePreset Preset { get; }
    public string Id => Preset.Id;
    public string Name => Preset.Name;
    public string CategoryLabel => Preset.CategoryLabel;
    public bool IsDark => Preset.IsDark;
    public IBrush DeskBrush => new SolidColorBrush(Color.Parse(Preset.DeskCanvasHex));
    public IBrush ChromeBrush => new SolidColorBrush(Color.Parse(Preset.AppChromeHex));
    public IBrush RibbonBrush => new SolidColorBrush(Color.Parse(Preset.RibbonSurfaceHex));
    public IBrush AccentBrush => new SolidColorBrush(Color.Parse(Preset.AccentHex));
    public IBrush BorderBrush => new SolidColorBrush(Color.Parse(Preset.HairlineBorderHex));

    [ObservableProperty]
    private bool _isSelected;
}

public sealed record RecentFileEntry(
    string FilePath,
    string FileName,
    string ParentFolder,
    string LastOpenedDisplay,
    int PageCount = 0,
    string? MetadataSummary = null,
    bool IsPinned = false)
{
    public string PageCountLabel => PageCount == 1 ? "1 page" : $"{PageCount} pages";

    [JsonIgnore]
    public string FormatBadgeText => DocumentFormatHelper.Describe(FilePath).BadgeText;

    [JsonIgnore]
    public IBrush FormatBadgeBrush => new SolidColorBrush(Color.Parse(DocumentFormatHelper.Describe(FilePath).ColorHex));

    [JsonIgnore]
    public IBrush FormatBadgeBackgroundBrush
    {
        get
        {
            var c = Color.Parse(DocumentFormatHelper.Describe(FilePath).ColorHex);
            return new SolidColorBrush(Color.FromArgb(24, c.R, c.G, c.B));
        }
    }

    [JsonIgnore]
    public string FormatIconGeometryKey => DocumentFormatHelper.GetFormatKind(FilePath) switch
    {
        DocumentFormatKind.Pdf => "IconPdfDoc",
        DocumentFormatKind.RichDocument => "IconWordDoc",
        DocumentFormatKind.Spreadsheet => "IconSpreadsheetDoc",
        DocumentFormatKind.Image => "IconImageDoc",
        _ => "IconMarkdownDoc"
    };

    [JsonIgnore]
    public string SubtitleLabel
    {
        get
        {
            if (!string.IsNullOrWhiteSpace(MetadataSummary))
            {
                return MetadataSummary;
            }
            if (DocumentFormatHelper.GetFormatKind(FilePath) == DocumentFormatKind.Pdf && PageCount > 0)
            {
                return PageCountLabel;
            }
            return DocumentFormatHelper.Describe(FilePath).DisplayName;
        }
    }
}

public sealed class UserAppSettings
{
    public string ThemeId { get; set; } = "office-light";
    public double WindowWidth { get; set; } = 1360;
    public double WindowHeight { get; set; } = 860;
    public int? WindowLeft { get; set; }
    public int? WindowTop { get; set; }
    public bool IsMaximized { get; set; }
    public double LeftSidebarWidth { get; set; } = 240;
    public bool IsLeftPanelOpen { get; set; } = true;
    public bool IsRightPanelOpen { get; set; } = false;
    public string UiMode { get; set; } = "Ribbon";
    public bool IsCompactRibbon { get; set; }
    public string MeasurementUnits { get; set; } = "Inches";
    public string DefaultDocumentFont { get; set; } = "Calibri";
    public int AutoSaveIntervalSeconds { get; set; } = 60;
    public string SpellCheckLanguage { get; set; } = "en-US";
    public List<RecentFileEntry> RecentFiles { get; set; } = [];
}

public static class ThemeManager
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true
    };

    public static ThemePreset OfficeLight { get; } = new(
        Id: "office-light",
        Name: "Office Light",
        CategoryLabel: "Clean neutral white (Default)",
        IsDark: false,
        AppChromeHex: "#F3F3F3",
        RibbonSurfaceHex: "#FFFFFF",
        DeskCanvasHex: "#E8EAED",
        PaperSurfaceHex: "#FFFFFF",
        PanelSurfaceHex: "#F7F7F7",
        StatusBarHex: "#F3F3F3",
        RulerBackgroundHex: "#F3F3F3",
        RulerActiveMarginHex: "#FFFFFF",
        HairlineBorderHex: "#D6D6D6",
        InputBorderHex: "#B8B8B8",
        TextPrimaryHex: "#1F1F1F",
        TextSecondaryHex: "#5C5C5C",
        TextDisabledHex: "#A0A0A0",
        ControlHoverHex: "#E5E5E5",
        ControlPressedHex: "#D4D4D4",
        ControlCheckedHex: "#CFE0F5",
        ControlCheckedBorderHex: "#8AB4E8",
        AccentHex: "#185ABD",
        AccentHoverHex: "#144BA0",
        AccentTextHex: "#FFFFFF",
        WarningBannerHex: "#FFF4CE",
        DangerHex: "#C42B1C",
        PageBorderHex: "#C6C6C6",
        PageShadowHex: "#22000000",
        BackstageRailHex: "#185ABD");

    public static ThemePreset OfficeClassicGray { get; } = new(
        Id: "office-classic-gray",
        Name: "Office Classic Gray",
        CategoryLabel: "Muted desktop gray",
        IsDark: false,
        AppChromeHex: "#E6E6E6",
        RibbonSurfaceHex: "#F5F6F7",
        DeskCanvasHex: "#D8DCE2",
        PaperSurfaceHex: "#FFFFFF",
        PanelSurfaceHex: "#EFEFEF",
        StatusBarHex: "#E6E6E6",
        RulerBackgroundHex: "#EAEAEA",
        RulerActiveMarginHex: "#FFFFFF",
        HairlineBorderHex: "#C8C8C8",
        InputBorderHex: "#A8A8A8",
        TextPrimaryHex: "#1A1A1A",
        TextSecondaryHex: "#525252",
        TextDisabledHex: "#949494",
        ControlHoverHex: "#DCDCDC",
        ControlPressedHex: "#CCCCCC",
        ControlCheckedHex: "#C7DCF4",
        ControlCheckedBorderHex: "#7BA9E2",
        AccentHex: "#185ABD",
        AccentHoverHex: "#144BA0",
        AccentTextHex: "#FFFFFF",
        WarningBannerHex: "#FFF4CE",
        DangerHex: "#C42B1C",
        PageBorderHex: "#B8B8B8",
        PageShadowHex: "#26000000",
        BackstageRailHex: "#1B3A6B");

    public static ThemePreset OfficeDarkGray { get; } = new(
        Id: "office-dark-gray",
        Name: "Office Dark Gray",
        CategoryLabel: "Low-glare charcoal",
        IsDark: true,
        AppChromeHex: "#202020",
        RibbonSurfaceHex: "#2B2B2B",
        DeskCanvasHex: "#1A1A1A",
        PaperSurfaceHex: "#FFFFFF",
        PanelSurfaceHex: "#252525",
        StatusBarHex: "#202020",
        RulerBackgroundHex: "#262626",
        RulerActiveMarginHex: "#333333",
        HairlineBorderHex: "#3A3A3A",
        InputBorderHex: "#4D4D4D",
        TextPrimaryHex: "#F2F2F2",
        TextSecondaryHex: "#A8A8A8",
        TextDisabledHex: "#666666",
        ControlHoverHex: "#383838",
        ControlPressedHex: "#444444",
        ControlCheckedHex: "#1F3B5C",
        ControlCheckedBorderHex: "#3B6EA5",
        AccentHex: "#4C8EE0",
        AccentHoverHex: "#629EE8",
        AccentTextHex: "#FFFFFF",
        WarningBannerHex: "#433519",
        DangerHex: "#F1707A",
        PageBorderHex: "#404040",
        PageShadowHex: "#66000000",
        BackstageRailHex: "#1F2937");

    public static ThemePreset DefaultTheme => OfficeLight;
    public static ThemePreset DefaultLight => OfficeLight;
    public static ThemePreset DefaultDark => OfficeDarkGray;

    public static IReadOnlyList<ThemePreset> LightPresets { get; } =
    [
        OfficeLight,
        OfficeClassicGray
    ];

    public static IReadOnlyList<ThemePreset> DarkPresets { get; } =
    [
        OfficeDarkGray
    ];

    public static IReadOnlyList<ThemePreset> AllPresets { get; } =
    [
        OfficeLight,
        OfficeClassicGray,
        OfficeDarkGray
    ];

    public static ThemePreset GetByIdOrName(string? key)
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            return DefaultTheme;
        }

        string trimmed = key.Trim();
        foreach (var preset in AllPresets)
        {
            if (string.Equals(preset.Id, trimmed, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(preset.Name, trimmed, StringComparison.OrdinalIgnoreCase))
            {
                return preset;
            }
        }

        return DefaultTheme;
    }

    public static void ApplyTheme(ThemePreset preset, Application? app = null)
    {
        app ??= Application.Current;
        if (app is null || !app.CheckAccess()) return;

        var targetVariant = preset.IsDark ? ThemeVariant.Dark : ThemeVariant.Light;
        app.RequestedThemeVariant = targetVariant;

        var updates = BuildBrushMap(preset);
        foreach (var (key, brush) in updates)
        {
            app.Resources[key] = brush;
        }

        ApplyToResourceDictionary(app.Resources, targetVariant, updates);
    }

    private static Dictionary<string, SolidColorBrush> BuildBrushMap(ThemePreset preset)
    {
        var accent = Color.Parse(preset.AccentHex);
        var danger = Color.Parse(preset.DangerHex);
        var accentSubtle = Color.FromArgb(preset.IsDark ? (byte)46 : (byte)28, accent.R, accent.G, accent.B);
        var dangerSubtle = Color.FromArgb(preset.IsDark ? (byte)44 : (byte)24, danger.R, danger.G, danger.B);

        return new Dictionary<string, SolidColorBrush>(StringComparer.Ordinal)
        {
            // Canonical Office Design System tokens
            ["AppChromeBackgroundBrush"] = new SolidColorBrush(Color.Parse(preset.AppChromeHex)),
            ["RibbonSurfaceBrush"] = new SolidColorBrush(Color.Parse(preset.RibbonSurfaceHex)),
            ["DeskCanvasBackgroundBrush"] = new SolidColorBrush(Color.Parse(preset.DeskCanvasHex)),
            ["PaperSurfaceBrush"] = new SolidColorBrush(Color.Parse(preset.PaperSurfaceHex)),
            ["PanelSurfaceBrush"] = new SolidColorBrush(Color.Parse(preset.PanelSurfaceHex)),
            ["StatusBarBackgroundBrush"] = new SolidColorBrush(Color.Parse(preset.StatusBarHex)),
            ["RulerBackgroundBrush"] = new SolidColorBrush(Color.Parse(preset.RulerBackgroundHex)),
            ["RulerActiveMarginBrush"] = new SolidColorBrush(Color.Parse(preset.RulerActiveMarginHex)),
            ["HairlineBorderBrush"] = new SolidColorBrush(Color.Parse(preset.HairlineBorderHex)),
            ["InputBorderBrush"] = new SolidColorBrush(Color.Parse(preset.InputBorderHex)),
            ["TextPrimaryBrush"] = new SolidColorBrush(Color.Parse(preset.TextPrimaryHex)),
            ["TextSecondaryBrush"] = new SolidColorBrush(Color.Parse(preset.TextSecondaryHex)),
            ["TextDisabledBrush"] = new SolidColorBrush(Color.Parse(preset.TextDisabledHex)),
            ["TextTertiaryBrush"] = new SolidColorBrush(Color.Parse(preset.TextSecondaryHex)),
            ["ControlHoverBrush"] = new SolidColorBrush(Color.Parse(preset.ControlHoverHex)),
            ["ControlPressedBrush"] = new SolidColorBrush(Color.Parse(preset.ControlPressedHex)),
            ["ControlCheckedBrush"] = new SolidColorBrush(Color.Parse(preset.ControlCheckedHex)),
            ["ControlCheckedBorderBrush"] = new SolidColorBrush(Color.Parse(preset.ControlCheckedBorderHex)),
            ["AccentBrush"] = new SolidColorBrush(accent),
            ["AccentHoverBrush"] = new SolidColorBrush(Color.Parse(preset.AccentHoverHex)),
            ["AccentSubtleBrush"] = new SolidColorBrush(accentSubtle),
            ["AccentTextBrush"] = new SolidColorBrush(Color.Parse(preset.AccentTextHex)),
            ["WarningBannerBrush"] = new SolidColorBrush(Color.Parse(preset.WarningBannerHex)),
            ["DangerBrush"] = new SolidColorBrush(danger),
            ["DangerSubtleBrush"] = new SolidColorBrush(dangerSubtle),
            ["BackstageRailBrush"] = new SolidColorBrush(Color.Parse(preset.BackstageRailHex)),
            ["PageBorderBrush"] = new SolidColorBrush(Color.Parse(preset.PageBorderHex)),
            ["ScrollTrackBrush"] = new SolidColorBrush(Color.Parse(preset.IsDark ? "#1FFFFFFF" : "#12000000")),
            ["ScrollThumbBrush"] = new SolidColorBrush(Color.Parse(preset.IsDark ? "#59A8A8A8" : "#667A7A7A")),
            ["ScrollThumbHoverBrush"] = new SolidColorBrush(Color.Parse(preset.IsDark ? "#99CFCFCF" : "#995C5C5C")),
            ["ScrollThumbPressedBrush"] = new SolidColorBrush(Color.Parse(preset.IsDark ? "#CCF2F2F2" : "#CC333333")),
            ["ModalScrimBrush"] = new SolidColorBrush(Color.Parse(preset.IsDark ? "#88000000" : "#44000000")),

            // Compatibility aliases mapped cleanly to Office surfaces
            ["CanvasBackgroundBrush"] = new SolidColorBrush(Color.Parse(preset.DeskCanvasHex)),
            ["PanelBackgroundBrush"] = new SolidColorBrush(Color.Parse(preset.PanelSurfaceHex)),
            ["PanelSubtleBackgroundBrush"] = new SolidColorBrush(Color.Parse(preset.AppChromeHex)),
            ["FloatingToolbarBrush"] = new SolidColorBrush(Color.Parse(preset.RibbonSurfaceHex)),
            ["FloatingBorderBrush"] = new SolidColorBrush(Color.Parse(preset.HairlineBorderHex))
        };
    }

    private static void ApplyToResourceDictionary(
        IResourceDictionary dictionary,
        ThemeVariant variant,
        IReadOnlyDictionary<string, SolidColorBrush> updates)
    {
        if (dictionary.ThemeDictionaries.TryGetValue(variant, out var themeDictProvider) &&
            themeDictProvider is IResourceDictionary themeDict)
        {
            foreach (var (key, brush) in updates)
            {
                themeDict[key] = brush;
            }
        }

        foreach (var merged in dictionary.MergedDictionaries)
        {
            if (merged is IResourceDictionary childDict)
            {
                ApplyToResourceDictionary(childDict, variant, updates);
            }
        }
    }

    public static string GetDefaultSettingsPath()
    {
        string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return Path.Combine(localAppData, "PdfStudio", "settings.json");
    }

    public static UserAppSettings LoadAppSettings(string? customSettingsPath = null)
    {
        string target = !string.IsNullOrWhiteSpace(customSettingsPath)
            ? customSettingsPath
            : GetDefaultSettingsPath();

        try
        {
            if (File.Exists(target))
            {
                string json = File.ReadAllText(target);
                var settings = JsonSerializer.Deserialize<UserAppSettings>(json, JsonOptions);
                if (settings is not null)
                {
                    settings.RecentFiles ??= [];
                    if (settings.WindowWidth < 640) settings.WindowWidth = 1360;
                    if (settings.WindowHeight < 480) settings.WindowHeight = 860;
                    settings.LeftSidebarWidth = Math.Clamp(settings.LeftSidebarWidth, 180, 360);
                    if (string.IsNullOrWhiteSpace(settings.UiMode)) settings.UiMode = "Ribbon";
                    if (string.IsNullOrWhiteSpace(settings.MeasurementUnits)) settings.MeasurementUnits = "Inches";
                    if (string.IsNullOrWhiteSpace(settings.DefaultDocumentFont)) settings.DefaultDocumentFont = "Calibri";
                    if (settings.AutoSaveIntervalSeconds < 15) settings.AutoSaveIntervalSeconds = 60;
                    if (string.IsNullOrWhiteSpace(settings.SpellCheckLanguage)) settings.SpellCheckLanguage = "en-US";
                    return settings;
                }
            }
        }
        catch
        {
            // Fall back cleanly when settings.json is absent or malformed
        }

        return new UserAppSettings();
    }

    public static void SaveAppSettings(UserAppSettings settings, string? customSettingsPath = null)
    {
        ArgumentNullException.ThrowIfNull(settings);

        string target = !string.IsNullOrWhiteSpace(customSettingsPath)
            ? customSettingsPath
            : GetDefaultSettingsPath();

        try
        {
            string? dir = Path.GetDirectoryName(target);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }

            string json = JsonSerializer.Serialize(settings, JsonOptions);
            string tempPath = $"{target}.{Guid.NewGuid():N}.tmp";
            File.WriteAllText(tempPath, json);
            File.Move(tempPath, target, overwrite: true);
        }
        catch
        {
            // Non-fatal if settings directory cannot be written
        }
    }

    public static ThemePreset LoadSavedTheme(string? settingsPath = null)
    {
        var settings = LoadAppSettings(settingsPath);
        return GetByIdOrName(settings.ThemeId);
    }

    public static void SaveTheme(ThemePreset preset, string? settingsPath = null)
    {
        ArgumentNullException.ThrowIfNull(preset);
        var settings = LoadAppSettings(settingsPath);
        settings.ThemeId = preset.Id;
        SaveAppSettings(settings, settingsPath);
    }
}
