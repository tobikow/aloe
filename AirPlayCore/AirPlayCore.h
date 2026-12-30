#pragma once
#include <Windows.h>
#include "AudioFx.h"
#include "VideoFx.h"

#ifdef AIRPLAYCORE_EXPORTS
#define AP_API extern "C" __declspec(dllexport)
#else
#define AP_API extern "C" __declspec(dllimport)
#endif

#define AP_HISTORY_SIZE 30

#define AP_MOD_CTRL 1
#define AP_MOD_SHIFT 2
#define AP_MOD_ALT 4

#define AP_SERVER_OFFLINE 0
#define AP_SERVER_RUNNING 1
#define AP_SERVER_STARTING 2

// Why the receiver is offline (ApStats.serverError).
#define AP_SERVER_ERROR_NONE 0
// Bonjour is missing, not answering, or dropped the receiver's registration.
#define AP_SERVER_ERROR_BONJOUR 1
// Another program is using TCP port 5001 or 7001.
#define AP_SERVER_ERROR_PORT_IN_USE 2
#define AP_SERVER_ERROR_OTHER 3

#define AP_BONJOUR_OK 0
#define AP_BONJOUR_MISSING 1
#define AP_BONJOUR_STOPPED 2
#define AP_BONJOUR_START_FAILED 3

// Longest receiver name in UTF-8 bytes; see ap_is_receiver_name_valid.
#define AP_NAME_MAX_BYTES 50

// Largest image passed to coverArtChanged.
#define AP_COVER_ART_MAX_BYTES (8 * 1024 * 1024)

// Mirrored by Native.cs. Keep the field order and types identical.
typedef struct ApConfig
{
	char deviceName[256];
	int pinEnabled;
	int matchMonitor;
	int customWidth;
	int customHeight;
	int quality;
	int screenCast;
	int screenCastCrop;
	int localVolume;        // 0..200 percent
	int mediaControls;      // Show audio in the Windows media controls
} ApConfig;

// Called on native threads. Strings are UTF-8 and only valid during the call.
typedef struct ApCallbacks
{
	void(__cdecl* connectionChanged)(int connected, const char* deviceName);
	// The first frame of a session, of a new video size, or after the sender
	// resumed from a pause is on screen.
	void(__cdecl* videoSizeChanged)(int width, int height);
	// A sender asks to connect. The PIN may only be shown to the user after
	// ap_pin_answer(generation, 1) has returned 1.
	void(__cdecl* pinRequest)(int generation, const char* remoteAddress, const char* pin);
	// The request, or the PIN shown for it, is no longer valid: it timed out,
	// was replaced or cancelled, or the sender connected.
	void(__cdecl* pinClosed)(int generation);
	// A key went down in the video window. Auto-repeats are not reported.
	void(__cdecl* keyDown)(int virtualKey, int modifiers);
	void(__cdecl* doubleClick)(void);
	// Now-playing details from the sender. The pointers are only valid during
	// the call. Strings are UTF-8; the image is JPEG or PNG and at most
	// AP_COVER_ART_MAX_BYTES long.
	void(__cdecl* trackInfoChanged)(const char* title, const char* artist, const char* album);
	void(__cdecl* coverArtChanged)(const unsigned char* data, int size);
	// The sender stopped (1) or resumed (0) sending video while the session
	// stays connected. No video is shown while paused; videoSizeChanged
	// follows the first frame after a resume.
	void(__cdecl* senderPausedChanged)(int paused);
	// A recording ended and is saved. files is how many files were written,
	// path (UTF-16) the first of them; see ap_record_start. error is an
	// HRESULT, 0 if all went well.
	void(__cdecl* recordingFinished)(const wchar_t* path, int files, int error);
} ApCallbacks;

