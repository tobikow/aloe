#include "VideoFx.h"

#include <emmintrin.h>
#include <malloc.h>
#include <math.h>
#include <string.h>

namespace {

const int kMaxStripes = 8;
const int kMinStripeRows = 64;

SRWLOCK g_lock = SRWLOCK_INIT;
ApVideoFx g_pending = { 0, 0, 0, 100, 0, 0, 100, 0, 0, 0, 0, AP_INVERT_OFF, 0, 0 };
LONG g_version = 1;

int ClampInt(int value, int low, int high)
{
	return value < low ? low : value > high ? high : value;
}

double ClampUnit(double value)
{
	return value < 0.0 ? 0.0 : value > 1.0 ? 1.0 : value;
}

uint8_t ClampByte(int value)
{
	return (uint8_t)ClampInt(value, 0, 255);
}

short ToQ12(double value)
{
	return (short)ClampInt((int)lround(value * 4096.0), -32768, 32767);
}

// What FilterDetailRow does with one pixel. The SSE2 code computes exactly the
// same, so a picture does not depend on where the vector part of a row ends.
uint8_t DetailPixel(const uint8_t* above, const uint8_t* row, const uint8_t* below,
	int left, int x, int right, int sharpen, int threshold, int denoise)
{
	const int c = row[x];
	const int n[8] = { above[left], above[x], above[right], row[left], row[right],
		below[left], below[x], below[right] };

	int value = c << 4;
	if (sharpen > 0) {
		// The difference to a 3x3 Gaussian, in 1/16 steps. What noise
		// reduction treats as noise is not sharpened again.
		int blur = 4 * c + 2 * (n[1] + n[3] + n[4] + n[6]) + n[0] + n[2] + n[5] + n[7];
		int detail = (c << 4) - blur;
		const int core = threshold * 8;
		detail = detail > core ? detail - core : detail < -core ? detail + core : 0;
		value += (detail * 8 * sharpen) >> 16;
	}
	if (denoise > 0) {
		// Averages with the neighbours that are close in value, so that edges
		// stay as they are.
		int sum = 0;
		for (int i = 0; i < 8; i++) {
			int d = n[i] - c;
			if (d <= threshold && d >= -threshold) {
				sum += d;
			}
		}
		value += (sum * 64 * denoise) >> 16;
	}
	return ClampByte((value + 8) >> 4);
}

__m128i NearDifference(__m128i neighbour, __m128i center, __m128i threshold)
{
	const __m128i d = _mm_sub_epi16(neighbour, center);
	const __m128i tooFar = _mm_or_si128(_mm_cmpgt_epi16(d, threshold),
		_mm_cmpgt_epi16(_mm_sub_epi16(_mm_setzero_si128(), threshold), d));
	return _mm_andnot_si128(tooFar, d);
}

__m128i Load8(const uint8_t* source)
{
	return _mm_unpacklo_epi8(_mm_loadl_epi64((const __m128i*)source), _mm_setzero_si128());
}

void FilterDetailRow(const uint8_t* above, const uint8_t* row, const uint8_t* below,
	uint8_t* target, int width, int sharpen, int threshold, int denoise)
{
	const __m128i zero = _mm_setzero_si128();
	const __m128i sharpenV = _mm_set1_epi16((short)sharpen);
	const __m128i coreV = _mm_set1_epi16((short)(threshold * 8));
	const __m128i thresholdV = _mm_set1_epi16((short)threshold);
	const __m128i denoiseV = _mm_set1_epi16((short)denoise);
	const __m128i roundV = _mm_set1_epi16(8);

	target[0] = DetailPixel(above, row, below, 0, 0, width > 1 ? 1 : 0, sharpen, threshold, denoise);
	int x = 1;
	for (; x + 9 <= width; x += 8) {
		const __m128i c = Load8(row + x);
		const __m128i n0 = Load8(above + x - 1);
		const __m128i n1 = Load8(above + x);
		const __m128i n2 = Load8(above + x + 1);
		const __m128i n3 = Load8(row + x - 1);
		const __m128i n4 = Load8(row + x + 1);
		const __m128i n5 = Load8(below + x - 1);
		const __m128i n6 = Load8(below + x);
		const __m128i n7 = Load8(below + x + 1);

		const __m128i c16 = _mm_slli_epi16(c, 4);
		__m128i value = c16;
		if (sharpen > 0) {
			const __m128i sides = _mm_add_epi16(_mm_add_epi16(n1, n3), _mm_add_epi16(n4, n6));
			const __m128i corners = _mm_add_epi16(_mm_add_epi16(n0, n2), _mm_add_epi16(n5, n7));
			const __m128i blur = _mm_add_epi16(_mm_slli_epi16(c, 2),
				_mm_add_epi16(_mm_slli_epi16(sides, 1), corners));
			const __m128i detail = _mm_sub_epi16(c16, blur);
			const __m128i positive = _mm_subs_epu16(_mm_max_epi16(detail, zero), coreV);
			const __m128i negative = _mm_subs_epu16(
				_mm_max_epi16(_mm_sub_epi16(zero, detail), zero), coreV);
			const __m128i cored = _mm_sub_epi16(positive, negative);
			value = _mm_add_epi16(value, _mm_mulhi_epi16(_mm_slli_epi16(cored, 3), sharpenV));
		}
		if (denoise > 0) {
			__m128i sum = _mm_add_epi16(NearDifference(n0, c, thresholdV), NearDifference(n1, c, thresholdV));
			sum = _mm_add_epi16(sum, NearDifference(n2, c, thresholdV));
			sum = _mm_add_epi16(sum, NearDifference(n3, c, thresholdV));
			sum = _mm_add_epi16(sum, NearDifference(n4, c, thresholdV));
			sum = _mm_add_epi16(sum, NearDifference(n5, c, thresholdV));
			sum = _mm_add_epi16(sum, NearDifference(n6, c, thresholdV));
			sum = _mm_add_epi16(sum, NearDifference(n7, c, thresholdV));
			value = _mm_add_epi16(value, _mm_mulhi_epi16(_mm_slli_epi16(sum, 6), denoiseV));
		}
		value = _mm_srai_epi16(_mm_add_epi16(value, roundV), 4);
		_mm_storel_epi64((__m128i*)(target + x), _mm_packus_epi16(value, value));
	}
	for (; x < width; x++) {
		target[x] = DetailPixel(above, row, below, x - 1, x, x + 1 < width ? x + 1 : x,
			sharpen, threshold, denoise);
	}
}

void ApplyCurve(const uint8_t* source, uint8_t* target, int width, const uint8_t curve[256])
{
	int x = 0;
	for (; x + 4 <= width; x += 4) {
		target[x] = curve[source[x]];
		target[x + 1] = curve[source[x + 1]];
		target[x + 2] = curve[source[x + 2]];
		target[x + 3] = curve[source[x + 3]];
	}
	for (; x < width; x++) {
		target[x] = curve[source[x]];
	}
}

// One output plane for eight pixels: matrix * (u, v) + fromLuma * y + 128.
__m128i ChromaVector(__m128i uvLow, __m128i uvHigh, __m128i yLow, __m128i yHigh,
	__m128i matrix, __m128i luma)
{
	const __m128i low = _mm_srai_epi32(_mm_add_epi32(_mm_madd_epi16(uvLow, matrix),
		_mm_madd_epi16(yLow, luma)), 12);
	const __m128i high = _mm_srai_epi32(_mm_add_epi32(_mm_madd_epi16(uvHigh, matrix),
		_mm_madd_epi16(yHigh, luma)), 12);
	return _mm_add_epi16(_mm_packs_epi32(low, high), _mm_set1_epi16(128));
}

// luma0 and luma1 are the two filtered luma rows this chroma row covers.
void FilterChromaRow(const uint8_t* sourceU, const uint8_t* sourceV,
	const uint8_t* luma0, const uint8_t* luma1, int lumaWidth,
	uint8_t* targetU, uint8_t* targetV, int width,
	const short matrix[2][2], const short fromLuma[2])
{
	const __m128i zero = _mm_setzero_si128();
	const __m128i bias = _mm_set1_epi16(128);
	const __m128i one = _mm_set1_epi16(1);
	const __m128i lowBytes = _mm_set1_epi16(0xFF);
	// The second factor rounds: it is multiplied by the 1 next to each y.
	const __m128i matrixU = _mm_set1_epi32((int)(((unsigned)(unsigned short)matrix[0][1] << 16) |
		(unsigned short)matrix[0][0]));
	const __m128i matrixV = _mm_set1_epi32((int)(((unsigned)(unsigned short)matrix[1][1] << 16) |
		(unsigned short)matrix[1][0]));
	const __m128i lumaU = _mm_set1_epi32((int)((2048u << 16) | (unsigned short)fromLuma[0]));
	const __m128i lumaV = _mm_set1_epi32((int)((2048u << 16) | (unsigned short)fromLuma[1]));

	int x = 0;
	for (; x + 8 <= width && 2 * (x + 8) <= lumaWidth; x += 8) {
		const __m128i u = _mm_sub_epi16(Load8(sourceU + x), bias);
		const __m128i v = _mm_sub_epi16(Load8(sourceV + x), bias);
		const __m128i rows = _mm_avg_epu8(_mm_loadu_si128((const __m128i*)(luma0 + 2 * x)),
			_mm_loadu_si128((const __m128i*)(luma1 + 2 * x)));
		const __m128i y = _mm_avg_epu16(_mm_and_si128(rows, lowBytes), _mm_srli_epi16(rows, 8));

		const __m128i uvLow = _mm_unpacklo_epi16(u, v);
		const __m128i uvHigh = _mm_unpackhi_epi16(u, v);
		const __m128i yLow = _mm_unpacklo_epi16(y, one);
		const __m128i yHigh = _mm_unpackhi_epi16(y, one);
		const __m128i outU = ChromaVector(uvLow, uvHigh, yLow, yHigh, matrixU, lumaU);
		const __m128i outV = ChromaVector(uvLow, uvHigh, yLow, yHigh, matrixV, lumaV);
		_mm_storel_epi64((__m128i*)(targetU + x), _mm_packus_epi16(outU, zero));
		_mm_storel_epi64((__m128i*)(targetV + x), _mm_packus_epi16(outV, zero));
	}
	for (; x < width; x++) {
		const int u = sourceU[x] - 128;
		const int v = sourceV[x] - 128;
		const int left = 2 * x;
		const int right = left + 1 < lumaWidth ? left + 1 : left;
		const int y = (((luma0[left] + luma1[left] + 1) >> 1) +
			((luma0[right] + luma1[right] + 1) >> 1) + 1) >> 1;
		targetU[x] = ClampByte(((u * matrix[0][0] + v * matrix[0][1] + y * fromLuma[0] + 2048) >> 12) + 128);
		targetV[x] = ClampByte(((u * matrix[1][0] + v * matrix[1][1] + y * fromLuma[1] + 2048) >> 12) + 128);
	}
}

}  // namespace

