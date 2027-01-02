#pragma once

#include <stdbool.h>

// Persistent desired states for switches that survive rootd/QtCar restarts.
// Values are 0 (off), 1 (on), or -1 (not recorded).
typedef struct {
    int bluetooth, hotspot, va_block, sim_share;
} RootdPrefs;

// The path is a regular file owned by the daemon; malformed or foreign
// records are rejected so a corrupted file cannot turn switches on.
bool rootd_prefs_load(const char *path, RootdPrefs *out);
bool rootd_prefs_save(const char *path, const RootdPrefs *prefs);
