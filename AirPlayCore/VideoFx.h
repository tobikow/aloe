#pragma once

#include <Windows.h>
#include <stdint.h>

// Picture filters for the mirrored video. They run on the decoded YUV 4:2:0
// frame right before it is uploaded, so the receiver window and the clean feed
// show the same picture. The settings come from the UI through ap_set_video_fx
// and may change at any time; the render thread picks them up on its next pass.

#define AP_INVERT_OFF 0
#define AP_INVERT_ALL 1          // A photographic negative
#define AP_INVERT_BRIGHTNESS 2   // Light and dark swap, colors keep their hue

// Mirrored by Native.cs. Keep the field order and types identical.
typedef struct ApVideoFx
{
	int enabled;        // 0 skips everything but mirror and flip
	int brightness;     // -100..100
	int contrast;       // -100..100
	int gamma;          // 40..250 percent, above 100 brightens the midtones
	int shadows;        // -100..100, above 0 brightens dark areas
	int highlights;     // -100..100, below 0 darkens bright areas
	int saturation;     // 0..200 percent
	int temperature;    // -100 cool .. 100 warm
	int tint;           // -100 green .. 100 magenta
	int sharpness;      // 0..100
	int denoise;        // 0..100
	int invert;         // AP_INVERT_*
	int mirror;         // Swaps left and right on screen
	int flip;           // Swaps top and bottom on screen
} ApVideoFx;

// Takes over new settings; values out of range are clamped. Any thread.
// Returns false if nothing changed.
bool VideoFx_Set(const ApVideoFx* fx);

// Render thread only.
class CVideoFx
{
public:
	CVideoFx();
	~CVideoFx();

	// Picks up the settings last given to VideoFx_Set. Returns true if they
	// changed, in which case the frame on screen has to be filtered again.
	bool Refresh();
	const ApVideoFx& Settings() const { return m_fx; }

	// Filters a frame of tightly packed planes. result points at the planes to
	// show: the source's own where nothing changes them, otherwise buffers that
	// stay valid until the next call.
	void Apply(const uint8_t* const source[3], int width, int height, const uint8_t* result[3]);
	void Release();

private:
	struct SJob
	{
		const uint8_t* source[3];
		int width;
		int height;
		int stripes;
	};

	CVideoFx(const CVideoFx&);
	CVideoFx& operator=(const CVideoFx&);

	static VOID CALLBACK WorkCallback(PTP_CALLBACK_INSTANCE instance, PVOID context, PTP_WORK work);
	void BuildTables();
	bool EnsureBuffers(int width, int height);
	void RunStripes();
	void FilterStripe(int stripe);

	ApVideoFx m_fx;
	LONG m_version;

	// Derived from m_fx by BuildTables
	bool m_lumaCurve;          // m_curve changes something
	bool m_detail;             // Sharpness or noise reduction is on
	bool m_chroma;             // m_matrix or m_chromaFromLuma changes something
	uint8_t m_curve[256];
	int m_sharpenAmount;
	int m_denoiseThreshold;
	int m_denoiseAmount;
	short m_matrix[2][2];      // Q12, from U/V to U/V around 128
	short m_chromaFromLuma[2]; // Q12, tints greys

	uint8_t* m_plane[3];
	int m_width;
	int m_height;

	PTP_WORK m_work;
	int m_maxStripes;
	SJob m_job;
	volatile LONG m_nextStripe;
};
