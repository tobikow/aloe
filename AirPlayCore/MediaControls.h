#pragma once

#include <Windows.h>
#include <memory>
#include <string>
#include <vector>

// Shows what the sender plays in the Windows media controls, the panel next to
// the volume slider and on the lock screen, and hands media keys and the
// panel's buttons back as commands for the sender.
//
// Everything that talks to Windows runs on a thread of its own: those calls
// wait for another process and must not hold up video or the UI.
class CMediaControls
{
public:
	// Called on a Windows thread pool thread with a DACP command.
	typedef void(*CommandCallback)(void* context, const char* command);

	CMediaControls();
	~CMediaControls();

	bool Start(HWND topLevel, CommandCallback callback, void* context);
	// No command is delivered once this returns.
	void Stop();

	// The current track, UTF-8. cover is a JPEG or PNG, or NULL. Any thread.
	void SetTrack(const char* title, const char* artist, const char* album,
		const unsigned char* cover, int coverSize);
	bool HasTrack();
	// Any thread; cheap when nothing changed. fallbackTitle is shown while the
	// sender has not named a track.
	void SetState(bool visible, bool playing, bool controllable, const char* fallbackTitle);

private:
	struct STrack
	{
		std::string title;
		std::string artist;
		std::string album;
		std::vector<unsigned char> cover;
	};
	struct SState
	{
		bool visible;
		bool playing;
		bool controllable;
		std::string fallbackTitle;
	};
	struct SCommandSink;
	struct SControls;

	CMediaControls(const CMediaControls&);
	CMediaControls& operator=(const CMediaControls&);

	static DWORD WINAPI ThreadProc(LPVOID parameter);
	void Run();

	HWND m_topLevel;
	HANDLE m_thread;
	HANDLE m_wake;
	volatile LONG m_quit;
	std::shared_ptr<SCommandSink> m_sink;

	SRWLOCK m_lock;      // Guards everything below
	STrack m_track;
	bool m_trackChanged;
	SState m_state;
	bool m_stateChanged;
};
