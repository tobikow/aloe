#include "Picture.h"

#include <emmintrin.h>
#include <string.h>

namespace {

uint8_t ClampByte(int value)
{
	return (uint8_t)(value < 0 ? 0 : value > 255 ? 255 : value);
}

void OrientPlane(const uint8_t* source, int width, int height,
	int rotation, bool mirror, bool flip, uint8_t* target)
{
	// Where the target's first pixel comes from, and how far apart in the
	// source two target pixels are that lie side by side or below each other.
	ptrdiff_t start;
	ptrdiff_t stepX;
	ptrdiff_t stepY;
	switch (rotation) {
	case 90:
		start = (ptrdiff_t)(height - 1) * width;
		stepX = -(ptrdiff_t)width;
		stepY = 1;
		break;
	case 180:
		start = (ptrdiff_t)height * width - 1;
		stepX = -1;
		stepY = -(ptrdiff_t)width;
		break;
	case 270:
		start = width - 1;
		stepX = width;
		stepY = -1;
		break;
	default:
		start = 0;
		stepX = 1;
		stepY = width;
		break;
	}
	const bool sideways = rotation == 90 || rotation == 270;
	const int targetWidth = sideways ? height : width;
	const int targetHeight = sideways ? width : height;
	if (mirror) {
		start += stepX * (targetWidth - 1);
		stepX = -stepX;
	}
	if (flip) {
		start += stepY * (targetHeight - 1);
		stepY = -stepY;
	}

	if (stepX == 1) {
		for (int y = 0; y < targetHeight; y++) {
			memcpy(target + (ptrdiff_t)y * targetWidth, source + start + y * stepY, (size_t)targetWidth);
		}
		return;
	}
	// In tiles, because walking down the source's columns for a whole row
	// would miss the cache on every pixel.
	const int tile = 32;
	for (int top = 0; top < targetHeight; top += tile) {
		const int bottom = top + tile < targetHeight ? top + tile : targetHeight;
		for (int left = 0; left < targetWidth; left += tile) {
			const int right = left + tile < targetWidth ? left + tile : targetWidth;
			for (int y = top; y < bottom; y++) {
				const uint8_t* from = source + start + y * stepY + left * stepX;
				uint8_t* to = target + (ptrdiff_t)y * targetWidth;
				for (int x = left; x < right; x++) {
					to[x] = *from;
					from += stepX;
				}
			}
		}
	}
}

// Full-range BT.601 to limited-range BT.709 works out as a matrix on the YUV
// values themselves. Luma has 4 fractional bits, see LumaPixel.
const int kLumaFromLuma = 7035;      // 219/255, scaled for (y << 7) * k >> 16
const int kLumaFromU = -106433;      // Q16, with the 4 bits of luma
const int kLumaFromV = -191532;
const int kUFromU = 58642;           // Q16
const int kUFromV = 6598;
const int kVFromV = 59027;
const int kVFromU = 4321;

int LumaOffset(int u, int v)
{
	// 16 is black; the last 8 rounds.
	return ((kLumaFromU * (u - 128) + kLumaFromV * (v - 128) + 32768) >> 16) + (16 << 4) + 8;
}

uint8_t LumaPixel(uint8_t y, int offset)
{
	return ClampByte((((y << 7) * kLumaFromLuma >> 16) + offset) >> 4);
}

// The vector part computes exactly what LumaPixel does.
void LumaRow(const uint8_t* y, const uint8_t* u, const uint8_t* v, int width, uint8_t* target)
{
	const __m128i zero = _mm_setzero_si128();
	const __m128i fromLuma = _mm_set1_epi16((short)kLumaFromLuma);
	int x = 0;
	for (; x + 16 <= width; x += 16) {
		short offset[8];
		for (int i = 0; i < 8; i++) {
			offset[i] = (short)LumaOffset(u[x / 2 + i], v[x / 2 + i]);
		}
		const __m128i pairs = _mm_loadu_si128((const __m128i*)offset);
		const __m128i luma = _mm_loadu_si128((const __m128i*)(y + x));
		const __m128i low = _mm_mulhi_epi16(_mm_slli_epi16(_mm_unpacklo_epi8(luma, zero), 7), fromLuma);
		const __m128i high = _mm_mulhi_epi16(_mm_slli_epi16(_mm_unpackhi_epi8(luma, zero), 7), fromLuma);
		_mm_storeu_si128((__m128i*)(target + x), _mm_packus_epi16(
			_mm_srai_epi16(_mm_add_epi16(low, _mm_unpacklo_epi16(pairs, pairs)), 4),
			_mm_srai_epi16(_mm_add_epi16(high, _mm_unpackhi_epi16(pairs, pairs)), 4)));
	}
	for (; x < width; x++) {
		target[x] = LumaPixel(y[x], LumaOffset(u[x / 2], v[x / 2]));
	}
}

} // namespace

