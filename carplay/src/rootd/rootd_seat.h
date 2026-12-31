#pragma once

#include <stdbool.h>

// CarPlay 【高级功能 → 座椅调节功能】后端：写入/回读
// FEATURE_enableSeatAdjustment，状态发布到 /run/allplay-rootd.seat。
int rootd_seat_init(void);
bool rootd_seat_start(bool on);
bool rootd_seat_tick(int *state_out);
void rootd_seat_close(void);