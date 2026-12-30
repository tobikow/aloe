using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;

namespace AirPlayServer;

// The app's own colors, laid over WPF's Fluent theme. That theme supplies the
// controls and follows Windows between light and dark; its accent color and its
// solid grays are replaced here. High contrast is left as Windows has it.
internal static class Theme
{
    private sealed record Palette(string Ground, string Raised, string Border, string Text, string Secondary, string Tertiary,
        string Accent, string OnAccent, string Success, string Caution, string Critical, string Live);

    // Leaf, and gel. Live is the color of the flower; it only marks what goes
    // on right now.
    private static readonly Palette Light = new("#FBFDF7", "#F1F6E9", "#C6D5BB", "#10231A", "#4A6153", "#667B6D",
        "#1C5A41", "#FFFFFF", "#3F8A5D", "#8F5400", "#B3261E", "#D9481F");
    private static readonly Palette Dark = new("#10201A", "#1B3227", "#35574A", "#F1F7E6", "#AEC2B0", "#8AA291",
        "#C3E6A5", "#10231A", "#7CBF72", "#FFC27A", "#FF9A8F", "#FF7D52");

    // What Windows paints in the accent color chosen for the PC.
    private static readonly string[] AccentKeys = [
        "AccentButtonBackground", "AccentFillColorDefaultBrush", 
        "AccentTextFillColorPrimaryBrush", "AccentTextFillColorSecondaryBrush", "AccentTextFillColorTertiaryBrush",
        "CalendarViewSelectedBackground", "CalendarViewSelectedBorderBrush", "CalendarViewTodayBackground",
        "CheckBoxCheckBackgroundFillChecked", "CheckBoxCheckBackgroundFillIndeterminate",
        "CheckBoxCheckBackgroundStrokeChecked", "CheckBoxCheckBackgroundStrokeIndeterminate", "ComboBoxBorderBrushFocused",
        "ComboBoxItemPillFillBrush", "DataGridRowSelectedBackgroundThemeBrush", "DatePickerBorderBrushFocused",
        "DatePickerFocusedBorderBrush", "HyperlinkButtonForeground", "HyperlinkForeground",
        "HyperlinkForegroundPointerOver", "InfoBarInformationalSeverityIconBackground", "ListViewItemPillFillBrush",
        "NavigationViewSelectionIndicatorForeground", "ProgressBarForeground", "ProgressRingForegroundThemeBrush",
        "RadioButtonOuterEllipseCheckedFill", "RadioButtonOuterEllipseCheckedStroke", "RatingControlSelectedForeground",
        "SliderThumbBackground", "SystemFillColorAttentionBrush", "TextControlFocusedBorderBrush",
        "ThumbRateForeground", "ToggleButtonBackgroundChecked", "ToggleSwitchFillOn",
        "ToggleSwitchStrokeOn", "ToggleSwitchStrokeOnPointerOver", "TreeViewItemSelectionIndicatorForeground"];
    private static readonly string[] AccentHoverKeys = [
        "AccentButtonBackgroundPointerOver", "AccentFillColorSecondaryBrush",
        "CheckBoxCheckBackgroundFillCheckedPointerOver", "CheckBoxCheckBackgroundFillIndeterminatePointerOver",
        "CheckBoxCheckBackgroundStrokeCheckedPointerOver", "CheckBoxCheckBackgroundStrokeIndeterminatePointerOver",
        "HyperlinkButtonForegroundPointerOver", "ListBoxItemBackgroundSelectedPressedThemeBrush",
        "ListBoxItemSelectedBackgroundPressedThemeBrush", "RadioButtonCheckOuterEllipseCheckedFillPointerOver",
        "RadioButtonOuterEllipseCheckedStrokePointerOver", "SliderThumbBackgroundPointerOver",
        "ToggleButtonBackgroundCheckedPointerOver", "ToggleSwitchFillOnPointerOver"];
    private static readonly string[] AccentPressedKeys = [
        "AccentButtonBackgroundPressed", "AccentFillColorTertiaryBrush", "CheckBoxCheckBackgroundFillCheckedPressed",
        "CheckBoxCheckBackgroundFillIndeterminatePressed", "CheckBoxCheckBackgroundStrokeCheckedPressed",
        "CheckBoxCheckBackgroundStrokeIndeterminatePressed", "HyperlinkButtonForegroundPressed",
        "ListBoxItemSelectedBackgroundPointerOverThemeBrush", "RadioButtonCheckOuterEllipseCheckedFillPressed",
        "RadioButtonCheckOuterEllipseCheckedStrokePressed", "ToggleButtonBackgroundCheckedPressed"];
    private static readonly string[] OnAccentKeys = [
        "TextOnAccentFillColorPrimaryBrush", "TextOnAccentFillColorSecondaryBrush", "AccentButtonForeground",
        "AccentButtonForegroundPointerOver", "AccentButtonForegroundPressed", "ToggleSwitchKnobFillOn",
        "ToggleSwitchKnobFillOnPointerOver", "ToggleSwitchKnobFillOnPressed", "CheckBoxCheckGlyphForegroundChecked",
        "RadioButtonCheckGlyphFill", "CheckBoxCheckGlyphForegroundPressed"];

    // Behind selected text, which stays white.
    private static readonly string[] SelectionKeys = ["AccentFillColorSelectedTextBackgroundBrush", "TextControlSelectionHighlightColor"];