bool VideoFx_Set(const ApVideoFx* fx)
{
	if (fx == NULL) {
		return false;
	}
	ApVideoFx next = {};
	next.enabled = fx->enabled != 0;
	next.brightness = ClampInt(fx->brightness, -100, 100);
	next.contrast = ClampInt(fx->contrast, -100, 100);
	next.gamma = ClampInt(fx->gamma, 40, 250);
	next.shadows = ClampInt(fx->shadows, -100, 100);
	next.highlights = ClampInt(fx->highlights, -100, 100);
	next.saturation = ClampInt(fx->saturation, 0, 200);
	next.temperature = ClampInt(fx->temperature, -100, 100);
	next.tint = ClampInt(fx->tint, -100, 100);
	next.sharpness = ClampInt(fx->sharpness, 0, 100);
	next.denoise = ClampInt(fx->denoise, 0, 100);
	next.invert = ClampInt(fx->invert, AP_INVERT_OFF, AP_INVERT_BRIGHTNESS);
	next.mirror = fx->mirror != 0;
	next.flip = fx->flip != 0;

	AcquireSRWLockExclusive(&g_lock);
	const bool changed = memcmp(&next, &g_pending, sizeof(next)) != 0;
	if (changed) {
		g_pending = next;
		g_version++;
	}
	ReleaseSRWLockExclusive(&g_lock);
	return changed;
}

