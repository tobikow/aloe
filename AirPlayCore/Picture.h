#pragma once

#include <stddef.h>
#include <stdint.h>

// Conversions for screenshots and recordings. Sources are tightly packed
// YUV 4:2:0 planes as the sender mirrors them: BT.601, full range. Chroma
// planes are (width + 1) / 2 by (height + 1) / 2.

// Turns the picture clockwise by 0, 90, 180 or 270 degrees, then mirrors and
// flips it as seen on screen. At 90 and 270 degrees the target is height wide
// and width high.
void Picture_Orient(const uint8_t* const source[3], int width, int height,
	int rotation, bool mirror, bool flip, uint8_t* const target[3]);

// Tightly packed, 4 bytes per pixel with the last one 255.
void Picture_ToBgra(const uint8_t* const source[3], int width, int height, uint8_t* target);

// What video players expect of an HD file: NV12, BT.709, limited range. An odd
// last column or row is left out; the target is Picture_Nv12Size bytes.
void Picture_ToNv12(const uint8_t* const source[3], int width, int height, uint8_t* target);
inline size_t Picture_Nv12Size(int width, int height)
{
	return (size_t)(width & ~1) * (size_t)(height & ~1) * 3 / 2;
}
