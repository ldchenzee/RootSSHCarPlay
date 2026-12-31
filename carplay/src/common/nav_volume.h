#pragma once

// Independent gain for CarPlay navigation prompt audio only. The file is
// shared by carplay-view (writer) and carplay-allplay (reader); both run as
// car, so no stereo/media or vehicle volume controls are touched.
#define ALLPLAY_NAV_VOLUME_FILE "/home/car/allplay/carplay_nav_volume"

enum {
    ALLPLAY_NAV_VOLUME_DEFAULT = 100,
    ALLPLAY_NAV_VOLUME_MIN = 0,
    ALLPLAY_NAV_VOLUME_MAX = 200,
    ALLPLAY_NAV_VOLUME_STEP = 10
};