CVideoFx::CVideoFx()
	: m_version(0)
	, m_width(0)
	, m_height(0)
	, m_work(NULL)
	, m_maxStripes(1)
	, m_nextStripe(0)
{
	memset(m_plane, 0, sizeof(m_plane));
	memset(&m_job, 0, sizeof(m_job));

	// Half of the processors at most: the decoder and the sender's network
	// threads run at the same time.
	SYSTEM_INFO system = {};
	GetSystemInfo(&system);
	m_maxStripes = ClampInt((int)system.dwNumberOfProcessors / 2, 1, kMaxStripes);
	if (m_maxStripes > 1) {
		m_work = CreateThreadpoolWork(WorkCallback, this, NULL);
		if (m_work == NULL) {
			m_maxStripes = 1;
		}
	}
	Refresh();
}

CVideoFx::~CVideoFx()
{
	if (m_work != NULL) {
		CloseThreadpoolWork(m_work);
	}
	Release();
}

void CVideoFx::Release()
{
	for (int p = 0; p < 3; p++) {
		_aligned_free(m_plane[p]);
		m_plane[p] = NULL;
	}
	m_width = 0;
	m_height = 0;
}

bool CVideoFx::Refresh()
{
	AcquireSRWLockShared(&g_lock);
	const bool changed = m_version != g_version;
	if (changed) {
		m_version = g_version;
		m_fx = g_pending;
	}
	ReleaseSRWLockShared(&g_lock);
	if (changed) {
		BuildTables();
	}
	return changed;
}