    // What it paints solid gray, by the part it plays.
    private static readonly string[] GroundKeys = ["WindowBackground", "ApplicationBackgroundBrush", "NavigationWindowBackground",
        "SolidBackgroundFillColorBaseBrush", "SolidBackgroundFillColorBaseAltBrush", "ControlFillColorInputActiveBrush",
        "TextControlBackgroundFocused"];
    private static readonly string[] RaisedKeys = ["FlyoutBackground", "ComboBoxDropDownBackground", "ToolTipBackground",
        "SolidBackgroundFillColorSecondaryBrush", "SolidBackgroundFillColorTertiaryBrush", "SolidBackgroundFillColorQuarternaryBrush",
        "ContextMenuBackground", "MenuFlyoutPresenterBackground", "SliderOuterThumbBackground", "LayerFillColorDefaultBrush"];
    private static readonly string[] BorderKeys = ["FlyoutBorderBrush", "ComboBoxDropDownBorderBrush", "SurfaceStrokeColorFlyoutBrush",
        "ToolTipBorderBrush"];

    private const string PrimaryText = "TextFillColorPrimaryBrush";

    private static readonly HashSet<object> replaced = [];
    private static Palette palette = Dark;

    // The Fluent dictionary the colors were last laid over.
    private static ResourceDictionary? covered;

    // WPF loads it with the first window, and another one when Windows changes
    // between light and dark. Null before that.
    private static ResourceDictionary? FindFluent() => Application.Current.Resources.MergedDictionaries
        .LastOrDefault(d => d.Contains(PrimaryText));

    public static void Start()
    {
        Apply();
        SystemEvents.UserPreferenceChanged += (_, e) =>
        {
            if (e.Category is UserPreferenceCategory.General or UserPreferenceCategory.Color or UserPreferenceCategory.Accessibility)
            {
                // After WPF has changed its own theme.
                Application.Current?.Dispatcher.BeginInvoke(Apply, DispatcherPriority.Background);
            }
        };
        EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.LoadedEvent,
            new RoutedEventHandler((window, _) =>
            {
                if (FindFluent() != covered)
                {
                    Apply();
                }
                Dress((Window)window);
            }));
    }

    private static void Apply()
    {
        ResourceDictionary resources = Application.Current.Resources;
        foreach (object key in replaced)
        {
            resources.Remove(key);
        }
        replaced.Clear();
        covered = FindFluent();
        // Light text means a dark theme.
        palette = covered?[PrimaryText] is SolidColorBrush { Color.R: < 128 } ? Light : Dark;
        Set("BrandGround", SystemParameters.HighContrast ? SystemColors.WindowColor : Parse(palette.Ground));
        Set("BrandLive", SystemParameters.HighContrast ? SystemColors.HighlightColor : Parse(palette.Live));
        Set("BrandHeading", SystemParameters.HighContrast ? SystemColors.WindowTextColor : Parse(palette.Accent));
        if (!SystemParameters.HighContrast && covered != null)
        {
            Replace();
        }
        foreach (Window window in Application.Current.Windows)
        {
            Dress(window);
        }
    }

    private static void Replace()
    {
        SetAll(AccentKeys, palette.Accent);
        SetAll(AccentHoverKeys, palette.Accent, 0.9);
        SetAll(AccentPressedKeys, palette.Accent, 0.8);
        SetAll(OnAccentKeys, palette.OnAccent);
        SetAll(SelectionKeys, "#3F8A5D");
        SetAll(GroundKeys, palette.Ground);
        SetAll(RaisedKeys, palette.Raised);
        SetAll(BorderKeys, palette.Border);
        SetAll([PrimaryText], palette.Text);
        SetAll(["TextFillColorSecondaryBrush"], palette.Secondary);
        SetAll(["TextFillColorTertiaryBrush"], palette.Tertiary);
        SetAll(["SystemFillColorSuccessBrush"], palette.Success);
        SetAll(["SystemFillColorCautionBrush"], palette.Caution);
        SetAll(["SystemFillColorCriticalBrush"], palette.Critical);
    }

    // The ground, and a title bar of the same color where Windows can do that.
    private static void Dress(Window window)
    {
        window.SetResourceReference(System.Windows.Controls.Control.BackgroundProperty, "BrandGround");
        nint handle = new WindowInteropHelper(window).Handle;
        if (handle == 0)
        {
            return;
        }
        if (SystemParameters.HighContrast)
        {
            Win32.ResetTitleBar(handle);
            return;
        }
        bool main = window is MainWindow;
        Win32.ColorTitleBar(handle, main ? BrandColor("BrandField") : Parse(palette.Ground),
            main ? BrandColor("BrandPaper") : Parse(palette.Text));
    }

    private static Color BrandColor(string key) => ((SolidColorBrush)Application.Current.FindResource(key)).Color;

    private static void SetAll(IEnumerable<string> keys, string color, double opacity = 1)
    {
        foreach (string key in keys)
        {
            Set(key, Parse(color), opacity);
        }
    }

    private static void Set(string key, Color color, double opacity = 1)
    {
        SolidColorBrush brush = new(color) { Opacity = opacity };
        brush.Freeze();
        Application.Current.Resources[key] = brush;
        replaced.Add(key);
    }

    private static Color Parse(string color) => (Color)ColorConverter.ConvertFromString(color);
}
