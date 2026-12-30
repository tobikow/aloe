#include "Recorder.h"

#include <mfapi.h>
#include <mfidl.h>
#include <mfreadwrite.h>
#include <codecapi.h>
#include <mferror.h>
#include <wrl/client.h>
#include <algorithm>
#include <cmath>
#include <new>

#include "DebugLogger.h"
#include "Picture.h"

// Delay-loaded: editions of Windows without the media features lack them, and
// the receiver has to run there too.
#pragma comment(lib, "mfplat.lib")
#pragma comment(lib, "mfreadwrite.lib")
#pragma comment(lib, "mfuuid.lib")

using Microsoft::WRL::ComPtr;

namespace {

// All times are in units of 100 ns, as Media Foundation counts.
const LONGLONG kSecond = 10000000;
const LONGLONG kMillisecond = 10000;

// Starting an encoder takes about half a second, at the beginning and whenever
// the size changes. The queue holds the pictures of that time, 35 of the
// largest iPhone's, and goes back to a few buffers afterwards.
const size_t kMaxFrameBytes = 160 * 1024 * 1024;
const size_t kKeptFrames = 4;
const size_t kMaxQueuedAudio = 200;
const int kNominalFps = 60;
const LONGLONG kFrameDuration = kSecond / kNominalFps;
// A still picture is not sent again. Repeating it keeps sound and picture in
// the file close together, which players and the encoder need.
const LONGLONG kRepeatAfter = 100 * kMillisecond;

const int kAudioRate = 48000;
const int kAudioChannels = 2;
// Sound is put where it was heard once it is off by more than this, and simply
// appended below that, since the times of the blocks jitter.
const LONGLONG kAudioTolerance = 60 * kMillisecond;
const LONGLONG kAudioSilentAfter = 300 * kMillisecond;
const LONGLONG kAudioSilenceLag = 200 * kMillisecond;

LONGLONG Now()
{
	static LARGE_INTEGER frequency = []() { LARGE_INTEGER f; QueryPerformanceFrequency(&f); return f; }();
	LARGE_INTEGER counter;
	QueryPerformanceCounter(&counter);
	return counter.QuadPart / frequency.QuadPart * kSecond +
		counter.QuadPart % frequency.QuadPart * kSecond / frequency.QuadPart;
}

// Enough for sharp text at 60 fps without the files getting out of hand.
UINT32 VideoBitrate(int width, int height)
{
	const double bits = (double)width * height * kNominalFps * 0.12;
	return (UINT32)(std::min)(60.0e6, (std::max)(6.0e6, bits));
}

#define RETURN_IF_FAILED(expression) do { const HRESULT result = (expression); if (FAILED(result)) return result; } while (0)

} // namespace

// One MP4 file being written. Recorder thread only.
class CRecorder::CFile
{
public:
	// start is the time of the first picture.
	HRESULT Open(const std::wstring& path, int width, int height, LONGLONG start)
	{
		m_width = width;
		m_height = height;
		m_start = start;
		m_lastAudio = start;
		HRESULT result = Open(path, true);
		if (FAILED(result)) {
			DebugLogger::Write("record", "hardware encoder unavailable (0x%08X), using software", (unsigned int)result);
			result = Open(path, false);
		}
		if (FAILED(result)) {
			m_writer.Reset();
			DeleteFileW(path.c_str());
		}
		return result;
	}

	int Width() const { return m_width; }
	int Height() const { return m_height; }

	HRESULT WritePicture(const uint8_t* const plane[3], int width, int height, LONGLONG time)
	{
		const DWORD size = (DWORD)Picture_Nv12Size(width, height);
		ComPtr<IMFMediaBuffer> buffer;
		RETURN_IF_FAILED(MFCreateMemoryBuffer(size, &buffer));
		BYTE* data = NULL;
		RETURN_IF_FAILED(buffer->Lock(&data, NULL, NULL));
		Picture_ToNv12(plane, width, height, data);
		buffer->Unlock();
		RETURN_IF_FAILED(buffer->SetCurrentLength(size));
		m_picture = buffer;
		return WritePictureSample(time);
	}

