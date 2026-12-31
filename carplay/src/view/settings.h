#pragma once

#include <stdbool.h>
#include <stddef.h>
#include <cairo.h>
#include "hotspot.h"
#include "hotspot_info.h"
#include "layout_protocol.h"
#include "rootd_devices.h"
#include "rootd_state.h"

typedef struct {
    int x, y, w, h;
    enum { SETTINGS_CORNER, SETTINGS_RAIL, SETTINGS_BELOW } position;
} SettingsBar;
enum { SETTINGS_ROWS = 3 };
typedef enum {
    SETTINGS_NONE, SETTINGS_OPEN, SETTINGS_BACK, SETTINGS_STATS, SETTINGS_BLUETOOTH,
    SETTINGS_HOTSPOT, SETTINGS_PREVIOUS, SETTINGS_NEXT,
    SETTINGS_EXPAND, SETTINGS_SHRINK, SETTINGS_DISABLED,
    SETTINGS_KEEP, SETTINGS_CONFIRM, SETTINGS_VA_BLOCK_ON, SETTINGS_VA_BLOCK_OFF,
    SETTINGS_SIM_SHARE_ON, SETTINGS_SIM_SHARE_OFF,
    SETTINGS_NAV_VOLUME_DECREASE, SETTINGS_NAV_VOLUME_INCREASE,
    SETTINGS_THEATER_ON, SETTINGS_THEATER_OFF, SETTINGS_MEGAPHONE_ON, SETTINGS_MEGAPHONE_OFF,
    SETTINGS_SEAT_ON, SETTINGS_SEAT_OFF,
    SETTINGS_REPAIR,
    SETTINGS_AUTO_RESTORE, SETTINGS_DELAY_DECREASE, SETTINGS_DELAY_INCREASE, SETTINGS_SCROLL,
    SETTINGS_SERVICE_MODE, SETTINGS_SERVICE_CANCEL, SETTINGS_SERVICE_CONFIRM,
    SETTINGS_BT_ADAPTER_AUTO, SETTINGS_BT_ADAPTER_FRONT, SETTINGS_BT_ADAPTER_REAR,
    // Each row has its own press/release target.
    SETTINGS_CONNECT, SETTINGS_FORGET = SETTINGS_CONNECT + SETTINGS_ROWS,
    SETTINGS_DISCOVER = SETTINGS_FORGET + SETTINGS_ROWS, SETTINGS_CANCEL_SEARCH, SETTINGS_PAIR
} SettingsAction;

typedef struct {
    bool on, pending, unknown, starting;
    long long wait_until;
} SettingsSwitch;

typedef struct {
    int state; // Last rootd report. Negative unavailable, zero off, positive on.
    long long wait_until;
    const char *error;
} ConfirmedSwitch;

typedef struct {
    bool open, native, show_stats, status_page;
    bool auto_restore;
    unsigned restore_seconds;
    unsigned nav_volume;             // CarPlay navigation prompt gain, percent
    bool nav_volume_ready;
    int scroll_y;
    SettingsSwitch bluetooth, hotspot;
    ConfirmedSwitch theater, megaphone, seat, va_block, sim_share;
    int repair_step;                 // 0 idle, 1 turning off, 2 turning on
    long long repair_next;
    const char *repair_notice;
    long long repair_notice_until;
    bool mfi_missing;
    RootdRadios radios;
    Hotspot network;
    struct {
        HotspotInfo value;
        int fd;
        long long deadline, next_request;
    } hotspot_info;
    long long next_refresh;
    unsigned layout_flags;
    SettingsBar bar;
    PairedDevices devices;
    bool devices_available;
    size_t page;
    struct {
        PairedDevices phones; // A nonempty adapter identifies the active search.
        int hci;
        size_t previous_page;
        long long wait_until;
        char requested[DEVICE_ID_SIZE];
    } search;
    char confirm_id[DEVICE_ID_SIZE];
    bool confirm_service, service_pending;
    long long service_deadline, service_request_ms, service_notice_until;
    const char *service_notice;
    const char *notice;
    long long notice_until;
} CarPlaySettings;

void settings_place(CarPlaySettings *s, bool native, int w, int h, int video_x, int video_y, int video_h);
bool settings_scroll(CarPlaySettings *s, int w, int h, int delta_pixels);
SettingsAction settings_hit(const CarPlaySettings *s, int w, int h, long x, long y);
void settings_activate(CarPlaySettings *s, SettingsAction action);
bool settings_refresh(CarPlaySettings *s);
void settings_clear_hotspot_info(CarPlaySettings *s);
void settings_draw(cairo_t *c, const CarPlaySettings *s, int w, int h);
