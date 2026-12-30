#include "PictureTests.h"

#include <math.h>
#include <stdio.h>
#include <stdlib.h>

#include <algorithm>
#include <vector>

#include "Picture.h"

namespace {

#define CHECK(condition) \
	do { \
		if (!(condition)) { \
			fprintf(stderr, "%s(%d): check failed: %s\n", __FILE__, __LINE__, #condition); \
			fflush(stderr); \
			exit(1); \
		} \
	} while (0)

double clampByte(double value)
{
	return std::min(255.0, std::max(0.0, value));
}

struct Rgb {
	double r, g, b;
};

// What the sender means by a YUV value: BT.601, full range.
Rgb toRgb(double y, double u, double v)
{
	u -= 128;
	v -= 128;
	return { y + 1.402 * v, y - 0.344136 * u - 0.714136 * v, y + 1.772 * u };
}

void check_orientation(int width, int height)
{
	const int chromaWidth = (width + 1) / 2;
	const int chromaHeight = (height + 1) / 2;
	std::vector<uint8_t> planes[3];
	planes[0].resize((size_t)width * height);
	planes[1].resize((size_t)chromaWidth * chromaHeight);
	planes[2].resize(planes[1].size());
	for (int p = 0; p < 3; p++) {
		for (size_t i = 0; i < planes[p].size(); i++) {
			planes[p][i] = (uint8_t)(i * 31 + i / 251 + p * 7);
		}
	}
	const uint8_t* source[3] = { planes[0].data(), planes[1].data(), planes[2].data() };

	for (int rotation = 0; rotation < 360; rotation += 90) {
		for (int mirrored = 0; mirrored < 4; mirrored++) {
			const bool mirror = (mirrored & 1) != 0;
			const bool flip = (mirrored & 2) != 0;
			std::vector<uint8_t> result[3] = { planes[0], planes[1], planes[2] };
			uint8_t* target[3] = { result[0].data(), result[1].data(), result[2].data() };
			Picture_Orient(source, width, height, rotation, mirror, flip, target);
			for (int p = 0; p < 3; p++) {
				const int w = p == 0 ? width : chromaWidth;
				const int h = p == 0 ? height : chromaHeight;
				const int tw = rotation % 180 == 0 ? w : h;
				const int th = rotation % 180 == 0 ? h : w;
				for (int y = 0; y < h; y++) {
					for (int x = 0; x < w; x++) {
						// Where a pixel ends up after a clockwise turn.
						int tx = rotation == 0 ? x : rotation == 90 ? h - 1 - y : rotation == 180 ? w - 1 - x : y;
						int ty = rotation == 0 ? y : rotation == 90 ? x : rotation == 180 ? h - 1 - y : w - 1 - x;
						tx = mirror ? tw - 1 - tx : tx;
						ty = flip ? th - 1 - ty : ty;
						CHECK(result[p][(size_t)ty * tw + tx] == planes[p][(size_t)y * w + x]);
					}
				}
			}
		}
	}
}

void check_colors()
{
	// Wide enough for the vector part and a rest of every row.
	const int width = 38;
	const int height = 4;
	std::vector<uint8_t> luma((size_t)width * height);
	std::vector<uint8_t> u((size_t)(width / 2) * (height / 2));
	std::vector<uint8_t> v(u.size());
	const uint8_t* source[3] = { luma.data(), u.data(), v.data() };
	std::vector<uint8_t> bgra((size_t)width * height * 4);
	std::vector<uint8_t> nv12(Picture_Nv12Size(width, height));

	for (int y = 0; y < 256; y += 5) {
		for (int cu = 0; cu < 256; cu += 15) {
			for (int cv = 0; cv < 256; cv += 15) {
				std::fill(luma.begin(), luma.end(), (uint8_t)y);
				std::fill(u.begin(), u.end(), (uint8_t)cu);
				std::fill(v.begin(), v.end(), (uint8_t)cv);
				const Rgb rgb = toRgb(y, cu, cv);

				Picture_ToBgra(source, width, height, bgra.data());
				for (size_t i = 0; i < bgra.size(); i += 4) {
					CHECK(fabs(bgra[i] - clampByte(rgb.b)) <= 1.0);
					CHECK(fabs(bgra[i + 1] - clampByte(rgb.g)) <= 1.0);
					CHECK(fabs(bgra[i + 2] - clampByte(rgb.r)) <= 1.0);
					CHECK(bgra[i + 3] == 255);
				}

				Picture_ToNv12(source, width, height, nv12.data());
				const double y709 = 0.2126 * rgb.r + 0.7152 * rgb.g + 0.0722 * rgb.b;
				const double expectedY = clampByte(16 + y709 * 219 / 255);
				const double expectedU = clampByte(128 + (rgb.b - y709) / 1.8556 * 224 / 255);
				const double expectedV = clampByte(128 + (rgb.r - y709) / 1.5748 * 224 / 255);
				const size_t lumaSize = (size_t)width * height;
				for (size_t i = 0; i < lumaSize; i++) {
					CHECK(fabs(nv12[i] - expectedY) <= 1.0);
					CHECK(nv12[i] == nv12[0]);
				}
				for (size_t i = lumaSize; i < nv12.size(); i += 2) {
					CHECK(fabs(nv12[i] - expectedU) <= 1.0);
					CHECK(fabs(nv12[i + 1] - expectedV) <= 1.0);
				}
			}
		}
	}
}

// An odd last column and row is left out of a video, and nothing is written
// past the end of the target.
void check_odd_size()
{
	const int width = 35;
	const int height = 7;
	std::vector<uint8_t> luma((size_t)width * height);
	for (int y = 0; y < height; y++) {
		for (int x = 0; x < width; x++) {
			luma[(size_t)y * width + x] = (uint8_t)(x == width - 1 || y == height - 1 ? 255 : 0);
		}
	}
	std::vector<uint8_t> chroma((size_t)((width + 1) / 2) * ((height + 1) / 2), 128);
	const uint8_t* source[3] = { luma.data(), chroma.data(), chroma.data() };
	const size_t size = Picture_Nv12Size(width, height);
	CHECK(size == 34 * 6 * 3 / 2);
	std::vector<uint8_t> nv12(size + 64, 77);
	Picture_ToNv12(source, width, height, nv12.data());
	for (size_t i = 0; i < nv12.size(); i++) {
		CHECK(nv12[i] == (i < 34 * 6 ? 16 : i < size ? 128 : 77));
	}
	std::vector<uint8_t> bgra((size_t)width * height * 4 + 64, 77);
	Picture_ToBgra(source, width, height, bgra.data());
	CHECK(bgra[(size_t)(width - 1) * 4] == 255 && bgra[0] == 0);
	CHECK(bgra[(size_t)width * height * 4] == 77);
}

} // namespace

void run_picture_tests(void)
{
	check_orientation(70, 40);
	check_orientation(33, 65);
	check_orientation(1, 3);
	check_colors();
	check_odd_size();
	puts("Validated screenshot and recording conversions.");
}
