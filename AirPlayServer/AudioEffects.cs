using System;
using System.Collections.Generic;

namespace AirPlayServer;

// Band types, in the order the EQ window lists them. The values match
// AP_EQ_* in AudioFx.h.
internal enum EqBandType
{
    Off = 0,
    Peak = 1,
    LowShelf = 2,
    HighShelf = 3,
    LowPass = 4,
    HighPass = 5,
    BandPass = 6,
    Notch = 7,
}

internal sealed class EqBand
{
    public const float MinFreq = 20f;
    public const float MaxFreq = 20000f;
    public const float MinGain = -18f;
    public const float MaxGain = 18f;
    public const float MinQ = 0.1f;
    public const float MaxQ = 18f;

    public EqBandType Type;
    public float Freq;
    public float GainDb;
    public float Q;

    public EqBand(EqBandType type, float freq, float gainDb, float q)
    {
        Type = type;
        Freq = freq;
        GainDb = gainDb;
        Q = q;
    }

    public EqBand Clone() => new(Type, Freq, GainDb, Q);

    public void CopyFrom(EqBand other)
    {
        Type = other.Type;
        Freq = other.Freq;
        GainDb = other.GainDb;
        Q = other.Q;
    }

    public void Clamp()
    {
        if (Type < EqBandType.Off || Type > EqBandType.Notch)
        {
            Type = EqBandType.Off;
        }
        Freq = Math.Clamp(float.IsFinite(Freq) ? Freq : 1000f, MinFreq, MaxFreq);
        GainDb = Math.Clamp(float.IsFinite(GainDb) ? GainDb : 0f, MinGain, MaxGain);
        Q = Math.Clamp(float.IsFinite(Q) ? Q : 1f, MinQ, MaxQ);
    }

    // Only peak and shelf bands have a gain; the others are drawn on the 0 dB line.
    public bool HasGain => Type is EqBandType.Peak or EqBandType.LowShelf or EqBandType.HighShelf;
}

internal static class AudioEffects
{
    public static readonly string[] TypeNames =
    [
        "Off", "Peaking", "Low shelf", "High shelf", "Low pass", "High pass", "Band pass", "Notch",
    ];

    // Where the bands sit when nothing is boosted, like a fresh Parametric EQ 2.
    public static EqBand[] DefaultBands() =>
    [
        new(EqBandType.LowShelf, 60f, 0f, 0.7f),
        new(EqBandType.Peak, 150f, 0f, 1f),
        new(EqBandType.Peak, 400f, 0f, 1f),
        new(EqBandType.Peak, 1000f, 0f, 1f),
        new(EqBandType.Peak, 2500f, 0f, 1f),
        new(EqBandType.Peak, 6000f, 0f, 1f),
        new(EqBandType.HighShelf, 12000f, 0f, 0.7f),
    ];

    public sealed record Preset(string Name, Action<EqBand[]> Apply, float PreampDb = 0f);

    public static readonly IReadOnlyList<Preset> Presets =
    [
        new("Flat", _ => { }),
        new("Bass boost", b => { b[0].GainDb = 6f; b[0].Freq = 80f; }),
        new("Heavy bass", b =>
        {
            b[0].GainDb = 10f; b[0].Freq = 70f;
            b[1].GainDb = -2.5f; b[1].Freq = 250f; b[1].Q = 1.2f;
        }, -3f),
        new("Sub bass", b =>
        {
            b[0].Type = EqBandType.HighPass; b[0].Freq = 22f; b[0].Q = 0.7f;
            b[1].GainDb = 8f; b[1].Freq = 45f; b[1].Q = 1.2f;
        }, -3f),
        new("Loudness", b =>
        {
            b[0].GainDb = 5f; b[0].Freq = 80f;
            b[3].GainDb = -1.5f;
            b[6].GainDb = 4f; b[6].Freq = 10000f;
        }),
        new("Vocals", b =>
        {
            b[1].GainDb = -2f; b[1].Freq = 250f;
            b[4].GainDb = 3f; b[4].Freq = 3000f; b[4].Q = 0.8f;
        }),
        new("Treble", b => { b[6].GainDb = 5f; b[6].Freq = 8000f; }),
        new("Old phone", b =>
        {
            b[0].Type = EqBandType.HighPass; b[0].Freq = 400f; b[0].Q = 0.9f;
            b[6].Type = EqBandType.LowPass; b[6].Freq = 3400f; b[6].Q = 0.9f;
            b[3].GainDb = 4f; b[3].Freq = 1500f;
        }),
    ];

    public static EqBand[] PresetBands(Preset preset)
    {
        EqBand[] bands = DefaultBands();
        preset.Apply(bands);
        return bands;
    }

