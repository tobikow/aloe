#pragma once

// Audio effects applied to the receiver's output: a seven band parametric EQ
// (modelled on FL Studio's Fruity Parametric EQ 2), preamp, stereo width,
// mono and a peak limiter. The settings come from the UI through
// ap_set_audio_fx and may change at any time; the audio callback picks them up
// on its next buffer.

#define AP_EQ_BANDS 7

#define AP_EQ_OFF 0
#define AP_EQ_PEAK 1
#define AP_EQ_LOW_SHELF 2
#define AP_EQ_HIGH_SHELF 3
#define AP_EQ_LOW_PASS 4
#define AP_EQ_HIGH_PASS 5
#define AP_EQ_BAND_PASS 6
#define AP_EQ_NOTCH 7

// Mirrored by Native.cs. Keep the field order and types identical.
typedef struct ApEqBand
{
	int type;       // AP_EQ_*
	float freq;     // Hz, 20..20000
	float gainDb;   // -18..18, used by peak and shelf bands
	float q;        // 0.1..18
} ApEqBand;

typedef struct ApAudioFx
{
	int eqEnabled;
	float preampDb;           // -18..18
	ApEqBand bands[AP_EQ_BANDS];
	float stereoWidth;        // 0 = mono, 1 = unchanged, 2 = twice as wide
	int mono;
	int limiterEnabled;
	float limiterCeilingDb;   // -12..0
} ApAudioFx;

void AudioFx_Set(const ApAudioFx* fx);
// Processes interleaved float samples (full scale = 32768) in place.
// Called on the audio thread only.
void AudioFx_Process(float* samples, int frames, int channels, int sampleRate);
// Clears the filter history, for example after a flush.
void AudioFx_Reset();
