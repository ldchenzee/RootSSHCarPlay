#pragma once

// CarPlay 高级功能里的“座椅调节功能”开关：rootd 通过车机 LocalDataValue
// 写入/回读 FEATURE_enableSeatAdjustment，并把实际状态发布给设置界面。
#define ALLPLAY_SEAT_FEATURE "FEATURE_enableSeatAdjustment"
#define ALLPLAY_SEAT_STATE_FILE "/run/allplay-rootd.seat"
#define ALLPLAY_SEAT_SAVED_FILE "/home/car/allplay/carplay_seat_adjust"
#define ALLPLAY_SEAT_LV "/usr/local/bin/lv"
#define ALLPLAY_SEAT_GDBUS "/usr/bin/gdbus"