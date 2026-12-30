using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;

namespace AirPlayServer;

// Changes apply while you make them, like the rest of the settings.
public partial class EqWindow : Window
{
    private const string CustomPreset = "Custom";

    private readonly Settings settings;
    private readonly Action applySettings;
    private readonly Button[] bandButtons = new Button[Native.EqBands];
    private int band;
    private bool suppressEvents = true;

    internal EqWindow(Settings settings, Action applySettings)
    {
        this.settings = settings;
        this.applySettings = applySettings;
        InitializeComponent();

        foreach (AudioEffects.Preset preset in AudioEffects.Presets)
        {
            PresetCombo.Items.Add(preset.Name);
        }
        PresetCombo.Items.Add(CustomPreset);
        foreach (string name in AudioEffects.TypeNames)
        {
            TypeCombo.Items.Add(name);
        }
        for (int i = 0; i < Native.EqBands; i++)
        {
            int index = i;
            Color c = EqGraph.BandColors[i];
            Button button = new()
            {
                Content = $"{i + 1}",
                Margin = new Thickness(i == 0 ? 0 : 2, 0, i == Native.EqBands - 1 ? 0 : 2, 0),
                HorizontalAlignment = HorizontalAlignment.Stretch,
                BorderBrush = new SolidColorBrush(c),
                ToolTip = $"Band {i + 1}",
            };
            button.Click += (_, _) => SelectBand(index);
            bandButtons[i] = button;
            BandButtons.Children.Add(button);
        }

        Graph.SetBands(settings.EqBands);
        Graph.BandChanged += index =>
        {
            MarkCustom();
            if (index == band)
            {
                ShowBand();
            }
            Apply();
        };
        Graph.SelectionChanged += SelectBand;

        EqEnabledCheck.IsChecked = settings.EqEnabled;
        Graph.EqEnabled = settings.EqEnabled;
        PresetCombo.SelectedIndex = settings.EqPreset >= 0 ? settings.EqPreset : PresetCombo.Items.Count - 1;
        PreampSlider.Value = settings.PreampDb;
        WidthSlider.Value = settings.StereoWidth;
        MonoCheck.IsChecked = settings.Mono;
        LimiterCheck.IsChecked = settings.LimiterEnabled;
        CeilingSlider.Value = settings.LimiterCeilingDb;
        suppressEvents = false;

        SelectBand(0);
        ShowOutput();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        Win32.RemoveMinimizeAndMaximize(new WindowInteropHelper(this).Handle);
    }

    private void Apply() => applySettings();

    private void MarkCustom()
    {
        if (settings.EqPreset == -1)
        {
            return;
        }
        settings.EqPreset = -1;
        suppressEvents = true;
        PresetCombo.SelectedIndex = PresetCombo.Items.Count - 1;
        suppressEvents = false;
    }

    private void SelectBand(int index)
    {
        band = Math.Clamp(index, 0, Native.EqBands - 1);
        Graph.Selected = band;
        for (int i = 0; i < bandButtons.Length; i++)
        {
            bandButtons[i].BorderThickness = new Thickness(i == band ? 2 : 1);
            bandButtons[i].FontWeight = i == band ? FontWeights.Bold : FontWeights.Normal;
        }
        ShowBand();
    }

    // Sliders for frequency and Q move on a log scale, like the knobs in FL Studio.
    private static double ToSlider(double value, double min, double max) =>
        1000 * Math.Log(value / min) / Math.Log(max / min);

    private static double FromSlider(double position, double min, double max) =>
        min * Math.Pow(max / min, position / 1000);

    private void ShowBand()
    {
        EqBand b = settings.EqBands[band];
        suppressEvents = true;
        BandDot.Fill = new SolidColorBrush(EqGraph.BandColors[band]);
        BandTitle.Text = $"Band {band + 1}";
        TypeCombo.SelectedIndex = (int)b.Type;
        FreqSlider.Value = ToSlider(b.Freq, EqBand.MinFreq, EqBand.MaxFreq);
        GainSlider.Value = b.GainDb;
        QSlider.Value = ToSlider(b.Q, EqBand.MinQ, EqBand.MaxQ);
        GainSlider.IsEnabled = b.HasGain;
        FreqSlider.IsEnabled = QSlider.IsEnabled = b.Type != EqBandType.Off;
        suppressEvents = false;
        FreqText.Text = b.Freq >= 1000 ? $"{b.Freq / 1000:0.00} kHz" : $"{b.Freq:0} Hz";
        GainText.Text = b.HasGain ? $"{b.GainDb:+0.0;-0.0;0.0} dB" : "-";
        QText.Text = $"{b.Q:0.00}";
    }

