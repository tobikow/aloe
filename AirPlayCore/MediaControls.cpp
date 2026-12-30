#include "MediaControls.h"

#include <systemmediatransportcontrolsinterop.h>
#include <winrt/Windows.Foundation.h>
#include <winrt/Windows.Media.h>
#include <winrt/Windows.Storage.Streams.h>

#include "DebugLogger.h"

#pragma comment(lib, "runtimeobject.lib")
#pragma comment(lib, "oleaut32.lib")

using namespace winrt::Windows::Media;
using namespace winrt::Windows::Storage::Streams;

// Button presses arrive on thread pool threads, possibly while Stop runs.
struct CMediaControls::SCommandSink
{
	SRWLOCK lock = SRWLOCK_INIT;
	CommandCallback callback = NULL;
	void* context = NULL;

	void Send(const char* command)
	{
		AcquireSRWLockShared(&lock);
		if (callback != NULL) {
			callback(context, command);
		}
		ReleaseSRWLockShared(&lock);
	}

	void Close()
	{
		AcquireSRWLockExclusive(&lock);
		callback = NULL;
		ReleaseSRWLockExclusive(&lock);
	}
};

// The Windows side. Only the thread in Run uses it.
struct CMediaControls::SControls
{
	SystemMediaTransportControls controls{ nullptr };
	winrt::event_token pressed{};

	void Open(HWND topLevel, const std::shared_ptr<SCommandSink>& sink)
	{
		auto interop = winrt::get_activation_factory<SystemMediaTransportControls,
			ISystemMediaTransportControlsInterop>();
		winrt::check_hresult(interop->GetForWindow(topLevel,
			winrt::guid_of<SystemMediaTransportControls>(), winrt::put_abi(controls)));
		pressed = controls.ButtonPressed(
			[sink](const SystemMediaTransportControls&, const SystemMediaTransportControlsButtonPressedEventArgs& args) {
				switch (args.Button()) {
				case SystemMediaTransportControlsButton::Play:
				case SystemMediaTransportControlsButton::Pause:
					// Whether the sender plays is inferred from its audio, so
					// it is asked to toggle, which is right either way.
					sink->Send("playpause");
					break;
				case SystemMediaTransportControlsButton::Next:
					sink->Send("nextitem");
					break;
				case SystemMediaTransportControlsButton::Previous:
					sink->Send("previtem");
					break;
				default:
					break;
				}
			});
	}

	void ShowTrack(const STrack& track, const std::string& fallbackTitle)
	{
		SystemMediaTransportControlsDisplayUpdater updater = controls.DisplayUpdater();
		updater.ClearAll();
		updater.Type(MediaPlaybackType::Music);
		updater.MusicProperties().Title(
			winrt::to_hstring(track.title.empty() ? fallbackTitle : track.title));
		updater.MusicProperties().Artist(winrt::to_hstring(track.artist));
		updater.MusicProperties().AlbumTitle(winrt::to_hstring(track.album));
		if (!track.cover.empty()) {
			InMemoryRandomAccessStream stream;
			DataWriter writer(stream);
			writer.WriteBytes(winrt::array_view<const uint8_t>(
				track.cover.data(), track.cover.data() + track.cover.size()));
			writer.StoreAsync().get();
			writer.DetachStream();
			stream.Seek(0);
			updater.Thumbnail(RandomAccessStreamReference::CreateFromStream(stream));
		}
		updater.Update();
	}

	void ShowState(const SState& state)
	{
		// Windows leaves out a player that can neither play nor pause, so
		// these two stay on even if the sender takes no commands.
		controls.IsPlayEnabled(true);
		controls.IsPauseEnabled(true);
		controls.IsNextEnabled(state.controllable);
		controls.IsPreviousEnabled(state.controllable);
		controls.PlaybackStatus(state.playing ? MediaPlaybackStatus::Playing : MediaPlaybackStatus::Paused);
		controls.IsEnabled(true);
	}

	void Hide()
	{
		controls.PlaybackStatus(MediaPlaybackStatus::Closed);
		controls.DisplayUpdater().ClearAll();
		controls.DisplayUpdater().Update();
		controls.IsEnabled(false);
	}

	void Close()
	{
		if (controls != nullptr) {
			controls.ButtonPressed(pressed);
			Hide();
			controls = nullptr;
		}
	}
};

CMediaControls::CMediaControls()
	: m_topLevel(NULL), m_thread(NULL), m_wake(NULL), m_quit(0), m_trackChanged(false),
	m_state(), m_stateChanged(false)
{
	InitializeSRWLock(&m_lock);
	m_wake = CreateEvent(NULL, FALSE, FALSE, NULL);
}