void CVideoFx::BuildTables()
{
	// Noise reduction and sharpening come first, on the picture as it was sent.
	m_sharpenAmount = m_fx.enabled ? m_fx.sharpness * 8192 * 2 / 100 : 0;
	m_denoiseAmount = m_fx.enabled && m_fx.denoise > 0 ? 910 + m_fx.denoise * 910 / 100 : 0;
	m_denoiseThreshold = m_denoiseAmount > 0 ? 3 + m_fx.denoise * 15 / 100 : 0;
	m_detail = m_sharpenAmount > 0 || m_denoiseAmount > 0;

	// White balance as a gain per channel. The largest one is 1, so that a
	// warmer white gets darker blue instead of red that is cut off.
	double r = 1.0, g = 1.0, b = 1.0;
	if (m_fx.enabled) {
		const double t = m_fx.temperature / 100.0;
		const double m = m_fx.tint / 100.0;
		if (t > 0.0) {
			g *= 1.0 - 0.20 * t;
			b *= 1.0 - 0.60 * t;
		} else {
			r *= 1.0 + 0.35 * t;
			g *= 1.0 + 0.12 * t;
		}
		if (m > 0.0) {
			g *= 1.0 - 0.25 * m;
		} else {
			r *= 1.0 + 0.25 * m;
			b *= 1.0 + 0.25 * m;
		}
		double largest = r > g ? r : g;
		largest = largest > b ? largest : b;
		r /= largest;
		g /= largest;
		b /= largest;
	}
	const double lumaGain = 0.299 * r + 0.587 * g + 0.114 * b;

	const double c = m_fx.contrast / 100.0;
	const double contrast = c >= 0.0 ? 1.0 + c : 1.0 + 0.75 * c;
	const double shadows = m_fx.shadows / 100.0;
	const double highlights = m_fx.highlights / 100.0;
	m_lumaCurve = false;
	for (int i = 0; i < 256; i++) {
		double y = i / 255.0;
		if (m_fx.enabled) {
			// Both leave black, white and the other end of the range alone and
			// never make a darker tone the brighter one.
			y += (shadows > 0.0 ? 2.0 : 1.0) * shadows * y * (1.0 - y) * (1.0 - y) * (1.0 - y);
			y += (highlights > 0.0 ? 1.0 : 2.0) * highlights * (1.0 - y) * y * y * y;
			y = pow(ClampUnit(y), 100.0 / m_fx.gamma);
			y = ClampUnit(0.5 + (y - 0.5) * contrast + m_fx.brightness / 100.0 * 0.4);
			if (m_fx.invert != AP_INVERT_OFF) {
				y = 1.0 - y;
			}
			y *= lumaGain;
		}
		m_curve[i] = ClampByte((int)lround(y * 255.0));
		m_lumaCurve = m_lumaCurve || m_curve[i] != i;
	}

	// Full-range BT.601, which is how the renderer converts the video to RGB.
	// The gains turn (Y, U, V) into another (Y, U, V); the part of U and V that
	// comes from Y is taken from the filtered luma, which is scaled already.
	double gain = 1.0;
	if (m_fx.enabled) {
		gain = m_fx.saturation / 100.0 * contrast;
		if (m_fx.invert == AP_INVERT_ALL) {
			gain = -gain;
		}
	}
	const double columns[3][3] = {
		{ r, g, b },                                // Y = 1
		{ 0.0, -0.344136 * g, 1.772 * b },          // U = 1
		{ 1.402 * r, -0.714136 * g, 0.0 },          // V = 1
	};
	double toU[3];
	double toV[3];
	for (int i = 0; i < 3; i++) {
		const double y = 0.299 * columns[i][0] + 0.587 * columns[i][1] + 0.114 * columns[i][2];
		toU[i] = (columns[i][2] - y) / 1.772;
		toV[i] = (columns[i][0] - y) / 1.402;
	}
	m_chromaFromLuma[0] = ToQ12(toU[0] / lumaGain);
	m_chromaFromLuma[1] = ToQ12(toV[0] / lumaGain);
	m_matrix[0][0] = ToQ12(toU[1] * gain);
	m_matrix[0][1] = ToQ12(toU[2] * gain);
	m_matrix[1][0] = ToQ12(toV[1] * gain);
	m_matrix[1][1] = ToQ12(toV[2] * gain);
	m_chroma = m_matrix[0][0] != 4096 || m_matrix[0][1] != 0 ||
		m_matrix[1][0] != 0 || m_matrix[1][1] != 4096 ||
		m_chromaFromLuma[0] != 0 || m_chromaFromLuma[1] != 0;
}