	// Keeps both tracks going while nothing new arrives. now is the time up to
	// which everything that arrived has been written.
	HRESULT KeepUp(LONGLONG now)
	{
		if (now - m_start - m_videoTime >= kRepeatAfter) {
			RETURN_IF_FAILED(WritePictureSample(now));
		}
		if (now - m_lastAudio >= kAudioSilentAfter) {
			m_audioPlaced = false;
			RETURN_IF_FAILED(WriteSilenceUntil(now - kAudioSilenceLag));
		}
		return S_OK;
	}

	HRESULT WriteAudio(const SAudio& audio)
	{
		m_lastAudio = audio.time;
		const int frames = (int)(audio.samples.size() / 2);
		// It is heard after the block that is playing while it is handed over.
		const LONGLONG time = audio.time - m_start + frames * kSecond / audio.sampleRate;
		const LONGLONG position = m_audioFrames * kSecond / kAudioRate;
		// The first block goes exactly where it was heard, or the tolerance
		// would be used up before any jitter.
		const LONGLONG tolerance = m_audioPlaced ? kAudioTolerance : 0;
		m_audioPlaced = true;
		int skip = 0;
		if (time - position > tolerance) {
			RETURN_IF_FAILED(WriteSilenceUntil(m_start + time));
			m_resamplePhase = 0.0;
		} else if (position - time > tolerance) {
			skip = (int)((position - time) * audio.sampleRate / kSecond);
		}
		if (skip >= frames) {
			return S_OK;
		}
		const int16_t* samples = audio.samples.data() + skip * 2;
		if (audio.sampleRate == kAudioRate) {
			return WriteAudioSample(samples, frames - skip);
		}
		Resample(samples, frames - skip, audio.sampleRate);
		return WriteAudioSample(m_resampled.data(), (int)(m_resampled.size() / 2));
	}

	HRESULT Finish(LONGLONG end)
	{
		if (!m_writer) {
			return S_OK;
		}
		// The last picture stays up, and the sound runs, until the end.
		HRESULT result = WritePictureSample(end);
		if (SUCCEEDED(result)) {
			result = WriteSilenceUntil(end);
		}
		const HRESULT finalized = m_writer->Finalize();
		m_writer.Reset();
		return FAILED(finalized) ? finalized : result;
	}

private:
	HRESULT Open(const std::wstring& path, bool hardware)
	{
		m_writer.Reset();
		ComPtr<IMFAttributes> attributes;
		RETURN_IF_FAILED(MFCreateAttributes(&attributes, 2));
		RETURN_IF_FAILED(attributes->SetUINT32(MF_READWRITE_ENABLE_HARDWARE_TRANSFORMS, hardware));
		RETURN_IF_FAILED(attributes->SetGUID(MF_TRANSCODE_CONTAINERTYPE, MFTranscodeContainerType_MPEG4));
		RETURN_IF_FAILED(MFCreateSinkWriterFromURL(path.c_str(), NULL, attributes.Get(), &m_writer));

		ComPtr<IMFMediaType> video;
		RETURN_IF_FAILED(CreateVideoType(MFVideoFormat_H264, &video));
		RETURN_IF_FAILED(video->SetUINT32(MF_MT_AVG_BITRATE, VideoBitrate(m_width, m_height)));
		RETURN_IF_FAILED(video->SetUINT32(MF_MT_MPEG2_PROFILE, eAVEncH264VProfile_High));
		RETURN_IF_FAILED(m_writer->AddStream(video.Get(), &m_videoStream));
		ComPtr<IMFMediaType> picture;
		RETURN_IF_FAILED(CreateVideoType(MFVideoFormat_NV12, &picture));
		RETURN_IF_FAILED(picture->SetUINT32(MF_MT_DEFAULT_STRIDE, (UINT32)m_width));
		RETURN_IF_FAILED(m_writer->SetInputMediaType(m_videoStream, picture.Get(), NULL));

		ComPtr<IMFMediaType> audio;
		RETURN_IF_FAILED(CreateAudioType(MFAudioFormat_AAC, &audio));
		RETURN_IF_FAILED(audio->SetUINT32(MF_MT_AUDIO_AVG_BYTES_PER_SECOND, 24000));
		RETURN_IF_FAILED(m_writer->AddStream(audio.Get(), &m_audioStream));
		ComPtr<IMFMediaType> samples;
		RETURN_IF_FAILED(CreateAudioType(MFAudioFormat_PCM, &samples));
		RETURN_IF_FAILED(samples->SetUINT32(MF_MT_AUDIO_BLOCK_ALIGNMENT, kAudioChannels * 2));
		RETURN_IF_FAILED(samples->SetUINT32(MF_MT_AUDIO_AVG_BYTES_PER_SECOND, kAudioRate * kAudioChannels * 2));
		RETURN_IF_FAILED(m_writer->SetInputMediaType(m_audioStream, samples.Get(), NULL));
		return m_writer->BeginWriting();
	}