    private void ShowOutput()
    {
        PreampText.Text = $"{settings.PreampDb:+0.0;-0.0;0.0} dB";
        WidthText.Text = $"{settings.StereoWidth}%";
        CeilingText.Text = $"{settings.LimiterCeilingDb:0.0} dB";
        WidthSlider.IsEnabled = !settings.Mono;
        CeilingSlider.IsEnabled = settings.LimiterEnabled;
    }

    private void EqEnabled_Click(object sender, RoutedEventArgs e)
    {
        settings.EqEnabled = EqEnabledCheck.IsChecked == true;
        Graph.EqEnabled = settings.EqEnabled;
        Apply();
    }

    private void Preset_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (suppressEvents || PresetCombo.SelectedIndex < 0 || PresetCombo.SelectedIndex >= AudioEffects.Presets.Count)
        {
            return;
        }
        ApplyPreset(PresetCombo.SelectedIndex);
    }

    private void ApplyPreset(int index)
    {
        AudioEffects.Preset preset = AudioEffects.Presets[index];
        EqBand[] bands = AudioEffects.PresetBands(preset);
        for (int i = 0; i < Native.EqBands; i++)
        {
            settings.EqBands[i].CopyFrom(bands[i]);
        }
        settings.EqPreset = index;
        settings.PreampDb = preset.PreampDb;
        settings.EqEnabled = true;
        suppressEvents = true;
        EqEnabledCheck.IsChecked = true;
        PreampSlider.Value = settings.PreampDb;
        suppressEvents = false;
        Graph.EqEnabled = true;
        Graph.Refresh();
        ShowBand();
        ShowOutput();
        Apply();
    }

    private void Reset_Click(object sender, RoutedEventArgs e)
    {
        settings.StereoWidth = 100;
        settings.Mono = false;
        suppressEvents = true;
        WidthSlider.Value = 100;
        MonoCheck.IsChecked = false;
        suppressEvents = false;
        suppressEvents = true;
        PresetCombo.SelectedIndex = 0;
        suppressEvents = false;
        ApplyPreset(0);
        ShowOutput();
        Apply();
    }

    private void Type_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (suppressEvents || TypeCombo.SelectedIndex < 0)
        {
            return;
        }
        EqBand b = settings.EqBands[band];
        b.Type = (EqBandType)TypeCombo.SelectedIndex;
        if ((b.Type is EqBandType.LowShelf or EqBandType.HighShelf or EqBandType.LowPass or EqBandType.HighPass)
            && b.Q > 2)
        {
            b.Q = 0.7f;
        }
        MarkCustom();
        Graph.Refresh();
        ShowBand();
        Apply();
    }

    private void BandSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (suppressEvents)
        {
            return;
        }
        EqBand b = settings.EqBands[band];
        if (sender == FreqSlider)
        {
            double freq = FromSlider(FreqSlider.Value, EqBand.MinFreq, EqBand.MaxFreq);
            b.Freq = (float)Math.Round(freq, freq < 100 ? 1 : 0);
        }
        else if (sender == GainSlider)
        {
            b.GainDb = (float)(Math.Round(GainSlider.Value * 10) / 10);
        }
        else if (sender == QSlider)
        {
            b.Q = (float)Math.Round(FromSlider(QSlider.Value, EqBand.MinQ, EqBand.MaxQ), 2);
        }
        b.Clamp();
        MarkCustom();
        Graph.Refresh();
        ShowBand();
        Apply();
    }

    private void Output_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (suppressEvents)
        {
            return;
        }
        settings.PreampDb = (float)(Math.Round(PreampSlider.Value * 10) / 10);
        settings.StereoWidth = (int)Math.Round(WidthSlider.Value);
        settings.LimiterCeilingDb = (float)(Math.Round(CeilingSlider.Value * 10) / 10);
        ShowOutput();
        Apply();
    }

    private void Output_Click(object sender, RoutedEventArgs e)
    {
        settings.Mono = MonoCheck.IsChecked == true;
        settings.LimiterEnabled = LimiterCheck.IsChecked == true;
        ShowOutput();
        Apply();
    }
}