bool CVideoFx::EnsureBuffers(int width, int height)
{
	if (m_plane[0] != NULL && m_width == width && m_height == height) {
		return true;
	}
	Release();
	const size_t chromaSize = (size_t)((width + 1) / 2) * ((height + 1) / 2);
	m_plane[0] = (uint8_t*)_aligned_malloc((size_t)width * height, 32);
	m_plane[1] = (uint8_t*)_aligned_malloc(chromaSize, 32);
	m_plane[2] = (uint8_t*)_aligned_malloc(chromaSize, 32);
	if (m_plane[0] == NULL || m_plane[1] == NULL || m_plane[2] == NULL) {
		Release();
		return false;
	}
	m_width = width;
	m_height = height;
	return true;
}

void CVideoFx::Apply(const uint8_t* const source[3], int width, int height, const uint8_t* result[3])
{
	for (int p = 0; p < 3; p++) {
		result[p] = source[p];
	}
	const bool luma = m_lumaCurve || m_detail;
	// Without memory for a second frame the picture is shown as it came.
	if ((!luma && !m_chroma) || width <= 0 || height <= 0 || !EnsureBuffers(width, height)) {
		return;
	}

	for (int p = 0; p < 3; p++) {
		m_job.source[p] = source[p];
	}
	m_job.width = width;
	m_job.height = height;
	m_job.stripes = ClampInt(height / kMinStripeRows, 1, m_maxStripes);
	InterlockedExchange(&m_nextStripe, 0);
	for (int i = 1; i < m_job.stripes; i++) {
		SubmitThreadpoolWork(m_work);
	}
	RunStripes();
	if (m_job.stripes > 1) {
		WaitForThreadpoolWorkCallbacks(m_work, FALSE);
	}

	if (luma) {
		result[0] = m_plane[0];
	}
	if (m_chroma) {
		result[1] = m_plane[1];
		result[2] = m_plane[2];
	}
}

VOID CALLBACK CVideoFx::WorkCallback(PTP_CALLBACK_INSTANCE, PVOID context, PTP_WORK)
{
	((CVideoFx*)context)->RunStripes();
}

void CVideoFx::RunStripes()
{
	for (;;) {
		const LONG stripe = InterlockedIncrement(&m_nextStripe) - 1;
		if (stripe >= m_job.stripes) {
			return;
		}
		FilterStripe((int)stripe);
	}
}

void CVideoFx::FilterStripe(int stripe)
{
	const int width = m_job.width;
	const int height = m_job.height;
	const int chromaWidth = (width + 1) / 2;
	const int chromaHeight = (height + 1) / 2;
	// Stripes begin on a chroma row, so each one owns the luma it needs.
	const int chromaBegin = (int)((long long)chromaHeight * stripe / m_job.stripes);
	const int chromaEnd = (int)((long long)chromaHeight * (stripe + 1) / m_job.stripes);
	const int lumaEnd = chromaEnd * 2 < height ? chromaEnd * 2 : height;
	const bool luma = m_lumaCurve || m_detail;

	if (luma) {
		for (int row = chromaBegin * 2; row < lumaEnd; row++) {
			const uint8_t* source = m_job.source[0] + (size_t)row * width;
			uint8_t* target = m_plane[0] + (size_t)row * width;
			if (m_detail) {
				FilterDetailRow(row > 0 ? source - width : source, source,
					row + 1 < height ? source + width : source,
					target, width, m_sharpenAmount, m_denoiseThreshold, m_denoiseAmount);
				source = target;
			}
			if (m_lumaCurve) {
				ApplyCurve(source, target, width, m_curve);
			}
		}
	}
	if (m_chroma) {
		const uint8_t* lumaPlane = luma ? m_plane[0] : m_job.source[0];
		for (int row = chromaBegin; row < chromaEnd; row++) {
			const uint8_t* luma0 = lumaPlane + (size_t)row * 2 * width;
			const uint8_t* luma1 = row * 2 + 1 < height ? luma0 + width : luma0;
			const size_t offset = (size_t)row * chromaWidth;
			FilterChromaRow(m_job.source[1] + offset, m_job.source[2] + offset,
				luma0, luma1, width,
				m_plane[1] + offset, m_plane[2] + offset, chromaWidth,
				m_matrix, m_chromaFromLuma);
		}
	}
}