	HRESULT CreateVideoType(const GUID& format, IMFMediaType** type) const
	{
		RETURN_IF_FAILED(MFCreateMediaType(type));
		IMFMediaType* t = *type;
		RETURN_IF_FAILED(t->SetGUID(MF_MT_MAJOR_TYPE, MFMediaType_Video));
		RETURN_IF_FAILED(t->SetGUID(MF_MT_SUBTYPE, format));
		RETURN_IF_FAILED(MFSetAttributeSize(t, MF_MT_FRAME_SIZE, (UINT32)m_width, (UINT32)m_height));
		RETURN_IF_FAILED(MFSetAttributeRatio(t, MF_MT_FRAME_RATE, kNominalFps, 1));
		RETURN_IF_FAILED(MFSetAttributeRatio(t, MF_MT_PIXEL_ASPECT_RATIO, 1, 1));
		RETURN_IF_FAILED(t->SetUINT32(MF_MT_INTERLACE_MODE, MFVideoInterlace_Progressive));
		RETURN_IF_FAILED(t->SetUINT32(MF_MT_YUV_MATRIX, MFVideoTransferMatrix_BT709));
		RETURN_IF_FAILED(t->SetUINT32(MF_MT_VIDEO_PRIMARIES, MFVideoPrimaries_BT709));
		RETURN_IF_FAILED(t->SetUINT32(MF_MT_TRANSFER_FUNCTION, MFVideoTransFunc_709));
		return t->SetUINT32(MF_MT_VIDEO_NOMINAL_RANGE, MFNominalRange_16_235);
	}

	static HRESULT CreateAudioType(const GUID& format, IMFMediaType** type)
	{
		RETURN_IF_FAILED(MFCreateMediaType(type));
		IMFMediaType* t = *type;
		RETURN_IF_FAILED(t->SetGUID(MF_MT_MAJOR_TYPE, MFMediaType_Audio));
		RETURN_IF_FAILED(t->SetGUID(MF_MT_SUBTYPE, format));
		RETURN_IF_FAILED(t->SetUINT32(MF_MT_AUDIO_BITS_PER_SAMPLE, 16));
		RETURN_IF_FAILED(t->SetUINT32(MF_MT_AUDIO_SAMPLES_PER_SECOND, kAudioRate));
		return t->SetUINT32(MF_MT_AUDIO_NUM_CHANNELS, kAudioChannels);
	}

	HRESULT WriteSample(DWORD stream, IMFMediaBuffer* buffer, LONGLONG time, LONGLONG duration)
	{
		ComPtr<IMFSample> sample;
		RETURN_IF_FAILED(MFCreateSample(&sample));
		RETURN_IF_FAILED(sample->AddBuffer(buffer));
		RETURN_IF_FAILED(sample->SetSampleTime(time));
		RETURN_IF_FAILED(sample->SetSampleDuration(duration));
		return m_writer->WriteSample(stream, sample.Get());
	}

	HRESULT WritePictureSample(LONGLONG time)
	{
		if (!m_picture) {
			return S_OK;
		}
		// Times have to rise; a picture queued while the previous one was
		// being repeated can be a moment older.
		m_videoTime = (std::max)(time - m_start, m_videoTime + kMillisecond);
		return WriteSample(m_videoStream, m_picture.Get(), m_videoTime, kFrameDuration);
	}

	HRESULT WriteAudioSample(const int16_t* samples, int frames)
	{
		if (frames <= 0) {
			return S_OK;
		}
		const DWORD size = (DWORD)frames * kAudioChannels * 2;
		ComPtr<IMFMediaBuffer> buffer;
		RETURN_IF_FAILED(MFCreateMemoryBuffer(size, &buffer));
		BYTE* data = NULL;
		RETURN_IF_FAILED(buffer->Lock(&data, NULL, NULL));
		if (samples != NULL) {
			memcpy(data, samples, size);
		} else {
			memset(data, 0, size);
		}
		buffer->Unlock();
		RETURN_IF_FAILED(buffer->SetCurrentLength(size));
		const LONGLONG time = m_audioFrames * kSecond / kAudioRate;
		m_audioFrames += frames;
		return WriteSample(m_audioStream, buffer.Get(), time,
			m_audioFrames * kSecond / kAudioRate - time);
	}

