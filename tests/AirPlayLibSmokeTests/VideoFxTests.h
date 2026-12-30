#ifndef VIDEO_FX_TESTS_H
#define VIDEO_FX_TESTS_H

#ifdef __cplusplus
extern "C" {
#endif

/* Checks the picture filters of AirPlayCore on generated frames. Exits the
 * process with a message on the first failed check. */
void run_video_fx_tests(void);

#ifdef __cplusplus
}
#endif

#endif
