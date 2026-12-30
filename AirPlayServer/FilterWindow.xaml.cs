using System;
using System.ComponentModel;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;

namespace AirPlayServer;

// Changes apply while you make them, like the rest of the settings.
public partial class FilterWindow : Window
{
    private const string CustomPreset = "Custom";

    private static readonly DependencyPropertyDescriptor PressedProperty =
        DependencyPropertyDescriptor.FromProperty(ButtonBase.IsPressedProperty, typeof(Button));

    private readonly Settings settings;
    private readonly Action applySettings;
    private readonly Slider[] sliders = new Slider[VideoFilters.Controls.Count];
    private readonly TextBlock[] values = new TextBlock[VideoFilters.Controls.Count];
    private bool suppressEvents = true;

    internal FilterWindow(Settings settings, Action applySettings)
    {
        this.settings = settings;
        this.applySettings = applySettings;
        InitializeComponent();

        foreach (VideoFilters.Preset preset in VideoFilters.Presets)
        {
            PresetCombo.Items.Add(preset.Name);
        }
        PresetCombo.Items.Add(CustomPreset);
        foreach (string name in VideoFilters.InvertNames)
        {
            InvertCombo.Items.Add(name);
        }
        AddSliders();
        // Covers the mouse and the space bar, and ends when the mouse leaves.
        PressedProperty.AddValueChanged(CompareButton, Compare_PressedChanged);
        ShowSettings();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        Win32.RemoveMinimizeAndMaximize(new WindowInteropHelper(this).Handle);
    }

    protected override void OnClosed(EventArgs e)
    {
        PressedProperty.RemoveValueChanged(CompareButton, Compare_PressedChanged);
        VideoFilters.Push(settings);
        base.OnClosed(e);
    }

    internal void ShowVideoState(bool videoShown)
    {
        NoVideoText.Visibility = videoShown ? Visibility.Collapsed : Visibility.Visible;
    }

    internal void ShowSettings()
    {
        suppressEvents = true;
        EnabledCheck.IsChecked = settings.FiltersEnabled;
        PresetCombo.SelectedIndex = settings.FilterPreset >= 0 ? settings.FilterPreset : PresetCombo.Items.Count - 1;
        foreach (VideoFilters.Control control in VideoFilters.Controls)
        {
            int index = (int)control.Filter;
            sliders[index].Value = settings.Filters[index];
            values[index].Text = control.Format(settings.Filters[index]);
        }
        InvertCombo.SelectedIndex = (int)settings.FilterInvert;
        MirrorCheck.IsChecked = settings.MirrorVideo;
        FlipCheck.IsChecked = settings.FlipVideo;
        suppressEvents = false;
    }

    private void AddSliders()
    {
        string? group = null;
        StackPanel rows = new();
        foreach (VideoFilters.Control control in VideoFilters.Controls)
        {
            if (control.Group != group)
            {
                group = control.Group;
                rows = new StackPanel();
                Groups.Children.Add(new TextBlock
                {
                    Text = group,
                    Style = (Style)FindResource("SectionHeader"),
                });
                Groups.Children.Add(new Border { Style = (Style)FindResource("Card"), Child = rows });
            }
            rows.Children.Add(CreateRow(control, rows.Children.Count == 0));
        }
    }

    private Grid CreateRow(VideoFilters.Control control, bool first)
    {
        int index = (int)control.Filter;
        Style description = (Style)FindResource("Description");

        StackPanel label = new()
        {
            Margin = new Thickness(0, 0, 16, 0),
            Background = System.Windows.Media.Brushes.Transparent,
            ToolTip = "Double-click to reset",
        };
        label.Children.Add(new TextBlock { Text = control.Label });
        label.Children.Add(new TextBlock { Text = control.Hint, Style = description });

        Slider slider = new()
        {
            Minimum = control.Min,
            Maximum = control.Max,
            IsSnapToTickEnabled = true,
            TickFrequency = 1,
            LargeChange = 10,
            VerticalAlignment = VerticalAlignment.Center,
        };
        AutomationProperties.SetName(slider, control.Label);
        slider.ValueChanged += (_, _) => SetValue(control, (int)Math.Round(slider.Value));
        label.MouseLeftButtonDown += (_, e) =>
        {
            if (e.ClickCount == 2)
            {
                slider.Value = control.Default;
            }
        };
        sliders[index] = slider;

        TextBlock value = new()
        {
            Style = description,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
        };
        values[index] = value;

        Grid row = new() { Margin = new Thickness(0, first ? 0 : 10, 0, 0) };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(190) });
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(56) });
        Grid.SetColumn(slider, 1);
        Grid.SetColumn(value, 2);
        row.Children.Add(label);
        row.Children.Add(slider);
        row.Children.Add(value);
        return row;
    }

    // Touching a filter turns the filters on; otherwise nothing would happen.
    private void ApplyChange(bool custom)
    {
        if (custom)
        {
            settings.FilterPreset = -1;
        }
        settings.FiltersEnabled = true;
        ShowSettings();
        applySettings();
    }

    private void SetValue(VideoFilters.Control control, int value)
    {
        if (suppressEvents || settings.Filters[(int)control.Filter] == value)
        {
            return;
        }
        settings.Filters[(int)control.Filter] = value;
        ApplyChange(custom: true);
    }

    private void Enabled_Changed(object sender, RoutedEventArgs e)
    {
        if (suppressEvents)
        {
            return;
        }
        settings.FiltersEnabled = EnabledCheck.IsChecked == true;
        applySettings();
    }

    private void Preset_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (suppressEvents || PresetCombo.SelectedIndex < 0 || PresetCombo.SelectedIndex >= VideoFilters.Presets.Count)
        {
            return;
        }
        VideoFilters.ApplyPreset(settings, PresetCombo.SelectedIndex);
        ApplyChange(custom: false);
    }

    private void Invert_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (suppressEvents || InvertCombo.SelectedIndex < 0)
        {
            return;
        }
        settings.FilterInvert = (InvertMode)InvertCombo.SelectedIndex;
        ApplyChange(custom: true);
    }

    private void Orientation_Changed(object sender, RoutedEventArgs e)
    {
        if (suppressEvents)
        {
            return;
        }
        settings.MirrorVideo = MirrorCheck.IsChecked == true;
        settings.FlipVideo = FlipCheck.IsChecked == true;
        applySettings();
    }

    private void Reset_Click(object sender, RoutedEventArgs e)
    {
        VideoFilters.ApplyPreset(settings, 0);
        settings.MirrorVideo = false;
        settings.FlipVideo = false;
        ApplyChange(custom: false);
    }

    private void Compare_PressedChanged(object? sender, EventArgs e)
    {
        VideoFilters.Push(settings, showOriginal: CompareButton.IsPressed);
    }
}