	HRESULT WriteSilenceUntil(LONGLONG time)
	{
		LONGLONG missing = (time - m_start) * kAudioRate / kSecond - m_audioFrames;
		while (missing > 0) {
			const int frames = (int)(std::min)(missing, (LONGLONG)kAudioRate / 10);
			RETURN_IF_FAILED(WriteAudioSample(NULL, frames));
			missing -= frames;
		}
		return S_OK;
	}

	// Linear, carrying its position and the last sample over to the next block.
	void Resample(const int16_t* samples, int frames, int sampleRate)
	{
		m_resampled.clear();
		const double step = (double)sampleRate / kAudioRate;
		// Position 0 is the last sample of the previous block.
		for (; m_resamplePhase < frames; m_resamplePhase += step) {
			const int index = (int)m_resamplePhase;
			const double fraction = m_resamplePhase - index;
			for (int c = 0; c < 2; c++) {
				const int a = index == 0 ? m_resampleLast[c] : samples[(index - 1) * 2 + c];
				const int b = samples[index * 2 + c];
				m_resampled.push_back((int16_t)std::lrint(a + (b - a) * fraction));
			}
		}
		m_resamplePhase -= frames;
		m_resampleLast[0] = samples[(frames - 1) * 2];
		m_resampleLast[1] = samples[(frames - 1) * 2 + 1];
	}

	ComPtr<IMFSinkWriter> m_writer;
	DWORD m_videoStream = 0;
	DWORD m_audioStream = 0;
	int m_width = 0;
	int m_height = 0;
	LONGLONG m_start = 0;
	LONGLONG m_videoTime = -kMillisecond;  // Of the last picture written, from m_start
	ComPtr<IMFMediaBuffer> m_picture;      // That picture
	LONGLONG m_audioFrames = 0;            // Written so far
	LONGLONG m_lastAudio = 0;              // When sound last arrived
	bool m_audioPlaced = false;            // False at the start and after silence
	double m_resamplePhase = 0.0;
	int m_resampleLast[2] = {};
	std::vector<int16_t> m_resampled;
};

CRecorder::CRecorder()
	: m_callback(NULL), m_context(NULL), m_thread(NULL), m_recording(0), m_startTime(0),
	m_files(0), m_frameBytes(0)
{
	InitializeSRWLock(&m_lock);
	m_wake = CreateEvent(NULL, FALSE, FALSE, NULL);
}

CRecorder::~CRecorder()
{
	StopAndWait();
	if (m_wake != NULL) {
		CloseHandle(m_wake);
	}
}

bool CRecorder::Start(const wchar_t* path, FinishedCallback callback, void* context)
{
	if (m_wake == NULL || path == NULL) {
		return false;
	}
	if (m_thread != NULL) {
		if (WaitForSingleObject(m_thread, 0) != WAIT_OBJECT_0) {
			return false;
		}
		CloseHandle(m_thread);
		m_thread = NULL;
	}
	m_path = path;
	m_callback = callback;
	m_context = context;
	m_files = 0;
	m_startTime = Now();
	InterlockedExchange(&m_recording, 1);
	m_thread = CreateThread(NULL, 0, ThreadProc, this, 0, NULL);
	if (m_thread == NULL) {
		InterlockedExchange(&m_recording, 0);
		return false;
	}
	return true;
}

void CRecorder::Stop()
{
	if (InterlockedExchange(&m_recording, 0) != 0) {
		SetEvent(m_wake);
	}
}

void CRecorder::StopAndWait()
{
	Stop();
	if (m_thread != NULL) {
		WaitForSingleObject(m_thread, INFINITE);
		CloseHandle(m_thread);
		m_thread = NULL;
	}
}

bool CRecorder::IsRecording() const
{
	return m_recording != 0;
}

