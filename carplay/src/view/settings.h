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
    SETTINGS_REPAIR, SETTINGS_OPTIMIZE,
    SETTINGS_SENSOR_CPU, SETTINGS_SENSOR_MEM, SETTINGS_SENSOR_DISK,
    SETTINGS_AUTO_RESTORE, SETTINGS_DELAY_DECREASE, SETTINGS_DELAY_INCREASE, SETTINGS_SCROLL,
    SETTINGS_QT_PATCH_ON, SETTINGS_QT_PATCH_OFF, SETTINGS_QT_RESTART,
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
    ConfirmedSwitch theater, megaphone, seat, va_block, sim_share, qt_patch;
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
    // Two-tap confirmation arms for disruptive actions.
    bool qt_restart_armed, service_armed;
    long long qt_restart_armed_until, service_armed_until;
    const char *notice;
    long long notice_until;
    // Live head-unit status: CPU / memory / disk usage and temperatures.
    bool sensors_ready;
    int cpu_pct, cpu_temp, cpu_cores;
    int mem_pct, mem_temp;
    int disk_pct, disk_temp;
    char mem_detail[32], disk_detail[32];
    unsigned long long sensor_total, sensor_idle;
    long long sensor_next;
    // One-tap optimization state and a transient toast notice.
    bool optimize_pending, optimize_done;
    long long optimize_request_ms, optimize_deadline;
    char optimize_summary[128], optimize_error[128];
    long long optimize_error_until;
    char toast[160];
    long long toast_until;
    // Cached scrollable body layer, rebuilt only when page state changes.
    cairo_surface_t *body_cache;
    int body_cache_w, body_cache_h, body_cache_bottom;
    double body_cache_scale;
} CarPlaySettings;

void settings_place(CarPlaySettings *s, bool native, int w, int h, int video_x, int video_y, int video_h);
bool settings_scroll(CarPlaySettings *s, int w, int h, int delta_pixels);
SettingsAction settings_hit(const CarPlaySettings *s, int w, int h, long x, long y);
void settings_activate(CarPlaySettings *s, SettingsAction action);
bool settings_refresh(CarPlaySettings *s);
void settings_clear_hotspot_info(CarPlaySettings *s);
// Override the X11 fallback with the on-disk restore preference when present.
void settings_restore_load(CarPlaySettings *s);
void settings_discard_cache(CarPlaySettings *s);
void settings_draw(cairo_t *c, CarPlaySettings *s, int w, int h);
// Split drawing pieces used by carplay-view to composite the scrollable body
// layer with XRender instead of re-rasterizing all rows on every drag frame.
void settings_page_metrics(int w, int h, double *scale, double *x, double *y, double *body);
int settings_body_clip_top(int w, int h);
int settings_page_width(void);
int settings_body_extent(const CarPlaySettings *s);
void settings_draw_backdrop(cairo_t *c, const CarPlaySettings *s, int w, int h);
void settings_draw_body_scaled(cairo_t *c, const CarPlaySettings *s, double scale);
void settings_draw_overlay(cairo_t *c, const CarPlaySettings *s, int w, int h);
