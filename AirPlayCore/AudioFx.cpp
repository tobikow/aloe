#include "AudioFx.h"

#include <Windows.h>
#include <math.h>
#include <string.h>

namespace {

const double kPi = 3.14159265358979323846;
const int kMaxChannels = 2;

struct Biquad
{
	double b0 = 1, b1 = 0, b2 = 0, a1 = 0, a2 = 0;
	bool active = false;
};

struct BiquadState
{
	double z1 = 0, z2 = 0;
};

SRWLOCK g_lock = SRWLOCK_INIT;
ApAudioFx g_pending = {};
bool g_dirty = false;

// Audio thread only.
ApAudioFx g_active = {};
bool g_haveActive = false;
int g_rate = 0;
Biquad g_filters[AP_EQ_BANDS];
BiquadState g_state[AP_EQ_BANDS][kMaxChannels];
double g_preampGain = 1.0;
double g_limiterGain = 1.0;
double g_ceiling = 32768.0;
double g_release = 0.0;
bool g_resetPending = false;

void ClearState()
{
	for (int i = 0; i < AP_EQ_BANDS; i++) {
		for (int c = 0; c < kMaxChannels; c++) {
			g_state[i][c] = BiquadState();
		}
	}
}

double Clamp(double value, double low, double high)
{
	return value < low ? low : value > high ? high : value;
}

// Robert Bristow-Johnson's audio EQ cookbook.
Biquad Design(const ApEqBand& band, int sampleRate)
{
	Biquad f;
	if (band.type <= AP_EQ_OFF || band.type > AP_EQ_NOTCH || sampleRate <= 0) {
		return f;
	}
	const double nyquist = sampleRate * 0.5;
	const double freq = Clamp(band.freq, 10.0, nyquist * 0.98);
	const double q = Clamp(band.q, 0.1, 18.0);
	const double gainDb = Clamp(band.gainDb, -24.0, 24.0);
	const double w0 = 2.0 * kPi * freq / sampleRate;
	const double cw = cos(w0);
	const double sw = sin(w0);
	const double alpha = sw / (2.0 * q);
	const double A = pow(10.0, gainDb / 40.0);

	double b0 = 1, b1 = 0, b2 = 0, a0 = 1, a1 = 0, a2 = 0;
	switch (band.type) {
	case AP_EQ_PEAK:
		if (fabs(gainDb) < 0.01) return f;
		b0 = 1 + alpha * A; b1 = -2 * cw; b2 = 1 - alpha * A;
		a0 = 1 + alpha / A; a1 = -2 * cw; a2 = 1 - alpha / A;
		break;
	case AP_EQ_LOW_SHELF: {
		if (fabs(gainDb) < 0.01) return f;
		const double s = 2 * sqrt(A) * alpha;
		b0 = A * ((A + 1) - (A - 1) * cw + s);
		b1 = 2 * A * ((A - 1) - (A + 1) * cw);
		b2 = A * ((A + 1) - (A - 1) * cw - s);
		a0 = (A + 1) + (A - 1) * cw + s;
		a1 = -2 * ((A - 1) + (A + 1) * cw);
		a2 = (A + 1) + (A - 1) * cw - s;
		break;
	}
	case AP_EQ_HIGH_SHELF: {
		if (fabs(gainDb) < 0.01) return f;
		const double s = 2 * sqrt(A) * alpha;
		b0 = A * ((A + 1) + (A - 1) * cw + s);
		b1 = -2 * A * ((A - 1) + (A + 1) * cw);
		b2 = A * ((A + 1) + (A - 1) * cw - s);
		a0 = (A + 1) - (A - 1) * cw + s;
		a1 = 2 * ((A - 1) - (A + 1) * cw);
		a2 = (A + 1) - (A - 1) * cw - s;
		break;
	}
	case AP_EQ_LOW_PASS:
		b0 = (1 - cw) / 2; b1 = 1 - cw; b2 = (1 - cw) / 2;
		a0 = 1 + alpha; a1 = -2 * cw; a2 = 1 - alpha;
		break;
	case AP_EQ_HIGH_PASS:
		b0 = (1 + cw) / 2; b1 = -(1 + cw); b2 = (1 + cw) / 2;
		a0 = 1 + alpha; a1 = -2 * cw; a2 = 1 - alpha;
		break;
	case AP_EQ_BAND_PASS:
		b0 = alpha; b1 = 0; b2 = -alpha;
		a0 = 1 + alpha; a1 = -2 * cw; a2 = 1 - alpha;
		break;
	case AP_EQ_NOTCH:
		b0 = 1; b1 = -2 * cw; b2 = 1;
		a0 = 1 + alpha; a1 = -2 * cw; a2 = 1 - alpha;
		break;
	}
	f.b0 = b0 / a0; f.b1 = b1 / a0; f.b2 = b2 / a0;
	f.a1 = a1 / a0; f.a2 = a2 / a0;
	f.active = true;
	return f;
}

void Rebuild(int sampleRate)
{
	for (int i = 0; i < AP_EQ_BANDS; i++) {
		const bool wasActive = g_filters[i].active;
		g_filters[i] = g_active.eqEnabled ? Design(g_active.bands[i], sampleRate) : Biquad();
		if (!wasActive) {
			for (int c = 0; c < kMaxChannels; c++) {
				g_state[i][c] = BiquadState();
			}
		}
	}
	g_preampGain = pow(10.0, Clamp(g_active.preampDb, -24.0, 24.0) / 20.0);
	g_ceiling = 32768.0 * pow(10.0, Clamp(g_active.limiterCeilingDb, -12.0, 0.0) / 20.0);
	// About 80 ms for the limiter to let go.
	g_release = sampleRate > 0 ? 1.0 - exp(-1.0 / (0.08 * sampleRate)) : 0.0;
	g_rate = sampleRate;
}

bool IsBypassed()
{
	if (!g_haveActive) return true;
	if (fabs(g_preampGain - 1.0) > 1e-6) return false;
	if (g_active.mono || fabs(g_active.stereoWidth - 1.0f) > 1e-4f) return false;
	if (g_active.limiterEnabled) return false;
	for (int i = 0; i < AP_EQ_BANDS; i++) {
		if (g_filters[i].active) return false;
	}
	return true;
}

} // namespace

