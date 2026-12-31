#pragma once

#include <stdbool.h>

// Persistent switch for the in-drive theater/video unlock. The flag file,
// watcher and apply/restore scripts live in /home/car/video_unlock so the
// settings page drives the same commands used from the shell.
int rootd_theater_init(void);
bool rootd_theater_start(bool on);
bool rootd_theater_tick(int *state);
void rootd_theater_close(void);