CMediaControls::~CMediaControls()
{
	Stop();
	if (m_wake != NULL) {
		CloseHandle(m_wake);
	}
}

bool CMediaControls::Start(HWND topLevel, CommandCallback callback, void* context)
{
	if (m_thread != NULL || m_wake == NULL) {
		return false;
	}
	m_topLevel = topLevel;
	m_sink = std::make_shared<SCommandSink>();
	m_sink->callback = callback;
	m_sink->context = context;
	InterlockedExchange(&m_quit, 0);
	m_thread = CreateThread(NULL, 0, ThreadProc, this, 0, NULL);
	return m_thread != NULL;
}

void CMediaControls::Stop()
{
	if (m_sink) {
		m_sink->Close();
	}
	if (m_thread != NULL) {
		InterlockedExchange(&m_quit, 1);
		SetEvent(m_wake);
		WaitForSingleObject(m_thread, INFINITE);
		CloseHandle(m_thread);
		m_thread = NULL;
	}
}

void CMediaControls::SetTrack(const char* title, const char* artist, const char* album,
	const unsigned char* cover, int coverSize)
{
	STrack track;
	track.title = title != NULL ? title : "";
	track.artist = artist != NULL ? artist : "";
	track.album = album != NULL ? album : "";
	if (cover != NULL && coverSize > 0) {
		track.cover.assign(cover, cover + coverSize);
	}
	AcquireSRWLockExclusive(&m_lock);
	std::swap(m_track, track);
	m_trackChanged = true;
	ReleaseSRWLockExclusive(&m_lock);
	if (m_wake != NULL) {
		SetEvent(m_wake);
	}
}

bool CMediaControls::HasTrack()
{
	AcquireSRWLockShared(&m_lock);
	const bool named = !m_track.title.empty();
	ReleaseSRWLockShared(&m_lock);
	return named;
}

void CMediaControls::SetState(bool visible, bool playing, bool controllable, const char* fallbackTitle)
{
	AcquireSRWLockExclusive(&m_lock);
	const bool titleChanged = m_state.fallbackTitle != fallbackTitle;
	const bool changed = titleChanged || m_state.visible != visible ||
		m_state.playing != playing || m_state.controllable != controllable;
	if (changed) {
		m_state.visible = visible;
		m_state.playing = playing;
		m_state.controllable = controllable;
		m_state.fallbackTitle = fallbackTitle;
		m_stateChanged = true;
		m_trackChanged |= titleChanged;
	}
	ReleaseSRWLockExclusive(&m_lock);
	if (changed && m_wake != NULL) {
		SetEvent(m_wake);
	}
}

DWORD WINAPI CMediaControls::ThreadProc(LPVOID parameter)
{
	((CMediaControls*)parameter)->Run();
	return 0;
}

void CMediaControls::Run()
{
	winrt::init_apartment(winrt::apartment_type::multi_threaded);
	{
		SControls controls;
		bool shown = false;
		while (true) {
			WaitForSingleObject(m_wake, INFINITE);
			if (InterlockedCompareExchange(&m_quit, 0, 0) != 0) {
				break;
			}

			STrack track;
			AcquireSRWLockExclusive(&m_lock);
			const SState state = m_state;
			const bool trackChanged = m_trackChanged;
			const bool stateChanged = m_stateChanged;
			const bool needTrack = state.visible && (trackChanged || !shown);
			if (needTrack) {
				track = m_track;
			}
			// A track that arrives while nothing is shown is picked up later:
			// showing always starts with the current one.
			m_trackChanged = false;
			m_stateChanged = false;
			ReleaseSRWLockExclusive(&m_lock);

			try {
				if (state.visible) {
					if (controls.controls == nullptr) {
						controls.Open(m_topLevel, m_sink);
					}
					if (needTrack) {
						controls.ShowTrack(track, state.fallbackTitle);
					}
					if (stateChanged || !shown) {
						controls.ShowState(state);
					}
				} else if (shown) {
					controls.Hide();
				}
				if (shown != state.visible) {
					DebugLogger::Write("media", "media controls %s", state.visible ? "shown" : "hidden");
				}
				shown = state.visible;
			} catch (const winrt::hresult_error& error) {
				// Playback goes on without them.
				DebugLogger::Write("media", "media controls failed: 0x%08X", (unsigned int)error.code());
			}
		}
		try {
			controls.Close();
		} catch (const winrt::hresult_error&) {
		}
	}
	winrt::uninit_apartment();
}
