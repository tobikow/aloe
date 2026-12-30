#ifndef PICTURE_TESTS_H
#define PICTURE_TESTS_H

#ifdef __cplusplus
extern "C" {
#endif

/* Checks the conversions AirPlayCore uses for screenshots and recordings.
 * Exits the process with a message on the first failed check. */
void run_picture_tests(void);

#ifdef __cplusplus
}
#endif

#endif