    public static ApAudioFx ToNative(Settings settings)
    {
        ApAudioFx fx = new()
        {
            EqEnabled = settings.EqEnabled ? 1 : 0,
            PreampDb = settings.PreampDb,
            StereoWidth = settings.StereoWidth / 100f,
            Mono = settings.Mono ? 1 : 0,
            LimiterEnabled = settings.LimiterEnabled ? 1 : 0,
            LimiterCeilingDb = settings.LimiterCeilingDb,
        };
        for (int i = 0; i < Native.EqBands; i++)
        {
            EqBand band = settings.EqBands[i];
            fx.Bands[i] = new ApEqBand
            {
                Type = (int)band.Type,
                Freq = band.Freq,
                GainDb = band.GainDb,
                Q = band.Q,
            };
        }
        return fx;
    }

    public static unsafe void Push(Settings settings)
    {
        ApAudioFx fx = ToNative(settings);
        Native.SetAudioFx(&fx);
    }

    // The response of the whole EQ at a frequency, for drawing. Uses the same
    // cookbook filters as AudioFx.cpp at 48 kHz.
    public static double ResponseDb(IReadOnlyList<EqBand> bands, double freq)
    {
        double total = 0;
        foreach (EqBand band in bands)
        {
            total += BandResponseDb(band, freq);
        }
        return total;
    }

    public static double BandResponseDb(EqBand band, double freq)
    {
        if (!Design(band, 48000, out double b0, out double b1, out double b2, out double a1, out double a2))
        {
            return 0;
        }
        double w = 2 * Math.PI * freq / 48000;
        double cos1 = Math.Cos(w), sin1 = Math.Sin(w);
        double cos2 = Math.Cos(2 * w), sin2 = Math.Sin(2 * w);
        double numRe = b0 + b1 * cos1 + b2 * cos2;
        double numIm = -(b1 * sin1 + b2 * sin2);
        double denRe = 1 + a1 * cos1 + a2 * cos2;
        double denIm = -(a1 * sin1 + a2 * sin2);
        double mag2 = (numRe * numRe + numIm * numIm) / Math.Max(denRe * denRe + denIm * denIm, 1e-30);
        return 10 * Math.Log10(Math.Max(mag2, 1e-12));
    }

    private static bool Design(EqBand band, int rate, out double b0, out double b1, out double b2,
        out double a1, out double a2)
    {
        b0 = 1; b1 = 0; b2 = 0; a1 = 0; a2 = 0;
        if (band.Type == EqBandType.Off)
        {
            return false;
        }
        double freq = Math.Clamp(band.Freq, 10.0, rate * 0.49);
        double q = Math.Clamp(band.Q, 0.1, 18.0);
        double gain = band.GainDb;
        double w0 = 2 * Math.PI * freq / rate;
        double cw = Math.Cos(w0), sw = Math.Sin(w0);
        double alpha = sw / (2 * q);
        double a = Math.Pow(10, gain / 40);
        double a0;
        switch (band.Type)
        {
            case EqBandType.Peak:
                b0 = 1 + alpha * a; b1 = -2 * cw; b2 = 1 - alpha * a;
                a0 = 1 + alpha / a; a1 = -2 * cw; a2 = 1 - alpha / a;
                break;
            case EqBandType.LowShelf:
            {
                double s = 2 * Math.Sqrt(a) * alpha;
                b0 = a * ((a + 1) - (a - 1) * cw + s);
                b1 = 2 * a * ((a - 1) - (a + 1) * cw);
                b2 = a * ((a + 1) - (a - 1) * cw - s);
                a0 = (a + 1) + (a - 1) * cw + s;
                a1 = -2 * ((a - 1) + (a + 1) * cw);
                a2 = (a + 1) + (a - 1) * cw - s;
                break;
            }
            case EqBandType.HighShelf:
            {
                double s = 2 * Math.Sqrt(a) * alpha;
                b0 = a * ((a + 1) + (a - 1) * cw + s);
                b1 = -2 * a * ((a - 1) + (a + 1) * cw);
                b2 = a * ((a + 1) + (a - 1) * cw - s);
                a0 = (a + 1) - (a - 1) * cw + s;
                a1 = 2 * ((a - 1) - (a + 1) * cw);
                a2 = (a + 1) - (a - 1) * cw - s;
                break;
            }
            case EqBandType.LowPass:
                b0 = (1 - cw) / 2; b1 = 1 - cw; b2 = (1 - cw) / 2;
                a0 = 1 + alpha; a1 = -2 * cw; a2 = 1 - alpha;
                break;
            case EqBandType.HighPass:
                b0 = (1 + cw) / 2; b1 = -(1 + cw); b2 = (1 + cw) / 2;
                a0 = 1 + alpha; a1 = -2 * cw; a2 = 1 - alpha;
                break;
            case EqBandType.BandPass:
                b0 = alpha; b1 = 0; b2 = -alpha;
                a0 = 1 + alpha; a1 = -2 * cw; a2 = 1 - alpha;
                break;
            case EqBandType.Notch:
                b0 = 1; b1 = -2 * cw; b2 = 1;
                a0 = 1 + alpha; a1 = -2 * cw; a2 = 1 - alpha;
                break;
            default:
                return false;
        }
        b0 /= a0; b1 /= a0; b2 /= a0; a1 /= a0; a2 /= a0;
        return true;
    }
}
