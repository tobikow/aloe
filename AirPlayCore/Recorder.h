#pragma once

#include <Windows.h>
#include <stdint.h>
#include <memory>
#include <string>
#include <vector>

// Records the mirrored picture and sound to MP4 files (H.264 and AAC) with
// Media Foundation, on the video card where it can.
//
// The render thread hands over every picture it shows and the audio thread
// every block it plays; both only copy. A thread of the recorder's own converts
// and encodes, so a slow disk or encoder costs frames in the file, never
// smooth playback.
//
// A video file has one size. When the picture's size changes, which includes
// turning the device or the view, the recording goes on in another file.
class CRecorder
{
public:
	// Called once per recording, on the recorder's thread. files is how many
	// were written, path the first of them. error is an HRESULT, S_OK if all
	// went well.
	typedef void(*FinishedCallback)(void* context, const wchar_t* path, int files, HRESULT error);

	CRecorder();
	~CRecorder();

	// False if a recording is running or still being saved. path ends in .mp4;
	// further files get a number before that.
	bool Start(const wchar_t* path, FinishedCallback callback, void* context);
	// Ends the recording; FinishedCallback follows once it is saved.
	void Stop();
	// Ends the recording and returns when it is saved.
	void StopAndWait();

	bool IsRecording() const;
	float Seconds() const;

	// A picture as it is shown: tightly packed YUV 4:2:0, see Picture_Orient.
	void PushFrame(const uint8_t* const plane[3], int width, int height,
		int rotation, bool mirror, bool flip);
	// 16-bit interleaved samples that start playing now.
	void PushAudio(const int16_t* samples, int frames, int channels, int sampleRate);

private:
	struct SFrame
	{
		LONGLONG time;
		int width;
		int height;
		int rotation;
		bool mirror;
		bool flip;
		std::vector<uint8_t> data;
	};
	struct SAudio
	{
		LONGLONG time;
		int sampleRate;
		std::vector<int16_t> samples;  // Stereo
	};
	class CFile;

	CRecorder(const CRecorder&);
	CRecorder& operator=(const CRecorder&);

	static DWORD WINAPI ThreadProc(LPVOID parameter);
	HRESULT Run();
	void ReleaseFrame(std::unique_ptr<SFrame>& frame);
	HRESULT WriteFrame(const SFrame& frame, std::unique_ptr<CFile>& file);
	std::wstring NextPath() const;

	std::wstring m_path;
	FinishedCallback m_callback;
	void* m_context;
	HANDLE m_thread;
	HANDLE m_wake;
	volatile LONG m_recording;   // Pictures and sound are taken
	LONGLONG m_startTime;
	int m_files;                 // Recorder thread
	std::vector<uint8_t> m_oriented;

	SRWLOCK m_lock;              // Guards the queues
	std::vector<std::unique_ptr<SFrame>> m_frames;
	std::vector<std::unique_ptr<SFrame>> m_freeFrames;
	size_t m_frameBytes;         // Of the pictures not written yet
	std::vector<SAudio> m_audio;
};