float CRecorder::Seconds() const
{
	return IsRecording() ? (float)((double)(Now() - m_startTime) / kSecond) : 0.0f;
}

void CRecorder::PushFrame(const uint8_t* const plane[3], int width, int height,
	int rotation, bool mirror, bool flip)
{
	if (!IsRecording() || width < 2 || height < 2) {
		return;
	}
	const LONGLONG time = Now();
	const size_t luma = (size_t)width * height;
	const size_t chroma = (size_t)((width + 1) / 2) * ((height + 1) / 2);
	const size_t size = luma + chroma * 2;
	std::unique_ptr<SFrame> frame;
	AcquireSRWLockExclusive(&m_lock);
	const bool full = m_frameBytes + size > kMaxFrameBytes;
	if (!full) {
		m_frameBytes += size;
		if (!m_freeFrames.empty()) {
			frame = std::move(m_freeFrames.back());
			m_freeFrames.pop_back();
		}
	}
	ReleaseSRWLockExclusive(&m_lock);
	if (full) {
		// The encoder is behind; this picture is left out.
		return;
	}

	try {
		if (!frame) {
			frame.reset(new SFrame());
		}
		frame->data.resize(size);
	} catch (const std::bad_alloc&) {
		AcquireSRWLockExclusive(&m_lock);
		m_frameBytes -= size;
		ReleaseSRWLockExclusive(&m_lock);
		return;
	}
	memcpy(frame->data.data(), plane[0], luma);
	memcpy(frame->data.data() + luma, plane[1], chroma);
	memcpy(frame->data.data() + luma + chroma, plane[2], chroma);
	frame->time = time;
	frame->width = width;
	frame->height = height;
	frame->rotation = rotation;
	frame->mirror = mirror;
	frame->flip = flip;
	AcquireSRWLockExclusive(&m_lock);
	m_frames.push_back(std::move(frame));
	ReleaseSRWLockExclusive(&m_lock);
	SetEvent(m_wake);
}

void CRecorder::PushAudio(const int16_t* samples, int frames, int channels, int sampleRate)
{
	if (!IsRecording() || frames <= 0 || channels < 1 || channels > 2 || sampleRate <= 0) {
		return;
	}
	SAudio audio;
	audio.time = Now();
	audio.sampleRate = sampleRate;
	audio.samples.resize((size_t)frames * 2);
	for (int i = 0; i < frames; i++) {
		audio.samples[(size_t)i * 2] = samples[i * channels];
		audio.samples[(size_t)i * 2 + 1] = samples[i * channels + channels - 1];
	}
	AcquireSRWLockExclusive(&m_lock);
	if (m_audio.size() < kMaxQueuedAudio) {
		m_audio.push_back(std::move(audio));
	}
	ReleaseSRWLockExclusive(&m_lock);
	SetEvent(m_wake);
}

DWORD WINAPI CRecorder::ThreadProc(LPVOID parameter)
{
	CRecorder* recorder = (CRecorder*)parameter;
	const HRESULT com = CoInitializeEx(NULL, COINIT_MULTITHREADED);
	HRESULT result = HRESULT_FROM_WIN32(ERROR_MOD_NOT_FOUND);
	// Looked for first: a delay-loaded function that is missing raises an
	// exception.
	if (LoadLibraryExW(L"mfplat.dll", NULL, LOAD_LIBRARY_SEARCH_SYSTEM32) != NULL &&
		LoadLibraryExW(L"mfreadwrite.dll", NULL, LOAD_LIBRARY_SEARCH_SYSTEM32) != NULL) {
		result = MFStartup(MF_VERSION, MFSTARTUP_LITE);
		if (SUCCEEDED(result)) {
			try {
				result = recorder->Run();
			} catch (const std::bad_alloc&) {
				result = E_OUTOFMEMORY;
			}
			MFShutdown();
		}
	}
	InterlockedExchange(&recorder->m_recording, 0);

	// The buffers are large and the next recording may be a long way off.
	AcquireSRWLockExclusive(&recorder->m_lock);
	recorder->m_frames.clear();
	recorder->m_freeFrames.clear();
	recorder->m_frames.shrink_to_fit();
	recorder->m_frameBytes = 0;
	recorder->m_audio.clear();
	ReleaseSRWLockExclusive(&recorder->m_lock);
	std::vector<uint8_t>().swap(recorder->m_oriented);

	DebugLogger::Write("record", "recording ended: %d file(s), result 0x%08X", recorder->m_files, (unsigned int)result);
	if (recorder->m_callback != NULL) {
		recorder->m_callback(recorder->m_context, recorder->m_path.c_str(), recorder->m_files, result);
	}
	if (SUCCEEDED(com)) {
		CoUninitialize();
	}
	return 0;
}

