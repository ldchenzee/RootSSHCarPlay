#pragma once

#include <stdbool.h>

#ifdef __cplusplus
extern "C" {
#endif

int rootd_optimize_init(void);
bool rootd_optimize_start(void);
bool rootd_optimize_tick(void);
void rootd_optimize_close(void);

#ifdef __cplusplus
}
#endif