#pragma once

#include <stdbool.h>

// CarPlay 设置页【高级功能 → 维修模式】后端。
// 只在 P 挡且已驻车时执行 /usr/local/bin/sdv GUI_serviceMode true；
// 结果带单调时钟时间戳发布到 /run/allplay-rootd.service，供设置页轮询。
int rootd_service_mode_init(void);
bool rootd_service_mode_start(void);
bool rootd_service_mode_tick(void);
void rootd_service_mode_close(void);