void AudioFx_Set(const ApAudioFx* fx)
{
	if (fx == NULL) {
		return;
	}
	AcquireSRWLockExclusive(&g_lock);
	g_pending = *fx;
	g_dirty = true;
	ReleaseSRWLockExclusive(&g_lock);
}

void AudioFx_Reset()
{
	AcquireSRWLockExclusive(&g_lock);
	g_resetPending = true;
	ReleaseSRWLockExclusive(&g_lock);
}

void AudioFx_Process(float* samples, int frames, int channels, int sampleRate)
{
	if (samples == NULL || frames <= 0 || channels < 1 || channels > kMaxChannels) {
		return;
	}

	// Never wait on the UI thread here: if it holds the lock, the new settings
	// are picked up with the next buffer.
	if (TryAcquireSRWLockExclusive(&g_lock)) {
		if (g_dirty) {
			g_active = g_pending;
			g_haveActive = true;
			g_dirty = false;
			Rebuild(sampleRate);
		}
		if (g_resetPending) {
			ClearState();
			g_limiterGain = 1.0;
			g_resetPending = false;
		}
		ReleaseSRWLockExclusive(&g_lock);
	}
	if (g_haveActive && sampleRate != g_rate) {
		Rebuild(sampleRate);
	}
	if (IsBypassed()) {
		g_limiterGain = 1.0;
		return;
	}

	const bool stereo = channels == 2;
	const double width = Clamp(g_active.stereoWidth, 0.0, 2.0);
	const bool mono = g_active.mono != 0;
	const bool limit = g_active.limiterEnabled != 0;

	for (int n = 0; n < frames; n++) {
		float* frame = samples + n * channels;
		double ch[kMaxChannels];
		for (int c = 0; c < channels; c++) {
			ch[c] = frame[c] * g_preampGain;
		}

		for (int i = 0; i < AP_EQ_BANDS; i++) {
			const Biquad& f = g_filters[i];
			if (!f.active) continue;
			for (int c = 0; c < channels; c++) {
				BiquadState& s = g_state[i][c];
				const double x = ch[c];
				const double y = f.b0 * x + s.z1;
				s.z1 = f.b1 * x - f.a1 * y + s.z2;
				s.z2 = f.b2 * x - f.a2 * y;
				ch[c] = y;
			}
		}

		if (stereo) {
			if (mono) {
				const double m = (ch[0] + ch[1]) * 0.5;
				ch[0] = ch[1] = m;
			} else if (fabs(width - 1.0) > 1e-4) {
				const double mid = (ch[0] + ch[1]) * 0.5;
				const double side = (ch[0] - ch[1]) * 0.5 * width;
				ch[0] = mid + side;
				ch[1] = mid - side;
			}
		}

		if (limit) {
			double peak = 0.0;
			for (int c = 0; c < channels; c++) {
				const double a = fabs(ch[c]);
				if (a > peak) peak = a;
			}
			g_limiterGain += (1.0 - g_limiterGain) * g_release;
			if (peak * g_limiterGain > g_ceiling) {
				g_limiterGain = g_ceiling / peak;
			}
			for (int c = 0; c < channels; c++) {
				ch[c] *= g_limiterGain;
			}
		}

		for (int c = 0; c < channels; c++) {
			// Keeps a runaway filter from poisoning the stream.
			if (!(ch[c] == ch[c])) {
				ch[c] = 0.0;
				ClearState();
			}
			frame[c] = (float)ch[c];
		}
	}
}
