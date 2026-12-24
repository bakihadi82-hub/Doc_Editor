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

/// <summary>
/// Material 3 Expressive tonal color palette preset with document studio canvas tokens.
/// Source color roles: https://m3.material.io/styles/color/roles
/// </summary>
public sealed record ThemePreset(
    string Id,
    string Name,
    string CategoryLabel,
    bool IsDark,
    string SurfaceHex,
    string SurfaceDimHex,
    string SurfaceBrightHex,
    string SurfaceContainerLowestHex,
    string SurfaceContainerLowHex,
    string SurfaceContainerHex,
    string SurfaceContainerHighHex,
    string SurfaceContainerHighestHex,
    string OnSurfaceHex,
    string OnSurfaceVariantHex,
    string OutlineHex,
    string OutlineVariantHex,
    string PrimaryHex,
    string OnPrimaryHex,
    string PrimaryContainerHex,
    string OnPrimaryContainerHex,
    string SecondaryHex,
    string OnSecondaryHex,
    string SecondaryContainerHex,
    string OnSecondaryContainerHex,
    string TertiaryHex,
    string OnTertiaryHex,
    string TertiaryContainerHex,
    string OnTertiaryContainerHex,
    string ErrorHex,
    string OnErrorHex,
    string ErrorContainerHex,
    string OnErrorContainerHex,
    string WarningContainerHex,
    string OnWarningContainerHex,
    string InverseSurfaceHex,
    string InverseOnSurfaceHex,
    string InversePrimaryHex,
    string PaperSurfaceHex,
    string PageBorderHex,
    string PageShadowHex)
{
    // Semantic compatibility projections mapped onto M3 Expressive tonal surface roles
    public string AppChromeHex => SurfaceContainerHex;
    public string RibbonSurfaceHex => SurfaceContainerLowHex;
    public string DeskCanvasHex => SurfaceDimHex;
    public string PanelSurfaceHex => SurfaceContainerLowHex;
    public string StatusBarHex => SurfaceContainerHex;
    public string RulerBackgroundHex => SurfaceContainerHex;
    public string RulerActiveMarginHex => IsDark ? SurfaceContainerHighHex : SurfaceContainerLowestHex;
    public string CardBackgroundHex => IsDark ? "#262A37" : "#FFFFFF";
    public string HairlineBorderHex => OutlineVariantHex;
    public string InputBorderHex => OutlineHex;
    public string TextPrimaryHex => OnSurfaceHex;
    public string TextSecondaryHex => OnSurfaceVariantHex;
    public string AccentHex => PrimaryHex;
    public string AccentTextHex => OnPrimaryHex;
    public string WarningBannerHex => WarningContainerHex;
    public string DangerHex => ErrorHex;
    public string BackstageRailHex => SurfaceContainerLowHex;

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

    // Rich Material 3 tonal swatch preview brushes
    public IBrush SurfaceBrush => new SolidColorBrush(Color.Parse(Preset.SurfaceHex));
    public IBrush ContainerBrush => new SolidColorBrush(Color.Parse(Preset.SurfaceContainerHex));
    public IBrush PrimaryBrush => new SolidColorBrush(Color.Parse(Preset.PrimaryHex));
    public IBrush SecondaryContainerBrush => new SolidColorBrush(Color.Parse(Preset.SecondaryContainerHex));
    public IBrush TertiaryContainerBrush => new SolidColorBrush(Color.Parse(Preset.TertiaryContainerHex));
    public IBrush OutlineBrush => new SolidColorBrush(Color.Parse(Preset.OutlineVariantHex));

    // Backwards-compatible swatch aliases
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
            return new SolidColorBrush(Color.FromArgb(28, c.R, c.G, c.B));
        }
    }

    [JsonIgnore]
    public string FormatIconGeometryKey => DocumentFormatHelper.GetFormatKind(FilePath) switch
    {
        DocumentFormatKind.Pdf => "IconPdfDoc",
        DocumentFormatKind.RichDocument => "IconWordDoc",
        DocumentFormatKind.Spreadsheet => "IconSpreadsheetDoc",
        DocumentFormatKind.Presentation => "IconSlidesDoc",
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
    public string ThemeId { get; set; } = "expressive-light";
    public double WindowWidth { get; set; } = 1360;
    public double WindowHeight { get; set; } = 860;
    public int? WindowLeft { get; set; }
    public int? WindowTop { get; set; }
    public bool IsMaximized { get; set; }
    public double LeftSidebarWidth { get; set; } = 248;
    public bool IsLeftPanelOpen { get; set; } = true;
    public bool IsRightPanelOpen { get; set; } = false;
    public string UiMode { get; set; } = "Ribbon";
    public bool IsCompactRibbon { get; set; }
    public bool ReduceMotion { get; set; }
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

    public static ThemePreset ExpressiveLight { get; } = new(
        Id: "expressive-light",
        Name: "Expressive Indigo",
        CategoryLabel: "Tonal indigo & soft surfaces (Default)",
        IsDark: false,
        SurfaceHex: "#F9F9FF",
        SurfaceDimHex: "#D9D9E3",
        SurfaceBrightHex: "#F9F9FF",
        SurfaceContainerLowestHex: "#FFFFFF",
        SurfaceContainerLowHex: "#F2F3FA",
        SurfaceContainerHex: "#ECEDF4",
        SurfaceContainerHighHex: "#E6E8F0",
        SurfaceContainerHighestHex: "#E0E2EC",
        OnSurfaceHex: "#191B23",
        OnSurfaceVariantHex: "#444653",
        OutlineHex: "#757785",
        OutlineVariantHex: "#C5C6D4",
        PrimaryHex: "#3B5BA9",
        OnPrimaryHex: "#FFFFFF",
        PrimaryContainerHex: "#DAE2FF",
        OnPrimaryContainerHex: "#001848",
        SecondaryHex: "#575E72",
        OnSecondaryHex: "#FFFFFF",
        SecondaryContainerHex: "#DCE2F9",
        OnSecondaryContainerHex: "#141B2C",
        TertiaryHex: "#725573",
        OnTertiaryHex: "#FFFFFF",
        TertiaryContainerHex: "#FCD7FB",
        OnTertiaryContainerHex: "#2A122C",
        ErrorHex: "#BA1A1A",
        OnErrorHex: "#FFFFFF",
        ErrorContainerHex: "#FFDAD6",
        OnErrorContainerHex: "#410002",
        WarningContainerHex: "#FDEFC7",
        OnWarningContainerHex: "#3B2800",
        InverseSurfaceHex: "#2E3038",
        InverseOnSurfaceHex: "#F0F0F7",
        InversePrimaryHex: "#B1C5FF",
        PaperSurfaceHex: "#FFFFFF",
        PageBorderHex: "#C5C6D4",
        PageShadowHex: "#24191B23");

    public static ThemePreset WarmSage { get; } = new(
        Id: "warm-sage",
        Name: "Warm Sage",
        CategoryLabel: "Calm botanical editorial light",
        IsDark: false,
        SurfaceHex: "#F7FAF4",
        SurfaceDimHex: "#D7DCD3",
        SurfaceBrightHex: "#F7FAF4",
        SurfaceContainerLowestHex: "#FFFFFF",
        SurfaceContainerLowHex: "#F1F5EE",
        SurfaceContainerHex: "#EBEFE8",
        SurfaceContainerHighHex: "#E5E9E2",
        SurfaceContainerHighestHex: "#DFE4DC",
        OnSurfaceHex: "#181D18",
        OnSurfaceVariantHex: "#424940",
        OutlineHex: "#727970",
        OutlineVariantHex: "#C2C9BE",
        PrimaryHex: "#2F6A43",
        OnPrimaryHex: "#FFFFFF",
        PrimaryContainerHex: "#B2F1C0",
        OnPrimaryContainerHex: "#00210E",
        SecondaryHex: "#4F6353",
        OnSecondaryHex: "#FFFFFF",
        SecondaryContainerHex: "#D2E8D4",
        OnSecondaryContainerHex: "#0D1F13",
        TertiaryHex: "#7C582B",
        OnTertiaryHex: "#FFFFFF",
        TertiaryContainerHex: "#FFDCBA",
        OnTertiaryContainerHex: "#2B1700",
        ErrorHex: "#BA1A1A",
        OnErrorHex: "#FFFFFF",
        ErrorContainerHex: "#FFDAD6",
        OnErrorContainerHex: "#410002",
        WarningContainerHex: "#FBEBC2",
        OnWarningContainerHex: "#3B2800",
        InverseSurfaceHex: "#2D322D",
        InverseOnSurfaceHex: "#EFF2EB",
        InversePrimaryHex: "#97D5A5",
        PaperSurfaceHex: "#FFFFFF",
        PageBorderHex: "#C2C9BE",
        PageShadowHex: "#24181D18");

    public static ThemePreset ExpressiveDark { get; } = new(
        Id: "expressive-dark",
        Name: "Expressive Dark",
        CategoryLabel: "Low-glare tonal indigo dark",
        IsDark: true,
        SurfaceHex: "#14161F",
        SurfaceDimHex: "#1B1E28",
        SurfaceBrightHex: "#3F4454",
        SurfaceContainerLowestHex: "#171922",
        SurfaceContainerLowHex: "#1F222D",
        SurfaceContainerHex: "#242834",
        SurfaceContainerHighHex: "#2D313F",
        SurfaceContainerHighestHex: "#373B4A",
        OnSurfaceHex: "#E2E2EC",
        OnSurfaceVariantHex: "#C5C6D4",
        OutlineHex: "#8E909E",
        OutlineVariantHex: "#444653",
        PrimaryHex: "#B1C5FF",
        OnPrimaryHex: "#062B78",
        PrimaryContainerHex: "#204290",
        OnPrimaryContainerHex: "#DAE2FF",
        SecondaryHex: "#BFC6DC",
        OnSecondaryHex: "#293042",
        SecondaryContainerHex: "#3F4759",
        OnSecondaryContainerHex: "#DCE2F9",
        TertiaryHex: "#DFBBD9",
        OnTertiaryHex: "#412743",
        TertiaryContainerHex: "#593E5A",
        OnTertiaryContainerHex: "#FCD7FB",
        ErrorHex: "#FFB4AB",
        OnErrorHex: "#690005",
        ErrorContainerHex: "#93000A",
        OnErrorContainerHex: "#FFDAD6",
        WarningContainerHex: "#4A3812",
        OnWarningContainerHex: "#FDEFC7",
        InverseSurfaceHex: "#E2E2EC",
        InverseOnSurfaceHex: "#2E3038",
        InversePrimaryHex: "#3B5BA9",
        PaperSurfaceHex: "#FFFFFF",
        PageBorderHex: "#444653",
        PageShadowHex: "#5C000000");

    public static ThemePreset DefaultTheme => ExpressiveLight;
    public static ThemePreset DefaultLight => ExpressiveLight;
    public static ThemePreset DefaultDark => ExpressiveDark;

    public static IReadOnlyList<ThemePreset> LightPresets { get; } =
    [
        ExpressiveLight,
        WarmSage
    ];

    public static IReadOnlyList<ThemePreset> DarkPresets { get; } =
    [
        ExpressiveDark
    ];

    public static IReadOnlyList<ThemePreset> AllPresets { get; } =
    [
        ExpressiveLight,
        WarmSage,
        ExpressiveDark
    ];

    public static ThemePreset GetByIdOrName(string? key)
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            return DefaultTheme;
        }

        string trimmed = key.Trim();

        // Seamless settings migration for older persisted theme IDs
        if (string.Equals(trimmed, "office-light", StringComparison.OrdinalIgnoreCase))
            return ExpressiveLight;
        if (string.Equals(trimmed, "office-classic-gray", StringComparison.OrdinalIgnoreCase))
            return WarmSage;
        if (string.Equals(trimmed, "office-dark-gray", StringComparison.OrdinalIgnoreCase))
            return ExpressiveDark;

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

    public static event Action<ThemePreset>? ThemeChanged;

    public static void ApplyTheme(ThemePreset preset, Application? app = null)
    {
        app ??= Application.Current;
        if (app is null || !app.CheckAccess()) return;

        var targetVariant = preset.IsDark ? ThemeVariant.Dark : ThemeVariant.Light;
        app.RequestedThemeVariant = targetVariant;

        var updates = BuildBrushMap(preset);
        var primaryColor = Color.Parse(preset.PrimaryHex);
        app.Resources["SystemAccentColor"] = primaryColor;

        foreach (var (key, brush) in updates)
        {
            app.Resources[key] = brush;
        }

        ApplyToResourceDictionary(app.Resources, targetVariant, updates, primaryColor);
        ThemeChanged?.Invoke(preset);
    }

    private static Color BlendOver(Color foreground, Color background, double alpha)
    {
        double inv = 1.0 - alpha;
        byte r = (byte)Math.Clamp(Math.Round(foreground.R * alpha + background.R * inv), 0, 255);
        byte g = (byte)Math.Clamp(Math.Round(foreground.G * alpha + background.G * inv), 0, 255);
        byte b = (byte)Math.Clamp(Math.Round(foreground.B * alpha + background.B * inv), 0, 255);
        return Color.FromRgb(r, g, b);
    }

    private static Dictionary<string, SolidColorBrush> BuildBrushMap(ThemePreset preset)
    {
        var surface = Color.Parse(preset.SurfaceHex);
        var surfaceDim = Color.Parse(preset.SurfaceDimHex);
        var surfaceBright = Color.Parse(preset.SurfaceBrightHex);
        var surfaceContainerLowest = Color.Parse(preset.SurfaceContainerLowestHex);
        var surfaceContainerLow = Color.Parse(preset.SurfaceContainerLowHex);
        var surfaceContainer = Color.Parse(preset.SurfaceContainerHex);
        var surfaceContainerHigh = Color.Parse(preset.SurfaceContainerHighHex);
        var surfaceContainerHighest = Color.Parse(preset.SurfaceContainerHighestHex);

        var onSurface = Color.Parse(preset.OnSurfaceHex);
        var onSurfaceVariant = Color.Parse(preset.OnSurfaceVariantHex);
        var outline = Color.Parse(preset.OutlineHex);
        var outlineVariant = Color.Parse(preset.OutlineVariantHex);

        var primary = Color.Parse(preset.PrimaryHex);
        var onPrimary = Color.Parse(preset.OnPrimaryHex);
        var primaryContainer = Color.Parse(preset.PrimaryContainerHex);
        var onPrimaryContainer = Color.Parse(preset.OnPrimaryContainerHex);

        var secondary = Color.Parse(preset.SecondaryHex);
        var onSecondary = Color.Parse(preset.OnSecondaryHex);
        var secondaryContainer = Color.Parse(preset.SecondaryContainerHex);
        var onSecondaryContainer = Color.Parse(preset.OnSecondaryContainerHex);

        var tertiary = Color.Parse(preset.TertiaryHex);
        var onTertiary = Color.Parse(preset.OnTertiaryHex);
        var tertiaryContainer = Color.Parse(preset.TertiaryContainerHex);
        var onTertiaryContainer = Color.Parse(preset.OnTertiaryContainerHex);

        var error = Color.Parse(preset.ErrorHex);
        var onError = Color.Parse(preset.OnErrorHex);
        var errorContainer = Color.Parse(preset.ErrorContainerHex);
        var onErrorContainer = Color.Parse(preset.OnErrorContainerHex);

        var warningContainer = Color.Parse(preset.WarningContainerHex);
        var onWarningContainer = Color.Parse(preset.OnWarningContainerHex);

        var inverseSurface = Color.Parse(preset.InverseSurfaceHex);
        var inverseOnSurface = Color.Parse(preset.InverseOnSurfaceHex);
        var inversePrimary = Color.Parse(preset.InversePrimaryHex);

        var paper = Color.Parse(preset.PaperSurfaceHex);
        var pageBorder = Color.Parse(preset.PageBorderHex);

        // Official M3 interaction state layers (Hover +8%, Focus +10%, Press +12%)
        // Disabled: Container 12% OnSurface, Content 38% OnSurface
        var stateHover = Color.FromArgb(20, onSurface.R, onSurface.G, onSurface.B);
        var stateFocus = Color.FromArgb(26, onSurface.R, onSurface.G, onSurface.B);
        var statePressed = Color.FromArgb(31, onSurface.R, onSurface.G, onSurface.B);
        var disabledContainer = Color.FromArgb(31, onSurface.R, onSurface.G, onSurface.B);
        var disabledContent = Color.FromArgb(97, onSurface.R, onSurface.G, onSurface.B);

        var primaryHover = BlendOver(onPrimary, primary, 0.08);
        var primaryPressed = BlendOver(onPrimary, primary, 0.12);
        var tonalHover = BlendOver(onSecondaryContainer, secondaryContainer, 0.08);
        var tonalPressed = BlendOver(onSecondaryContainer, secondaryContainer, 0.12);
        var tertiaryHover = BlendOver(onTertiaryContainer, tertiaryContainer, 0.08);
        var tertiaryPressed = BlendOver(onTertiary, tertiary, 0.12);

        var accentSubtle = Color.FromArgb(preset.IsDark ? (byte)46 : (byte)28, primary.R, primary.G, primary.B);
        var dangerSubtle = Color.FromArgb(preset.IsDark ? (byte)44 : (byte)24, error.R, error.G, error.B);

        return new Dictionary<string, SolidColorBrush>(StringComparer.Ordinal)
        {
            // Official Material 3 Expressive Color Roles
            ["M3SurfaceBrush"] = new SolidColorBrush(surface),
            ["M3SurfaceDimBrush"] = new SolidColorBrush(surfaceDim),
            ["M3SurfaceBrightBrush"] = new SolidColorBrush(surfaceBright),
            ["M3SurfaceContainerLowestBrush"] = new SolidColorBrush(surfaceContainerLowest),
            ["M3SurfaceContainerLowBrush"] = new SolidColorBrush(surfaceContainerLow),
            ["M3SurfaceContainerBrush"] = new SolidColorBrush(surfaceContainer),
            ["M3SurfaceContainerHighBrush"] = new SolidColorBrush(surfaceContainerHigh),
            ["M3SurfaceContainerHighestBrush"] = new SolidColorBrush(surfaceContainerHighest),

            ["M3OnSurfaceBrush"] = new SolidColorBrush(onSurface),
            ["M3OnSurfaceVariantBrush"] = new SolidColorBrush(onSurfaceVariant),
            ["M3OutlineBrush"] = new SolidColorBrush(outline),
            ["M3OutlineVariantBrush"] = new SolidColorBrush(outlineVariant),

            ["M3PrimaryBrush"] = new SolidColorBrush(primary),
            ["M3PrimaryHoverBrush"] = new SolidColorBrush(primaryHover),
            ["M3PrimaryPressedBrush"] = new SolidColorBrush(primaryPressed),
            ["M3OnPrimaryBrush"] = new SolidColorBrush(onPrimary),
            ["M3PrimaryContainerBrush"] = new SolidColorBrush(primaryContainer),
            ["M3OnPrimaryContainerBrush"] = new SolidColorBrush(onPrimaryContainer),

            ["M3SecondaryBrush"] = new SolidColorBrush(secondary),
            ["M3OnSecondaryBrush"] = new SolidColorBrush(onSecondary),
            ["M3SecondaryContainerBrush"] = new SolidColorBrush(secondaryContainer),
            ["M3OnSecondaryContainerBrush"] = new SolidColorBrush(onSecondaryContainer),
            ["M3TonalHoverBrush"] = new SolidColorBrush(tonalHover),
            ["M3TonalPressedBrush"] = new SolidColorBrush(tonalPressed),

            ["M3TertiaryBrush"] = new SolidColorBrush(tertiary),
            ["M3OnTertiaryBrush"] = new SolidColorBrush(onTertiary),
            ["M3TertiaryContainerBrush"] = new SolidColorBrush(tertiaryContainer),
            ["M3OnTertiaryContainerBrush"] = new SolidColorBrush(onTertiaryContainer),
            ["M3TertiaryHoverBrush"] = new SolidColorBrush(tertiaryHover),
            ["M3TertiaryPressedBrush"] = new SolidColorBrush(tertiaryPressed),

            ["M3ErrorBrush"] = new SolidColorBrush(error),
            ["M3OnErrorBrush"] = new SolidColorBrush(onError),
            ["M3ErrorContainerBrush"] = new SolidColorBrush(errorContainer),
            ["M3OnErrorContainerBrush"] = new SolidColorBrush(onErrorContainer),

            ["M3WarningContainerBrush"] = new SolidColorBrush(warningContainer),
            ["M3OnWarningContainerBrush"] = new SolidColorBrush(onWarningContainer),

            ["M3InverseSurfaceBrush"] = new SolidColorBrush(inverseSurface),
            ["M3InverseOnSurfaceBrush"] = new SolidColorBrush(inverseOnSurface),
            ["M3InversePrimaryBrush"] = new SolidColorBrush(inversePrimary),

            ["M3StateHoverBrush"] = new SolidColorBrush(stateHover),
            ["M3StateFocusBrush"] = new SolidColorBrush(stateFocus),
            ["M3StatePressedBrush"] = new SolidColorBrush(statePressed),
            ["M3DisabledContainerBrush"] = new SolidColorBrush(disabledContainer),
            ["M3DisabledContentBrush"] = new SolidColorBrush(disabledContent),

            // Semantic studio compatibility aliases mapped to M3 roles
            ["AppChromeBackgroundBrush"] = new SolidColorBrush(surfaceContainer),
            ["RibbonSurfaceBrush"] = new SolidColorBrush(surfaceContainerLow),
            ["DeskCanvasBackgroundBrush"] = new SolidColorBrush(surfaceDim),
            ["PaperSurfaceBrush"] = new SolidColorBrush(paper),
            ["PanelSurfaceBrush"] = new SolidColorBrush(surfaceContainerLow),
            ["StatusBarBackgroundBrush"] = new SolidColorBrush(surfaceContainer),
            ["RulerBackgroundBrush"] = new SolidColorBrush(surfaceContainer),
            ["RulerActiveMarginBrush"] = new SolidColorBrush(Color.Parse(preset.RulerActiveMarginHex)),
            ["M3CardBackgroundBrush"] = new SolidColorBrush(Color.Parse(preset.CardBackgroundHex)),
            ["HairlineBorderBrush"] = new SolidColorBrush(outlineVariant),
            ["InputBorderBrush"] = new SolidColorBrush(outline),
            ["InputBackgroundBrush"] = new SolidColorBrush(surfaceContainerLowest),
            ["TextPrimaryBrush"] = new SolidColorBrush(onSurface),
            ["TextSecondaryBrush"] = new SolidColorBrush(onSurfaceVariant),
            ["TextDisabledBrush"] = new SolidColorBrush(disabledContent),
            ["TextTertiaryBrush"] = new SolidColorBrush(onSurfaceVariant),
            ["ControlHoverBrush"] = new SolidColorBrush(stateHover),
            ["ControlPressedBrush"] = new SolidColorBrush(statePressed),
            ["ControlCheckedBrush"] = new SolidColorBrush(secondaryContainer),
            ["ControlCheckedBorderBrush"] = new SolidColorBrush(outlineVariant),
            ["AccentBrush"] = new SolidColorBrush(primary),
            ["AccentHoverBrush"] = new SolidColorBrush(primaryHover),
            ["AccentSubtleBrush"] = new SolidColorBrush(accentSubtle),
            ["AccentTextBrush"] = new SolidColorBrush(onPrimary),
            ["WarningBannerBrush"] = new SolidColorBrush(warningContainer),
            ["DangerBrush"] = new SolidColorBrush(error),
            ["DangerSubtleBrush"] = new SolidColorBrush(dangerSubtle),
            ["BackstageRailBrush"] = new SolidColorBrush(surfaceContainerLow),
            ["PageBorderBrush"] = new SolidColorBrush(pageBorder),
            ["ScrollTrackBrush"] = new SolidColorBrush(Colors.Transparent),
            ["ScrollThumbBrush"] = new SolidColorBrush(Color.FromArgb(preset.IsDark ? (byte)96 : (byte)84, onSurfaceVariant.R, onSurfaceVariant.G, onSurfaceVariant.B)),
            ["ScrollThumbHoverBrush"] = new SolidColorBrush(Color.FromArgb(preset.IsDark ? (byte)148 : (byte)132, onSurfaceVariant.R, onSurfaceVariant.G, onSurfaceVariant.B)),
            ["ScrollThumbPressedBrush"] = new SolidColorBrush(Color.FromArgb(preset.IsDark ? (byte)204 : (byte)184, onSurface.R, onSurface.G, onSurface.B)),
            ["ModalScrimBrush"] = new SolidColorBrush(Color.Parse(preset.IsDark ? "#99000000" : "#52000000")),
            ["CanvasBackgroundBrush"] = new SolidColorBrush(surfaceDim),
            ["PanelBackgroundBrush"] = new SolidColorBrush(surfaceContainerLow),
            ["PanelSubtleBackgroundBrush"] = new SolidColorBrush(surfaceContainer),
            ["FloatingToolbarBrush"] = new SolidColorBrush(surfaceContainerHigh),
            ["FloatingBorderBrush"] = new SolidColorBrush(outlineVariant),

            // FluentTheme system brush overrides (prevents muddy gray disabled boxes, square flashes, and stock blue popups)
            ["ButtonBackground"] = new SolidColorBrush(Colors.Transparent),
            ["ButtonBackgroundPointerOver"] = new SolidColorBrush(stateHover),
            ["ButtonBackgroundPressed"] = new SolidColorBrush(statePressed),
            ["ButtonForeground"] = new SolidColorBrush(onSurface),
            ["ButtonForegroundPointerOver"] = new SolidColorBrush(onSurface),
            ["ButtonForegroundPressed"] = new SolidColorBrush(onSurface),
            ["ButtonBackgroundDisabled"] = new SolidColorBrush(Colors.Transparent),
            ["ButtonForegroundDisabled"] = new SolidColorBrush(disabledContent),
            ["ButtonBorderBrushDisabled"] = new SolidColorBrush(Colors.Transparent),
            ["MenuFlyoutPresenterBackground"] = new SolidColorBrush(surfaceContainerLow),
            ["MenuFlyoutPresenterBorderBrush"] = new SolidColorBrush(outlineVariant),
            ["MenuFlyoutItemBackgroundPointerOver"] = new SolidColorBrush(stateHover),
            ["MenuFlyoutItemBackgroundPressed"] = new SolidColorBrush(statePressed),
            ["MenuFlyoutItemForeground"] = new SolidColorBrush(onSurface),
            ["MenuFlyoutItemForegroundPointerOver"] = new SolidColorBrush(onSurface),
            ["MenuFlyoutItemForegroundDisabled"] = new SolidColorBrush(disabledContent),
            ["TextControlBackground"] = new SolidColorBrush(surfaceContainerLowest),
            ["TextControlBackgroundPointerOver"] = new SolidColorBrush(surfaceContainerLowest),
            ["TextControlBackgroundFocused"] = new SolidColorBrush(surfaceContainerLowest),
            ["TextControlBorderBrush"] = new SolidColorBrush(outlineVariant),
            ["TextControlBorderBrushPointerOver"] = new SolidColorBrush(outline),
            ["TextControlBorderBrushFocused"] = new SolidColorBrush(primary),
            ["TextControlForeground"] = new SolidColorBrush(onSurface),
            ["TextControlPlaceholderForeground"] = new SolidColorBrush(onSurfaceVariant),
            ["ComboBoxBackground"] = new SolidColorBrush(surfaceContainerLowest),
            ["ComboBoxBackgroundPointerOver"] = new SolidColorBrush(surfaceContainerHigh),
            ["ComboBoxBackgroundPressed"] = new SolidColorBrush(surfaceContainerHighest),
            ["ComboBoxBorderBrush"] = new SolidColorBrush(outlineVariant),
            ["ComboBoxBorderBrushPointerOver"] = new SolidColorBrush(outline),
            ["ComboBoxForeground"] = new SolidColorBrush(onSurface),
            ["ComboBoxDropDownBackground"] = new SolidColorBrush(surfaceContainerLow),
            ["ComboBoxDropDownBorderBrush"] = new SolidColorBrush(outlineVariant),
            ["ComboBoxItemBackgroundPointerOver"] = new SolidColorBrush(stateHover),
            ["ComboBoxItemBackgroundPressed"] = new SolidColorBrush(statePressed),
            ["ComboBoxItemBackgroundSelected"] = new SolidColorBrush(secondaryContainer),
            ["ComboBoxItemBackgroundSelectedPointerOver"] = new SolidColorBrush(tonalHover),
            ["ListBoxItemBackgroundPointerOver"] = new SolidColorBrush(stateHover),
            ["ListBoxItemBackgroundPressed"] = new SolidColorBrush(statePressed),
            ["ListBoxItemBackgroundSelected"] = new SolidColorBrush(secondaryContainer),
            ["ListBoxItemBackgroundSelectedPointerOver"] = new SolidColorBrush(tonalHover),
            ["CheckBoxCheckBackgroundFillChecked"] = new SolidColorBrush(primary),
            ["CheckBoxCheckBackgroundFillCheckedPointerOver"] = new SolidColorBrush(primaryHover),
            ["CheckBoxCheckBackgroundFillCheckedPressed"] = new SolidColorBrush(primaryPressed),
            ["CheckBoxCheckBackgroundStrokeChecked"] = new SolidColorBrush(primary),
            ["CheckBoxCheckGlyphForegroundChecked"] = new SolidColorBrush(onPrimary)
        };
    }

    private static void ApplyToResourceDictionary(
        IResourceDictionary dictionary,
        ThemeVariant variant,
        IReadOnlyDictionary<string, SolidColorBrush> updates,
        Color primaryColor)
    {
        if (dictionary.ThemeDictionaries.TryGetValue(variant, out var themeDictProvider) &&
            themeDictProvider is IResourceDictionary themeDict)
        {
            themeDict["SystemAccentColor"] = primaryColor;
            foreach (var (key, brush) in updates)
            {
                themeDict[key] = brush;
            }
        }

        foreach (var merged in dictionary.MergedDictionaries)
        {
            if (merged is IResourceDictionary childDict)
            {
                ApplyToResourceDictionary(childDict, variant, updates, primaryColor);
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
                    settings.LeftSidebarWidth = Math.Clamp(settings.LeftSidebarWidth, 200, 360);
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