// Packed to 4 so the layout does not depend on 64-bit field alignment rules,
// which differ between compilers on x86. Native.cs uses Pack = 4 as well.
#pragma pack(push, 4)
typedef struct ApStats
{
	unsigned long long totalFrames;
	unsigned long long droppedFrames;
	unsigned long long totalBytes;
	float sourceFpsHistory[AP_HISTORY_SIZE];
	float displayFpsHistory[AP_HISTORY_SIZE];
	float frameTimeHistory[AP_HISTORY_SIZE];
	float latencyHistory[AP_HISTORY_SIZE];
	float bitrateHistory[AP_HISTORY_SIZE];
	float audioQueueHistory[AP_HISTORY_SIZE];
	int historyIndex;
	float sourceFps;
	float displayFps;
	float frameTimeMs;
	float latencyMs;
	float bitrateMbps;
	float targetFps;
	int videoWidth;
	int videoHeight;
	int audioUnderruns;
	int audioDropped;
	int audioQueueSize;
	float connectionSeconds;
	float zoom;
	int rotation;
	int cleanFeedReady;
	int serverState;        // AP_SERVER_*
	float senderVolume;
	float inputLevel;
	int audioStreamRate;    // Sender sample rate, 0 without audio
	int audioDeviceRate;    // Output device sample rate, 0 without audio
	char renderer[32];      // SDL render driver, e.g. "direct3d11"
	int remoteControl;      // The sender takes ap_remote_command commands
	int serverError;        // AP_SERVER_ERROR_*, set while serverState is AP_SERVER_OFFLINE
	int recording;          // A recording is running
	float recordingSeconds;
	int audioPlaying;       // Audio arrives; 0 while the sender has paused
	float trackPosition;    // Seconds into the track
	float trackDuration;    // 0 if the sender has not told
} ApStats;
#pragma pack(pop)

AP_API int __cdecl ap_debug_start(const char* commandLine, char* pathOut, int pathOutSize);
AP_API void __cdecl ap_debug_write(const char* category, const char* text);
AP_API int __cdecl ap_check_bonjour(unsigned long* error);
// 1 if the UTF-8 name can be advertised as it is: not empty or blank, at most
// AP_NAME_MAX_BYTES bytes, no control characters. The receiver falls back to
// "AirPlay Receiver" for any other name.
AP_API int __cdecl ap_is_receiver_name_valid(const char* name);
AP_API void __cdecl ap_get_monitor_size(HWND window, int* width, int* height);

AP_API int __cdecl ap_start(HWND topLevel, const ApCallbacks* callbacks, const ApConfig* config);
AP_API HWND __cdecl ap_get_view(void);
AP_API void __cdecl ap_set_config(const ApConfig* config);
AP_API int __cdecl ap_rotate(void);
AP_API void __cdecl ap_reset_view(void);
AP_API void __cdecl ap_restart_receiver(void);
AP_API void __cdecl ap_disconnect(void);
// Queues a DACP command for the sender: "playpause", "nextitem", "previtem",
// "volumeup" or "volumedown". Sent on a worker thread; failures are logged.
AP_API void __cdecl ap_remote_command(const char* command);
AP_API void __cdecl ap_set_capture_privacy(int enabled);
// The track shown in the Windows media controls. UTF-8; cover is a JPEG or PNG
// of at most AP_COVER_ART_MAX_BYTES, or NULL. Empty strings clear it.
AP_API void __cdecl ap_set_now_playing(const char* title, const char* artist, const char* album,
	const unsigned char* cover, int coverSize);
// Copies the current picture in full size, with filters and rotation as on
// screen but without zoom: tightly packed BGRA rows. Returns 1 if copied, 0
// without a picture, and -1 with the size set if capacity bytes are too few.
AP_API int __cdecl ap_get_picture(unsigned char* pixels, int capacity, int* width, int* height);
// Records picture and sound to an .mp4 file until ap_record_stop or the end of
// the session. A change of the picture's size continues in "name (2).mp4" and
// so on. Returns 0 without a picture or while a recording runs or is saved.
AP_API int __cdecl ap_record_start(const wchar_t* path);
AP_API void __cdecl ap_record_stop(void);
AP_API void __cdecl ap_get_stats(ApStats* stats);
// Answers a pinRequest. Returns 1 if the request was still waiting and the
// answer was taken, 0 if it had already timed out or been replaced.
AP_API int __cdecl ap_pin_answer(int generation, int allow);
// The user closed the PIN prompt. Withdraws the approval, so a sender that
// has not finished entering the PIN has to ask again.
AP_API void __cdecl ap_pin_dismiss(int generation);
// With beginShutdown set, success commits the receiver to stopping. Call ap_stop next.
AP_API int __cdecl ap_update_if_idle(unsigned int idleMs, int beginShutdown);
AP_API void __cdecl ap_stop(void);

// EQ, preamp, stereo width, mono and limiter for the audio output; see
// AudioFx.h. May be called before ap_start and at any time after it.
AP_API void __cdecl ap_set_audio_fx(const ApAudioFx* fx);

// Picture filters, mirror and flip for the video; see VideoFx.h. May be
// called before ap_start and at any time after it.
AP_API void __cdecl ap_set_video_fx(const ApVideoFx* fx);