HRESULT CRecorder::Run()
{
	std::unique_ptr<CFile> file;
	HRESULT result = S_OK;
	bool running = true;
	while (running && SUCCEEDED(result)) {
		WaitForSingleObject(m_wake, 50);
		running = IsRecording();

		std::vector<std::unique_ptr<SFrame>> frames;
		std::vector<SAudio> audio;
		AcquireSRWLockExclusive(&m_lock);
		frames.swap(m_frames);
		audio.swap(m_audio);
		const LONGLONG now = Now();
		ReleaseSRWLockExclusive(&m_lock);

		// In the order they came, so that sound ends up in the right file.
		size_t nextAudio = 0;
		for (std::unique_ptr<SFrame>& frame : frames) {
			for (; SUCCEEDED(result) && nextAudio < audio.size() && audio[nextAudio].time < frame->time; nextAudio++) {
				result = file ? file->WriteAudio(audio[nextAudio]) : S_OK;
			}
			if (SUCCEEDED(result)) {
				result = WriteFrame(*frame, file);
			}
			ReleaseFrame(frame);
		}
		for (; SUCCEEDED(result) && file && nextAudio < audio.size(); nextAudio++) {
			result = file->WriteAudio(audio[nextAudio]);
		}
		if (SUCCEEDED(result) && file && running) {
			result = file->KeepUp(now);
		}

	}
	// Also after an error: what was recorded up to then is worth keeping.
	if (file) {
		const HRESULT finished = file->Finish(Now());
		if (SUCCEEDED(result)) {
			result = finished;
		}
	}
	return result;
}

void CRecorder::ReleaseFrame(std::unique_ptr<SFrame>& frame)
{
	AcquireSRWLockExclusive(&m_lock);
	m_frameBytes -= frame->data.size();
	if (m_freeFrames.size() < kKeptFrames) {
		m_freeFrames.push_back(std::move(frame));
	}
	ReleaseSRWLockExclusive(&m_lock);
	// Freed here, outside the lock, if it was not kept.
	frame.reset();
}

HRESULT CRecorder::WriteFrame(const SFrame& frame, std::unique_ptr<CFile>& file)
{
	const size_t luma = (size_t)frame.width * frame.height;
	const size_t chroma = (size_t)((frame.width + 1) / 2) * ((frame.height + 1) / 2);
	const uint8_t* plane[3] = { frame.data.data(), frame.data.data() + luma, frame.data.data() + luma + chroma };
	int width = frame.width;
	int height = frame.height;
	if (frame.rotation != 0 || frame.mirror || frame.flip) {
		m_oriented.resize(luma + chroma * 2);
		uint8_t* target[3] = { m_oriented.data(), m_oriented.data() + luma, m_oriented.data() + luma + chroma };
		Picture_Orient(plane, width, height, frame.rotation, frame.mirror, frame.flip, target);
		for (int p = 0; p < 3; p++) {
			plane[p] = target[p];
		}
		if (frame.rotation % 180 != 0) {
			std::swap(width, height);
		}
	}

	const int fileWidth = width & ~1;
	const int fileHeight = height & ~1;
	if (!file || file->Width() != fileWidth || file->Height() != fileHeight) {
		if (file) {
			const HRESULT finished = file->Finish(frame.time);
			file.reset();
			RETURN_IF_FAILED(finished);
		}
		std::unique_ptr<CFile> next(new CFile());
		RETURN_IF_FAILED(next->Open(NextPath(), fileWidth, fileHeight, frame.time));
		file = std::move(next);
		m_files++;
	}
	return file->WritePicture(plane, width, height, frame.time);
}

std::wstring CRecorder::NextPath() const
{
	if (m_files == 0) {
		return m_path;
	}
	const size_t dot = m_path.rfind(L'.');
	return m_path.substr(0, dot) + L" (" + std::to_wstring(m_files + 1) + L")" + m_path.substr(dot);
}
