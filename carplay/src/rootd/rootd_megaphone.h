#pragma once

#include <stdbool.h>

// Persistent switch for the in-drive megaphone/boombox unlock. The flag file
// and switch/watch/restore scripts live under /home/car/megaphone_unlock.
int rootd_megaphone_init(void);
bool rootd_megaphone_start(bool on);
bool rootd_megaphone_tick(int *state);
void rootd_megaphone_close(void);