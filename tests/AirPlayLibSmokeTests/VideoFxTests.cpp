#include "VideoFxTests.h"

#include <stdio.h>
#include <stdlib.h>
#include <string.h>

#include <vector>

#include "VideoFx.h"

namespace {

#define CHECK(condition) \
	do { \
		if (!(condition)) { \
			fprintf(stderr, "%s(%d): check failed: %s\n", __FILE__, __LINE__, #condition); \
			fflush(stderr); \
			exit(1); \
		} \
	} while (0)

struct Frame {
	int width;
	int height;
	std::vector<uint8_t> plane[3];

	Frame(int w, int h) : width(w), height(h)
	{
		plane[0].resize((size_t)w * h);
		plane[1].resize((size_t)((w + 1) / 2) * ((h + 1) / 2));
		plane[2].resize(plane[1].size());
	}

	void fill(int y, int u, int v)
	{
		memset(plane[0].data(), y, plane[0].size());
		memset(plane[1].data(), u, plane[1].size());
		memset(plane[2].data(), v, plane[2].size());
	}

	void fillNoise(unsigned int seed)
	{
		for (int p = 0; p < 3; p++) {
			for (size_t i = 0; i < plane[p].size(); i++) {
				seed = seed * 1664525u + 1013904223u;
				plane[p][i] = (uint8_t)(seed >> 24);
			}
		}
	}
};

ApVideoFx neutral()
{
	ApVideoFx fx = {};
	fx.enabled = 1;
	fx.gamma = 100;
	fx.saturation = 100;
	return fx;
}

// Filters the frame and returns a copy of the result.
Frame apply(CVideoFx& filter, const ApVideoFx& fx, const Frame& source)
{
	VideoFx_Set(&fx);
	filter.Refresh();
	const uint8_t* in[3] = { source.plane[0].data(), source.plane[1].data(), source.plane[2].data() };
	const uint8_t* out[3] = {};
	filter.Apply(in, source.width, source.height, out);
	Frame result(source.width, source.height);
	for (int p = 0; p < 3; p++) {
		memcpy(result.plane[p].data(), out[p], result.plane[p].size());
	}
	return result;
}

bool same(const Frame& a, const Frame& b)
{
	return a.plane[0] == b.plane[0] && a.plane[1] == b.plane[1] && a.plane[2] == b.plane[2];
}

bool isNear(int value, int expected, int tolerance)
{
	return abs(value - expected) <= tolerance;
}

// The color of a flat frame after filtering, as full-range BT.601 RGB.
void filteredRgb(CVideoFx& filter, const ApVideoFx& fx, int y, int u, int v, int rgb[3])
{
	Frame frame(64, 64);
	frame.fill(y, u, v);
	Frame out = apply(filter, fx, frame);
	const double oy = out.plane[0][100], ou = out.plane[1][100] - 128.0, ov = out.plane[2][100] - 128.0;
	const double values[3] = { oy + 1.402 * ov, oy - 0.344136 * ou - 0.714136 * ov, oy + 1.772 * ou };
	for (int i = 0; i < 3; i++) {
		rgb[i] = (int)(values[i] < 0 ? 0 : values[i] > 255 ? 255 : values[i] + 0.5);
	}
}

void checkNeutral(CVideoFx& filter)
{
	Frame noise(321, 243);
	noise.fillNoise(1);
	const uint8_t* in[3] = { noise.plane[0].data(), noise.plane[1].data(), noise.plane[2].data() };
	const uint8_t* out[3] = {};

	// Neutral settings, and any settings while switched off, cost nothing.
	ApVideoFx fx = neutral();
	VideoFx_Set(&fx);
	filter.Refresh();
	filter.Apply(in, noise.width, noise.height, out);
	CHECK(out[0] == in[0] && out[1] == in[1] && out[2] == in[2]);

	fx.contrast = 50;
	fx.denoise = 50;
	fx.temperature = 80;
	fx.invert = AP_INVERT_ALL;
	fx.enabled = 0;
	fx.mirror = 1;
	CHECK(VideoFx_Set(&fx));
	CHECK(!VideoFx_Set(&fx));
	CHECK(filter.Refresh());
	CHECK(!filter.Refresh());
	CHECK(filter.Settings().mirror == 1);
	filter.Apply(in, noise.width, noise.height, out);
	CHECK(out[0] == in[0] && out[1] == in[1] && out[2] == in[2]);
}

void checkTones(CVideoFx& filter)
{
	// A ramp through every luma value stays in order under any tone setting.
	Frame ramp(256, 64);
	ramp.fill(0, 128, 128);
	for (size_t i = 0; i < ramp.plane[0].size(); i++) {
		ramp.plane[0][i] = (uint8_t)(i % 256);
	}
	for (int i = 0; i < 81; i++) {
		ApVideoFx fx = neutral();
		fx.shadows = (i % 3 - 1) * 100;
		fx.highlights = (i / 3 % 3 - 1) * 100;
		fx.contrast = (i / 9 % 3 - 1) * 100;
		fx.gamma = i / 27 == 0 ? 40 : i / 27 == 1 ? 100 : 250;
		Frame out = apply(filter, fx, ramp);
		for (int x = 1; x < 256; x++) {
			CHECK(out.plane[0][x] >= out.plane[0][x - 1]);
		}
		if (fx.contrast == 0) {
			CHECK(out.plane[0][0] == 0 && out.plane[0][255] == 255);
		}
	}

	ApVideoFx fx = neutral();
	fx.shadows = 100;
	Frame out = apply(filter, fx, ramp);
	CHECK(out.plane[0][50] > 80 && isNear(out.plane[0][240], 240, 2));
	fx = neutral();
	fx.highlights = -100;
	out = apply(filter, fx, ramp);
	CHECK(out.plane[0][200] < 170 && isNear(out.plane[0][15], 15, 2));
}

void checkColors(CVideoFx& filter)
{
	int rgb[3];

	// Grey stays grey, black and white.
	ApVideoFx fx = neutral();
	fx.saturation = 0;
	filteredRgb(filter, fx, 90, 200, 60, rgb);
	CHECK(rgb[0] == 90 && rgb[1] == 90 && rgb[2] == 90);

	// Pure red is (76, 85, 255) in YUV; its negative is cyan.
	fx = neutral();
	fx.invert = AP_INVERT_ALL;
	filteredRgb(filter, fx, 76, 85, 255, rgb);
	CHECK(rgb[0] <= 3 && rgb[1] >= 252 && rgb[2] >= 252);
	// With the hue kept, white turns black and red stays reddish.
	fx.invert = AP_INVERT_BRIGHTNESS;
	filteredRgb(filter, fx, 255, 128, 128, rgb);
	CHECK(rgb[0] == 0 && rgb[1] == 0 && rgb[2] == 0);
	filteredRgb(filter, fx, 76, 85, 255, rgb);
	CHECK(rgb[0] > rgb[1] + 60 && rgb[0] > rgb[2] + 60);

	// White balance: the strongest channel is kept, the others go down by the
	// same factor at every brightness, and black stays black.
	fx = neutral();
	fx.temperature = 100;
	filteredRgb(filter, fx, 255, 128, 128, rgb);
	CHECK(isNear(rgb[0], 255, 2) && isNear(rgb[1], 204, 2) && isNear(rgb[2], 102, 3));
	filteredRgb(filter, fx, 128, 128, 128, rgb);
	CHECK(isNear(rgb[0], 128, 2) && isNear(rgb[1], 102, 2) && isNear(rgb[2], 51, 3));
	filteredRgb(filter, fx, 0, 128, 128, rgb);
	CHECK(rgb[0] == 0 && rgb[1] == 0 && rgb[2] == 0);
	fx.temperature = -100;
	filteredRgb(filter, fx, 200, 128, 128, rgb);
	CHECK(isNear(rgb[2], 200, 2) && rgb[0] < rgb[1] && rgb[1] < rgb[2]);
	fx = neutral();
	fx.tint = 100;
	filteredRgb(filter, fx, 200, 128, 128, rgb);
	CHECK(isNear(rgb[0], 200, 2) && isNear(rgb[1], 150, 2) && isNear(rgb[2], 200, 2));
}

void checkDetail(CVideoFx& filter)
{
	// Flat areas are left alone by both; an edge gets steeper when sharpened
	// and survives noise reduction.
	Frame edge(64, 64);
	edge.fill(60, 128, 128);
	for (size_t i = 0; i < edge.plane[0].size(); i++) {
		if (i % 64 >= 32) {
			edge.plane[0][i] = 180;
		}
	}
	ApVideoFx fx = neutral();
	fx.sharpness = 50;
	Frame out = apply(filter, fx, edge);
	CHECK(out.plane[0][64 * 30 + 10] == 60 && out.plane[0][64 * 30 + 50] == 180);
	CHECK(out.plane[0][64 * 30 + 31] < 60 && out.plane[0][64 * 30 + 32] > 180);
	fx = neutral();
	fx.denoise = 100;
	CHECK(same(apply(filter, fx, edge), edge));

	// Noise of a few levels gets much weaker.
	Frame noise(128, 128);
	noise.fillNoise(7);
	for (size_t i = 0; i < noise.plane[0].size(); i++) {
		noise.plane[0][i] = (uint8_t)(120 + noise.plane[0][i] % 9);
	}
	out = apply(filter, fx, noise);
	long before = 0, after = 0;
	for (size_t i = 0; i < noise.plane[0].size(); i++) {
		before += abs(noise.plane[0][i] - 124);
		after += abs(out.plane[0][i] - 124);
	}
	CHECK(after * 2 < before);
}

ApVideoFx everything()
{
	ApVideoFx fx = neutral();
	fx.brightness = 10;
	fx.contrast = 35;
	fx.gamma = 130;
	fx.shadows = 40;
	fx.highlights = -30;
	fx.saturation = 170;
	fx.temperature = 45;
	fx.tint = -35;
	fx.sharpness = 80;
	fx.denoise = 60;
	return fx;
}

// A pixel depends on its surroundings only, never on its place in the frame:
// vector or scalar part of a row, stripe borders, odd sizes.
void checkPlacement(CVideoFx& filter)
{
	const ApVideoFx fx = everything();
	Frame big(418, 1030);
	big.fillNoise(3);
	const Frame bigOut = apply(filter, fx, big);

	const int widths[] = { 1, 2, 3, 7, 9, 10, 17, 18, 33, 64, 99 };
	for (int width : widths) {
		for (int left = 0; left < 8; left += 2) {
			const int top = 252;
			const int height = 23;
			Frame part(width, height);
			for (int p = 0; p < 3; p++) {
				const int shift = p == 0 ? 0 : 1;
				const int w = p == 0 ? width : (width + 1) / 2;
				const int h = p == 0 ? height : (height + 1) / 2;
				const int bigWidth = p == 0 ? big.width : (big.width + 1) / 2;
				for (int y = 0; y < h; y++) {
					memcpy(&part.plane[p][(size_t)y * w],
						&big.plane[p][(size_t)(y + (top >> shift)) * bigWidth + (left >> shift)], w);
				}
			}
			const Frame partOut = apply(filter, fx, part);
			for (int y = 1; y + 1 < height; y++) {
				for (int x = 1; x + 1 < width; x++) {
					CHECK(partOut.plane[0][(size_t)y * width + x] ==
						bigOut.plane[0][(size_t)(y + top) * big.width + left + x]);
				}
			}
			const int chromaWidth = (width + 1) / 2;
			for (int y = 1; y < height / 2 - 1; y++) {
				for (int x = 1; 2 * x + 2 < width; x++) {
					for (int p = 1; p < 3; p++) {
						CHECK(partOut.plane[p][(size_t)y * chromaWidth + x] ==
							bigOut.plane[p][(size_t)(y + top / 2) * (big.width / 2) + left / 2 + x]);
					}
				}
			}
		}
	}

	// Filtering is repeatable and never touches the source.
	const Frame copy = big;
	for (int i = 0; i < 50; i++) {
		CHECK(same(apply(filter, fx, big), bigOut));
	}
	CHECK(same(copy, big));
}

}  // namespace

void run_video_fx_tests(void)
{
	{
		CVideoFx filter;
		checkNeutral(filter);
		checkTones(filter);
		checkColors(filter);
		checkDetail(filter);
		checkPlacement(filter);
	}
	puts("Validated the picture filters.");
}
