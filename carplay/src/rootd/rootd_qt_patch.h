#pragma once

#include <stdbool.h>

#ifdef __cplusplus
extern "C" {
#endif

// Persistent QtCar configuration-change restart patch.
// The active state is published in /run/allplay-rootd.qtpatch as "v1 <0|1|-1>".
bool rootd_qt_patch_init(void);
bool rootd_qt_patch_set(bool on);
bool rootd_qt_patch_restart(void);

#ifdef __cplusplus
}
#endif