void Picture_Orient(const uint8_t* const source[3], int width, int height,
	int rotation, bool mirror, bool flip, uint8_t* const target[3])
{
	OrientPlane(source[0], width, height, rotation, mirror, flip, target[0]);
	for (int p = 1; p < 3; p++) {
		OrientPlane(source[p], (width + 1) / 2, (height + 1) / 2, rotation, mirror, flip, target[p]);
	}
}

void Picture_ToBgra(const uint8_t* const source[3], int width, int height, uint8_t* target)
{
	const int chromaWidth = (width + 1) / 2;
	const int chromaHeight = (height + 1) / 2;
	for (int y = 0; y < height; y++) {
		// Every pixel blends the four nearest chroma samples 9:3:3:1, as the
		// video card does on screen.
		const int nearRow = y / 2;
		int farRow = (y & 1) != 0 ? nearRow + 1 : nearRow - 1;
		farRow = farRow < 0 ? 0 : farRow >= chromaHeight ? chromaHeight - 1 : farRow;
		const uint8_t* luma = source[0] + (ptrdiff_t)y * width;
		const uint8_t* uNear = source[1] + (ptrdiff_t)nearRow * chromaWidth;
		const uint8_t* uFar = source[1] + (ptrdiff_t)farRow * chromaWidth;
		const uint8_t* vNear = source[2] + (ptrdiff_t)nearRow * chromaWidth;
		const uint8_t* vFar = source[2] + (ptrdiff_t)farRow * chromaWidth;
		for (int x = 0; x < width; x++) {
			const int n = x / 2;
			int f = (x & 1) != 0 ? n + 1 : n - 1;
			f = f < 0 ? 0 : f >= chromaWidth ? chromaWidth - 1 : f;
			const int u = 9 * uNear[n] + 3 * uNear[f] + 3 * uFar[n] + uFar[f] - 128 * 16;
			const int v = 9 * vNear[n] + 3 * vNear[f] + 3 * vFar[n] + vFar[f] - 128 * 16;
			// Q12 BT.601 on chroma that is scaled by 16.
			const int base = (luma[x] << 16) + 32768;
			target[0] = ClampByte((base + 7258 * u) >> 16);
			target[1] = ClampByte((base - 1410 * u - 2925 * v) >> 16);
			target[2] = ClampByte((base + 5743 * v) >> 16);
			target[3] = 255;
			target += 4;
		}
	}
}

void Picture_ToNv12(const uint8_t* const source[3], int width, int height, uint8_t* target)
{
	const int chromaPitch = (width + 1) / 2;
	const int targetWidth = width & ~1;
	const int targetHeight = height & ~1;
	for (int y = 0; y < targetHeight; y++) {
		LumaRow(source[0] + (ptrdiff_t)y * width, source[1] + (ptrdiff_t)(y / 2) * chromaPitch,
			source[2] + (ptrdiff_t)(y / 2) * chromaPitch, targetWidth, target);
		target += targetWidth;
	}
	for (int y = 0; y < targetHeight / 2; y++) {
		const uint8_t* u = source[1] + (ptrdiff_t)y * chromaPitch;
		const uint8_t* v = source[2] + (ptrdiff_t)y * chromaPitch;
		for (int x = 0; x < targetWidth / 2; x++) {
			const int cu = u[x] - 128;
			const int cv = v[x] - 128;
			target[0] = ClampByte(128 + ((kUFromU * cu + kUFromV * cv + 32768) >> 16));
			target[1] = ClampByte(128 + ((kVFromV * cv + kVFromU * cu + 32768) >> 16));
			target += 2;
		}
	}
}
