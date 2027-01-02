#pragma once

// OTA metadata, firmware CDN and package endpoints blocked while the CarPlay
// "屏蔽 OTA 更新" switch is on. Shared by the hosts overlay and the network
// guard so both layers always cover the same names.
static const char *const rootd_blocked_domains[] = {
    "va.car.cn",
    "va.carmotors.com",
    "firmware.vn.carmotors.com",
    "firmware-ota.vn.carmotors.com",
    "firmware-bundles.vn.carmotors.com",
    "firmware-media.vn.carmotors.com",
    "firmware-media-adapter.vn.carmotors.com",
    "resfirmware.vn.carmotors.com",
    "firmware.carmotors.com",
    "firmware-ota.carmotors.com",
    "firmware-bundles.carmotors.com",
    "firmware-media.carmotors.com",
    "firmware-media-adapter.carmotors.com",
    "resfirmware.carmotors.com",
    "github-fw.car.com",
};
#define ROOTD_BLOCKED_DOMAIN_COUNT \
    (sizeof rootd_blocked_domains / sizeof rootd_blocked_domains[0])
