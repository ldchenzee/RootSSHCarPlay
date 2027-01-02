#define _GNU_SOURCE
#include "settings.h"
#include "nav_volume.h"
#include "seat_adjust.h"
#define CARPLAY_CONTROLS_CAIRO
#include "carplay_controls.h"
#include <dirent.h>
#include <errno.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <sys/socket.h>
#include <sys/statvfs.h>
#include <sys/un.h>
#include <time.h>
#include <unistd.h>

// Backend hooks. carplay-view runs as car; a datagram only asks the
// root-owned allplay-rootd (started by restart_media.sh) to perform the
// privileged settings changes. Sending is deliberately
// non-blocking and best-effort so a missing daemon cannot stall the viewer.
static bool ask_allplay_rootd(const char *what, const char *arg) {
    const char *path = getenv("ALLPLAY_ROOTD_SOCK");
    if (!path || !*path) path = "/run/allplay-rootd.sock";
    int fd = socket(AF_UNIX, SOCK_DGRAM | SOCK_CLOEXEC, 0);
    if (fd < 0) return false;
    struct sockaddr_un a;
    memset(&a, 0, sizeof a);
    a.sun_family = AF_UNIX;
    if (strlen(path) >= sizeof a.sun_path) {
        close(fd);
        return false;
    }
    strcpy(a.sun_path, path);
    char line[64];
    int n = snprintf(line, sizeof line, "%s %s\n", what, arg);
    bool sent = n > 0 && (size_t)n < sizeof line &&
                sendto(fd, line, (size_t)n, MSG_NOSIGNAL | MSG_DONTWAIT,
                       (struct sockaddr *)&a, sizeof a) == n;
    if (!sent && getenv("ALLPLAY_SETTINGS_DEBUG"))
        perror("allplay settings request");
    close(fd);
    return sent;
}

static long long now_ms(void) {
    struct timespec ts;
    clock_gettime(CLOCK_MONOTONIC, &ts);
    return (long long)ts.tv_sec * 1000 + ts.tv_nsec / 1000000;
}

static const char *nav_volume_path(void) {
    const char *path = getenv("ALLPLAY_NAV_VOLUME_FILE");
    return path && *path ? path : ALLPLAY_NAV_VOLUME_FILE;
}

static unsigned nav_volume_value(const CarPlaySettings *s) {
    return s->nav_volume_ready ? s->nav_volume : ALLPLAY_NAV_VOLUME_DEFAULT;
}

static void nav_volume_load(CarPlaySettings *s) {
    unsigned value = ALLPLAY_NAV_VOLUME_DEFAULT;
    FILE *f = fopen(nav_volume_path(), "r");
    if (f) {
        int parsed = -1;
        if (fscanf(f, "%d", &parsed) == 1 &&
            parsed >= ALLPLAY_NAV_VOLUME_MIN && parsed <= ALLPLAY_NAV_VOLUME_MAX)
            value = (unsigned)parsed;
        fclose(f);
    }
    s->nav_volume = value;
    s->nav_volume_ready = true;
}

static const char *restore_settings_path(void) {
    const char *path = getenv("ALLPLAY_RESTORE_FILE");
    return path && *path ? path : ALLPLAY_RESTORE_SETTINGS_FILE;
}

static void restore_settings_save(const CarPlaySettings *s);

void settings_restore_load(CarPlaySettings *s) {
    FILE *f = fopen(restore_settings_path(), "r");
    if (!f) {
        // Seed the persistent copy from the current X11 preference so an
        // existing install also survives a full display/car restart.
        if (s->restore_seconds >= ALLPLAY_RESTORE_MIN_SECONDS &&
            s->restore_seconds <= ALLPLAY_RESTORE_MAX_SECONDS)
            restore_settings_save(s);
        return;
    }
    unsigned enabled = 0, seconds = 0;
    char extra = 0;
    bool ok = fscanf(f, "%u %u %c", &enabled, &seconds, &extra) == 2 &&
              enabled <= 1 && seconds >= ALLPLAY_RESTORE_MIN_SECONDS &&
              seconds <= ALLPLAY_RESTORE_MAX_SECONDS;
    fclose(f);
    if (!ok) return;
    s->auto_restore = enabled != 0;
    s->restore_seconds = seconds;
}

static void restore_settings_save(const CarPlaySettings *s) {
    const char *path = restore_settings_path();
    char tmp[256];
    int n = snprintf(tmp, sizeof tmp, "%s.tmp.%ld", path, (long)getpid());
    if (n <= 0 || (size_t)n >= sizeof tmp) return;
    FILE *f = fopen(tmp, "w");
    if (!f) return;
    bool ok = fprintf(f, "%u %u\n", s->auto_restore ? 1u : 0u, s->restore_seconds) > 0;
    if (fclose(f) != 0) ok = false;
    if (!ok || rename(tmp, path) != 0) unlink(tmp);
}

static void nav_volume_save(unsigned value) {
    const char *path = nav_volume_path();
    char tmp[256];
    int n = snprintf(tmp, sizeof tmp, "%s.tmp.%ld", path, (long)getpid());
    if (n <= 0 || (size_t)n >= sizeof tmp) return;
    FILE *f = fopen(tmp, "w");
    if (!f) return;
    bool ok = fprintf(f, "%u\n", value) > 0;
    if (fclose(f) != 0) ok = false;
    if (!ok || rename(tmp, path) != 0) unlink(tmp);
}

static int seat_state_read(void) {
    const char *path = getenv("ALLPLAY_ROOTD_SEAT");
    if (!path || !*path) path = ALLPLAY_SEAT_STATE_FILE;
    FILE *f = fopen(path, "r");
    if (!f) return -1;
    int value = -1;
    char extra = 0;
    bool ok = fscanf(f, "%d %c", &value, &extra) == 1 && (value == 0 || value == 1);
    fclose(f);
    return ok ? value : -1;
}

static const char *service_state_path(void) {
    const char *path = getenv("ALLPLAY_ROOTD_SERVICE");
    return path && *path ? path : "/run/allplay-rootd.service";
}

static bool service_state_read(char *status, size_t capacity, long long *stamp) {
    FILE *f = fopen(service_state_path(), "r");
    if (!f) return false;
    char value[24] = "";
    long long ms = 0;
    int n = fscanf(f, "%23s %lld", value, &ms);
    fclose(f);
    if (n < 1 || !value[0]) return false;
    snprintf(status, capacity, "%s", value);
    if (stamp) *stamp = n >= 2 ? ms : 0;
    return true;
}

void settings_clear_hotspot_info(CarPlaySettings *s) {
    // A deadline denotes a live socket, including fd 0 in a detached view.
    if (s->hotspot_info.deadline) close(s->hotspot_info.fd);
    explicit_bzero(&s->hotspot_info, sizeof s->hotspot_info);
}

static int request_hotspot_info(void) {
    const char *path = getenv("ALLPLAY_ROOTD_SIM_INFO");
    if (!path || !*path) path = HOTSPOT_INFO_PATH;
    struct sockaddr_un addr = {.sun_family = AF_UNIX};
    if (*path != '/' || strlen(path) >= sizeof addr.sun_path) return -1;
    strcpy(addr.sun_path, path);
    int fd = socket(AF_UNIX, SOCK_SEQPACKET | SOCK_CLOEXEC | SOCK_NONBLOCK, 0);
    if (fd < 0) return -1;
    struct ucred peer;
    socklen_t size = sizeof peer;
    uid_t owner = !strcmp(path, HOTSPOT_INFO_PATH) ? 0 : geteuid();
    if (connect(fd, (struct sockaddr *)&addr, sizeof addr) ||
        getsockopt(fd, SOL_SOCKET, SO_PEERCRED, &peer, &size) ||
        size != sizeof peer || peer.uid != owner) {
        close(fd);
        return -1;
    }
    return fd;
}

static bool valid_hotspot_text(const char *text, size_t capacity) {
    // Reject invalid UTF-8, control characters and directional overrides.
    // Ignore edge spaces only for validation. Render the original verbatim.
    if (!memchr(text, 0, capacity)) return false;
    text += strspn(text, " ");
    size_t n = strlen(text);
    while (n && text[n-1] == ' ') --n;
    char clean[sizeof ((HotspotInfo *)0)->password];
    bool valid = device_copy_name(clean, sizeof clean, text) && strlen(clean) == n &&
                 !memcmp(clean, text, n);
    explicit_bzero(clean, sizeof clean);
    return valid;
}

// One private packet per request. Poll alongside the regular 250 ms state
// refresh so the settings page never waits for rootd or the radio service.
static bool refresh_hotspot_info(CarPlaySettings *s, long long now) {
    bool visible = s->hotspot_info.value.ssid[0] != 0;
    if (!s->open || s->search.phones.adapter[0] || s->confirm_id[0] || s->confirm_service ||
        s->sim_share.state <= 0 || s->sim_share.wait_until || !s->hotspot.on ||
        s->hotspot.pending || s->hotspot.unknown || s->hotspot.wait_until ||
        s->radios.wifi != WIFI_READY || !hotspot_valid(&s->network)) {
        settings_clear_hotspot_info(s);
        return visible;
    }
    if (!s->hotspot_info.deadline) {
        if (now < s->hotspot_info.next_request) return false;
        int fd = request_hotspot_info();
        if (fd >= 0) {
            s->hotspot_info.fd = fd;
            s->hotspot_info.deadline = now + 3000;
            return false;
        }
    } else if (now < s->hotspot_info.deadline) {
        HotspotInfo next;
        ssize_t n = recv(s->hotspot_info.fd, &next, sizeof next, MSG_TRUNC | MSG_DONTWAIT);
        if (n < 0 && (errno == EAGAIN || errno == EINTR)) return false;
        bool valid = n == sizeof next && valid_hotspot_text(next.ssid, sizeof next.ssid) &&
                     valid_hotspot_text(next.password, sizeof next.password);
        if (valid) {
            bool changed = memcmp(&s->hotspot_info.value, &next, sizeof next) != 0;
            settings_clear_hotspot_info(s);
            s->hotspot_info.value = next;
            s->hotspot_info.next_request = now + 5000;
            explicit_bzero(&next, sizeof next);
            return changed;
        }
        explicit_bzero(&next, sizeof next);
    }
    settings_clear_hotspot_info(s);
    s->hotspot_info.next_request = now + 3000;
    return visible;
}

static void toggle(SettingsSwitch *s, const char *name) {
    s->on = !s->on;
    if (!s->on) s->starting = false;
    // Keep the standalone viewer usable without a settings backend. For a
    // delivered request, allow rootd a short time to publish its pending bit.
    s->wait_until = ask_allplay_rootd(name, s->on ? "on" : "off") ? now_ms() + 1000 : 0;
}

static bool sync_switch(SettingsSwitch *s, int actual, unsigned mask, unsigned bit, long long now) {
    bool pending = mask & bit;
    // The other switch may still be occupying rootd's serial command loop.
    if (!pending && s->wait_until && actual != s->on && (mask || now < s->wait_until))
        return false;
    // On viewer restart there is no local request. Display the reported
    // value even if the service is in the middle of a transition.
    bool keep = pending && (s->wait_until || s->pending);
    bool on = (keep || actual < 0) ? s->on : actual != 0;
    // A viewer opened during startup shows the reported off position. Keep
    // the startup label across polls unless the user requests off.
    bool starting = bit == 1 && pending && actual == 0 && (!keep || s->on || s->starting);
    bool changed = s->wait_until || on != s->on || pending != s->pending || (actual < 0) != s->unknown ||
                   starting != s->starting;
    *s = (SettingsSwitch){.on = on, .pending = pending, .unknown = actual < 0, .starting = starting};
    return changed;
}

// Never show an optimistic change. In particular, a transition from waiting
// for the hotspot to active does not acknowledge a pending request to stop.
static bool sync_confirmed(ConfirmedSwitch *s, int state, long long now) {
    bool changed = s->state != state;
    if (changed && (s->state <= 0 || state <= 0)) {
        s->wait_until = 0;
        s->error = NULL;
    }
    s->state = state;
    if (s->wait_until && now >= s->wait_until) {
        s->wait_until = 0;
        s->error = "确认超时，请重试";
        changed = true;
    }
    return changed;
}

static int qt_patch_state_read(void);

static bool refresh_switches(CarPlaySettings *s, long long now) {
    // Each snapshot is atomically replaced in /run. Reopen it to follow
    // restarts and changes made outside the settings page.
    RootdState next = {.radios.hci = HCI_UNKNOWN};
    bool available = rootd_state_read(getenv("ALLPLAY_ROOTD_STATE"), &next);
    // The endpoint can change without a switch or readiness transition.
    Hotspot network = {0};
    if (next.radios.wifi == WIFI_READY) {
        const char *path = getenv("ALLPLAY_ROOTD_HOTSPOT");
        if (!hotspot_read(path && *path ? path : HOTSPOT_PATH, &network)) network = (Hotspot){0};
    }
    bool new_network = !hotspot_equal(&s->network, &network);
    if (new_network) settings_clear_hotspot_info(s);
    bool changed = s->radios.hci != next.radios.hci || s->radios.role != next.radios.role ||
                   s->radios.wifi != next.radios.wifi ||
                   s->radios.bt_adapter != next.radios.bt_adapter ||
                   s->mfi_missing != next.mfi_missing || new_network;
    s->mfi_missing = next.mfi_missing;
    s->radios = next.radios;
    s->network = network;
    if (sync_confirmed(&s->va_block, available ? next.va_block : -1, now)) changed = true;
    if (sync_confirmed(&s->sim_share, available ? next.sim_share : SIM_SHARE_UNAVAILABLE, now))
        changed = true;
    if (sync_confirmed(&s->theater, available ? next.theater : -1, now)) changed = true;
    if (sync_confirmed(&s->megaphone, available ? next.megaphone : -1, now)) changed = true;
    if (sync_confirmed(&s->seat, seat_state_read(), now)) changed = true;
    {
        int before = s->qt_patch.state;
        bool pending = s->qt_patch.wait_until != 0;
        if (sync_confirmed(&s->qt_patch, qt_patch_state_read(), now)) {
            changed = true;
            if (pending && before != s->qt_patch.state && s->qt_patch.state >= 0 &&
                !s->qt_patch.wait_until) {
                snprintf(s->toast, sizeof s->toast, "%s",
                         s->qt_patch.state > 0 ? "已开启「QtCar 防重启补丁」"
                                               : "已关闭「QtCar 防重启补丁」");
                s->toast_until = now + 2400;
            }
        }
    }
    if (available) {
        if (sync_switch(&s->bluetooth, next.bluetooth, next.pending, 1, now)) changed = true;
        if (sync_switch(&s->hotspot, next.hotspot, next.pending, 2, now)) changed = true;
    }
    if (refresh_hotspot_info(s, now)) changed = true;
    return changed;
}

enum {
    PAGE_W = 1180, MARGIN = 56, BACK_X = 80, BACK_Y = 50,
    HEADER_H = BACK_Y + 48,
    SWITCH_X = 1064,
    BT_SEG_W = 216, BT_SEG_H = 48, BT_SEG_X = SWITCH_X - 46 - 16 - BT_SEG_W,
    BT_SEG_PAD = 4, BT_SEG_GAP = 2, BT_SEG_BTN_W = 68, BT_SEG_BTN_H = 40,
    STATE_SHIFT = 296, STATE_TITLE_Y = 113,
    SENSOR_Y = 132, SENSOR_H = 136, SENSOR_GAP = 16,
    OPTIMIZE_Y = SENSOR_Y + SENSOR_H + 10, OPTIMIZE_H = 104,
    OPTIMIZE_BTN_X = 840, OPTIMIZE_BTN_W = 260, OPTIMIZE_BTN_H = 68,
    WIRE_TITLE_Y = 113 + STATE_SHIFT,
    WIRE_TOP = 132 + STATE_SHIFT, ROW_H = 83, FIRST_Y = WIRE_TOP + ROW_H/2,
    REPAIR_Y = 316 + STATE_SHIFT, REPAIR_H = 84,
    DEVICES_Y = 430 + STATE_SHIFT, LIST_Y = 452 + STATE_SHIFT, DEVICE_ROW_H = 76,
    ADVANCED_HEADER_H = 54, ADVANCED_ROW_H = 78,
    HOTSPOT_INFO_H = 64,
    DELAY_STEP = 56, DELAY_X = 992, DELAY_RADIUS = 25,
    NAV_STEP = 64, NAV_X = 1000,
    BOTTOM_PAD = 16, PAGE_H = 1020,
    SEARCH_W = 144, SEARCH_X = PAGE_W - MARGIN - SEARCH_W/2,
    NEXT_X = SEARCH_X - SEARCH_W/2 - 64, PREVIOUS_X = NEXT_X - 176,
    CONNECT_X = 876, FORGET_X = 1016, KEEP_X = 420, CONFIRM_X = 760,
    CONFIRM_Y = PAGE_H/2 + 100,
    SERVICE_BTN_X = 1030, SERVICE_BTN_W = 136, SERVICE_BTN_H = 50,
    QT_RESTART_W = 188, QT_RESTART_H = 54,
    QT_RESTART_X = SWITCH_X - 46 - 10 - QT_RESTART_W,
    SERVICE_CARD_X = 300, SERVICE_CARD_Y = 300, SERVICE_CARD_W = 580, SERVICE_CARD_H = 400,
    SERVICE_CANCEL_X = 592, SERVICE_CONFIRM_X = 770, SERVICE_BTN_Y = 642,
    SERVICE_CANCEL_W = 160, SERVICE_CONFIRM_W = 170,
    GEAR_SIZE = 88, GEAR_MARGIN = 24, RAIL_W = 80, RAIL_STEP = 88,
    STRIP_H = 80, STRIP_STEP = 172
};
static const double tau = 6.283185307179586;
enum { CONFIRM_ARM_MS = 5000 };
static const char QT_RESTART_ARM_PROMPT[] = "再点一次「重启 QtCar」确认重启";
static const char SERVICE_ARM_PROMPT[] = "再点一次「进入」确认进入维修模式（请挂 P 挡）";

static double page_scale(int w, int h) {
    double scale = w < PAGE_W ? (double)w / PAGE_W : 1;
    return h < PAGE_H * scale ? (double)h / PAGE_H : scale;
}

static bool searching(const CarPlaySettings *s) {
    return s->search.phones.adapter[0] != 0;
}

static const PairedDevices *visible_devices(const CarPlaySettings *s) {
    return searching(s) ? &s->search.phones : &s->devices;
}

static size_t pages(const CarPlaySettings *s) {
    return (visible_devices(s)->count + SETTINGS_ROWS - 1) / SETTINGS_ROWS;
}

static int device_rows(const CarPlaySettings *s) {
    size_t count = visible_devices(s)->count;
    size_t first = s->page * SETTINGS_ROWS;
    // Leave room for the illustration and instructions in an empty list.
    if (count <= first || count - first >= SETTINGS_ROWS) return SETTINGS_ROWS;
    return (int)(count - first);
}

static int advanced_top(const CarPlaySettings *s) {
    return LIST_Y + device_rows(s) * DEVICE_ROW_H + ADVANCED_HEADER_H;
}

static int hotspot_info_height(const CarPlaySettings *s) {
    return s->hotspot_info.value.ssid[0] ? HOTSPOT_INFO_H : 0;
}

static int advanced_height(const CarPlaySettings *s) {
    return ADVANCED_ROW_H * (s->native ? 10 : 2) + hotspot_info_height(s);
}

// The original settings page defines the initial scale and top inset.
// New rows extend below it without shrinking controls on a short display.
static int scroll_limit(const CarPlaySettings *s, int w, int h) {
    if (!s->open || searching(s)) return 0;
    double scale = page_scale(w, h);
    int bottom = advanced_top(s) + advanced_height(s) + BOTTOM_PAD;
    double overflow = (h - PAGE_H * scale) / 2 + bottom * scale - h;
    return overflow > 0 ? (int)(overflow + .5) : 0;
}

static int body_bottom(const CarPlaySettings *s) {
    if (searching(s)) return PAGE_H;
    int bottom = advanced_top(s) + advanced_height(s) + BOTTOM_PAD;
    return bottom > PAGE_H ? bottom : PAGE_H;
}

static bool cancel_confirm_arms(CarPlaySettings *s) {
    bool had = s->qt_restart_armed || s->service_armed;
    s->qt_restart_armed = false;
    s->qt_restart_armed_until = 0;
    s->service_armed = false;
    s->service_armed_until = 0;
    if (had && (!strcmp(s->toast, QT_RESTART_ARM_PROMPT) ||
                !strcmp(s->toast, SERVICE_ARM_PROMPT))) {
        s->toast[0] = 0;
        s->toast_until = 0;
    }
    return had;
}

bool settings_scroll(CarPlaySettings *s, int w, int h, int delta_pixels) {
    if ((s->confirm_id[0] || s->confirm_service) && delta_pixels) return false;
    bool changed = delta_pixels && cancel_confirm_arms(s);
    int limit = scroll_limit(s, w, h);
    long long target = (long long)s->scroll_y + delta_pixels;
    int offset = target < 0 ? 0 : target > limit ? limit : (int)target;
    if (offset == s->scroll_y) return changed;
    s->scroll_y = offset;
    return true;
}

static bool bt_adapter_available(const CarPlaySettings *s) {
    // Allow changing the preferred controller while rootd is still trying to
    // bring Bluetooth up (including when the forced seat is not present), so
    // a missing seat never locks the selector. Stay read-only while switching
    // off or while the daemon state is unknown.
    return !s->bluetooth.unknown &&
           ((s->bluetooth.on && !s->bluetooth.pending) || s->bluetooth.starting);
}

static bool bt_adapter_matches_pref(const RootdRadios *r) {
    return r->bt_adapter == ADAPTER_SEAT_AUTO ||
           (r->role != ADAPTER_UNKNOWN && r->role == allplay_seat_role(r->bt_adapter));
}

static bool can_discover(const CarPlaySettings *s) {
    if (!bt_adapter_available(s) || s->radios.hci < 0 ||
        s->radios.role == ADAPTER_UNKNOWN || !bt_adapter_matches_pref(&s->radios) ||
        !s->devices_available) return false;
    // CarPlay reconnect readiness also depends on Wi-Fi. Discovery needs
    // only the idle Bluetooth controller selected by the adapter preference.
    for (size_t i = 0; i < s->devices.count; ++i)
        if (s->devices.items[i].flags & (DEVICE_ACTIVE | DEVICE_CONNECTING | DEVICE_REMOVING))
            return false;
    return true;
}

static bool can_pair(const CarPlaySettings *s, const PairedDevice *d) {
    if (!s->search.phones.ready || s->search.requested[0] || d->flags) return false;
    for (size_t i = 0; i < s->devices.count; ++i)
        if (!strcmp(d->id, s->devices.items[i].id)) return false;
    return true;
}

static bool can_connect(const CarPlaySettings *s, const PairedDevice *d) {
    return s->bluetooth.on && !s->bluetooth.pending && !s->bluetooth.unknown &&
           s->hotspot.on && !s->hotspot.pending && !s->hotspot.unknown &&
           s->devices.ready && (d->flags & DEVICE_IAP) &&
           !(d->flags & (DEVICE_ACTIVE | DEVICE_BLOCKED | DEVICE_CONNECTING | DEVICE_REMOVING));
}

static bool can_forget(const PairedDevice *d) {
    return !(d->flags & (DEVICE_ACTIVE | DEVICE_REMOVING));
}

// A confirmation belongs to a Bluetooth identity, never a display name or row.
static const PairedDevice *confirmation(const CarPlaySettings *s) {
    if (!s->confirm_id[0]) return NULL;
    for (size_t i = 0; i < s->devices.count; ++i) {
        const PairedDevice *d = &s->devices.items[i];
        if (!strcmp(d->id, s->confirm_id) && can_forget(d)) return d;
    }
    return NULL;
}

static bool same_devices(const PairedDevices *a, const PairedDevices *b) {
    if (a->ready != b->ready || a->count != b->count || strcmp(a->adapter, b->adapter)) return false;
    for (size_t i = 0; i < a->count; ++i) {
        const PairedDevice *x = &a->items[i], *y = &b->items[i];
        if (x->flags != y->flags || strcmp(x->id, y->id) || strcmp(x->name, y->name))
            return false;
    }
    return true;
}

static void end_search(CarPlaySettings *s, bool cancel) {
    if (!searching(s)) return;
    if (cancel) ask_allplay_rootd("cancel", s->search.phones.adapter);
    s->page = s->search.previous_page;
    memset(&s->search, 0, sizeof s->search);
    s->notice = NULL;
    if (s->page >= pages(s)) s->page = pages(s) ? pages(s) - 1 : 0;
}

static bool refresh_search(CarPlaySettings *s, long long now) {
    if (!searching(s)) return false;
    PairedDevices *phones = &s->search.phones;
    if (!can_discover(s) || s->search.hci != s->radios.hci ||
        strcmp(phones->adapter, s->devices.adapter)) {
        end_search(s, true);
        return true;
    }
    const char *path = getenv("ALLPLAY_ROOTD_PAIRING");
    PairedDevices next;
    if (!devices_read(path && *path ? path : PAIRING_PATH, &next) ||
        strcmp(next.adapter, phones->adapter)) {
        // The first publication may lag the request. Once seen, withdrawal
        // ends this search, including success and timeout.
        if (now < s->search.wait_until) return false;
        bool starting = s->search.wait_until != 0;
        end_search(s, starting);
        if (starting) {
            s->notice = "未能开始搜索，请重试";
            s->notice_until = now + 3500;
        }
        return true;
    }
    if (!s->search.wait_until && same_devices(phones, &next)) return false;
    s->search.wait_until = 0;
    *phones = next;
    return true;
}

static bool refresh_repair(CarPlaySettings *s, long long now) {
    bool changed = false;
    if (s->repair_notice && now >= s->repair_notice_until) {
        s->repair_notice = NULL;
        changed = true;
    }
    if (s->repair_step == 1) {
        bool stopped = !s->bluetooth.pending && !s->hotspot.pending &&
                       !s->bluetooth.on && !s->hotspot.on;
        if ((stopped && now >= s->repair_next) || now >= s->repair_next + 4000) {
            bool sent = ask_allplay_rootd("bluetooth", "on");
            sent = ask_allplay_rootd("hotspot", "on") && sent;
            if (!sent) {
                s->repair_step = 0;
                s->repair_notice = "请求发送失败，请重试";
                s->repair_notice_until = now + 3500;
            } else {
                s->repair_step = 2;
                s->repair_next = now + 75000;
            }
            changed = true;
        }
    } else if (s->repair_step == 2) {
        bool ready = !s->bluetooth.pending && !s->hotspot.pending &&
                     s->bluetooth.on && s->hotspot.on;
        if (ready || now >= s->repair_next) {
            s->repair_step = 0;
            s->repair_notice = ready ? "蓝牙和热点已重新连接" : "已重置连接，请稍候观察连接";
            s->repair_notice_until = now + 4000;
            changed = true;
        }
    }
    return changed;
}

static bool refresh_service_mode(CarPlaySettings *s, long long now) {
    bool changed = false;
    if (s->service_pending) {
        char status[24] = "";
        long long stamp = 0;
        if (service_state_read(status, sizeof status, &stamp) &&
            stamp >= s->service_request_ms) {
            if (!strcmp(status, "entered")) {
                s->service_pending = false;
                s->service_notice = "已进入维修模式";
                s->service_notice_until = now + 4000;
                changed = true;
            } else if (!strcmp(status, "not-parked")) {
                s->service_pending = false;
                s->service_notice = "请先挂 P 挡并驻车";
                s->service_notice_until = now + 5000;
                changed = true;
            } else if (!strcmp(status, "failed") || !strcmp(status, "unavailable")) {
                s->service_pending = false;
                s->service_notice = "进入失败，请重试";
                s->service_notice_until = now + 5000;
                changed = true;
            }
        }
        if (s->service_pending && now >= s->service_deadline) {
            s->service_pending = false;
            s->service_notice = "请求超时，请重试";
            s->service_notice_until = now + 4000;
            changed = true;
        }
    }
    if (!s->service_pending && s->service_notice && now >= s->service_notice_until) {
        s->service_notice = NULL;
        changed = true;
    }
    return changed;
}


static bool read_text_file(const char *path, char *buf, size_t cap) {
    FILE *f = fopen(path, "r");
    if (!f) return false;
    size_t n = fread(buf, 1, cap - 1, f);
    fclose(f);
    buf[n] = 0;
    return n > 0;
}

static void trim_text(char *s) {
    char *p = s;
    while (*p == ' ' || *p == '\t' || *p == '\r' || *p == '\n') ++p;
    if (p != s) memmove(s, p, strlen(p) + 1);
    size_t n = strlen(s);
    while (n && (s[n-1] == ' ' || s[n-1] == '\t' || s[n-1] == '\r' || s[n-1] == '\n')) s[--n] = 0;
}

// Read temp1_input from the hwmon device whose name matches want.
static int hwmon_temp(const char *want) {
    DIR *dir = opendir("/sys/class/hwmon");
    if (!dir) return -1;
    int result = -1;
    struct dirent *ent;
    while ((ent = readdir(dir)) != NULL) {
        if (strncmp(ent->d_name, "hwmon", 5)) continue;
        char path[512], name[64];
        snprintf(path, sizeof path, "/sys/class/hwmon/%s/name", ent->d_name);
        if (!read_text_file(path, name, sizeof name)) continue;
        trim_text(name);
        if (strcmp(name, want)) continue;
        snprintf(path, sizeof path, "/sys/class/hwmon/%s/temp1_input", ent->d_name);
        if (!read_text_file(path, name, sizeof name)) continue;
        long long raw = strtoll(name, NULL, 10);
        if (raw > -1000 && raw < 200000) result = (int)((raw + 500) / 1000);
        break;
    }
    closedir(dir);
    return result;
}

static bool cpu_stat_read(unsigned long long *total, unsigned long long *idle) {
    FILE *f = fopen("/proc/stat", "r");
    if (!f) return false;
    char line[256];
    bool ok = fgets(line, sizeof line, f) != NULL;
    if (f) fclose(f);
    if (!ok) return false;
    unsigned long long v[8] = {0};
    int n = sscanf(line, "cpu %llu %llu %llu %llu %llu %llu %llu %llu",
                   &v[0], &v[1], &v[2], &v[3], &v[4], &v[5], &v[6], &v[7]);
    if (n < 4) return false;
    unsigned long long sum = 0;
    for (int i = 0; i < n; ++i) sum += v[i];
    *total = sum;
    *idle = v[3] + (n > 4 ? v[4] : 0);
    return true;
}

static int cpu_load_pct(int cores) {
    FILE *f = fopen("/proc/loadavg", "r");
    double load = 0;
    if (!f) return 0;
    if (fscanf(f, "%lf", &load) != 1) load = 0;
    fclose(f);
    if (cores <= 0) cores = 1;
    int pct = (int)(load * 100.0 / cores + .5);
    return pct < 0 ? 0 : pct > 100 ? 100 : pct;
}

static bool mem_status(int *pct_out, char *detail, size_t cap) {
    FILE *f = fopen("/proc/meminfo", "r");
    if (!f) return false;
    unsigned long long total = 0, avail = 0, free_kb = 0, buffers = 0, cached = 0;
    char line[256];
    while (fgets(line, sizeof line, f)) {
        unsigned long long value = 0;
        if (sscanf(line, "MemTotal: %llu kB", &value) == 1) total = value;
        else if (sscanf(line, "MemAvailable: %llu kB", &value) == 1) avail = value;
        else if (sscanf(line, "MemFree: %llu kB", &value) == 1) free_kb = value;
        else if (sscanf(line, "Buffers: %llu kB", &value) == 1) buffers = value;
        else if (sscanf(line, "Cached: %llu kB", &value) == 1) cached = value;
    }
    fclose(f);
    if (!total) return false;
    if (!avail) avail = free_kb + buffers + cached;
    unsigned long long used = total > avail ? total - avail : 0;
    if (pct_out) *pct_out = (int)((used * 100 + total / 2) / total);
    if (detail && cap)
        snprintf(detail, cap, "%.1f / %.1fG", used / 1024.0 / 1000.0, total / 1024.0 / 1000.0);
    return true;
}

static bool disk_status(int *pct_out, char *detail, size_t cap) {
    static const char *const paths[] = {"/opt/games/usr", "/home", "/"};
    struct statvfs st;
    const char *path = NULL;
    for (size_t i = 0; i < sizeof paths / sizeof paths[0]; ++i) {
        if (statvfs(paths[i], &st) == 0 && st.f_blocks) { path = paths[i]; break; }
    }
    if (!path) return false;
    unsigned long long frs = st.f_frsize ? st.f_frsize : 4096;
    unsigned long long total = (unsigned long long)st.f_blocks * frs;
    unsigned long long free_bytes = (unsigned long long)st.f_bfree * frs;
    unsigned long long avail = (unsigned long long)st.f_bavail * frs;
    unsigned long long used = total > free_bytes ? total - free_bytes : 0;
    unsigned long long denom = used + avail;
    if (pct_out) *pct_out = denom ? (int)((used * 100 + denom / 2) / denom) : 0;
    if (detail && cap)
        snprintf(detail, cap, "%.1f / %.0fG", used / 1073741824.0, total / 1073741824.0);
    return true;
}

static double sensor_card_width(void) {
    return (PAGE_W - 2*MARGIN - 2*SENSOR_GAP) / 3.0;
}

static double sensor_card_left(int index) {
    return MARGIN + index * (sensor_card_width() + SENSOR_GAP);
}

static void sensor_temp_text(int temp, char *out, size_t cap) {
    if (temp < 0) snprintf(out, cap, "--°C");
    else snprintf(out, cap, "%d°C", temp);
}

static bool sensor_sample(CarPlaySettings *s, long long now) {
    const bool first = !s->sensors_ready;
    const int old_cpu = first ? -999 : s->cpu_pct;
    const int old_ct = first ? -999 : s->cpu_temp;
    const int old_mt = first ? -999 : s->mem_temp;
    const int old_dt = first ? -999 : s->disk_temp;
    const int old_mp = first ? -999 : s->mem_pct;
    const int old_dp = first ? -999 : s->disk_pct;
    const int old_cores = first ? -999 : s->cpu_cores;
    char old_mem[32] = "", old_disk[32] = "";
    if (!first) {
        snprintf(old_mem, sizeof old_mem, "%s", s->mem_detail);
        snprintf(old_disk, sizeof old_disk, "%s", s->disk_detail);
    }

    int cores = (int)sysconf(_SC_NPROCESSORS_ONLN);
    if (cores <= 0) cores = 1;
    unsigned long long total = 0, idle = 0;
    bool stat_ok = cpu_stat_read(&total, &idle);
    int cpu_pct = first ? cpu_load_pct(cores) : s->cpu_pct;
    if (!first && stat_ok && s->sensor_total && total > s->sensor_total) {
        unsigned long long dt = total - s->sensor_total;
        unsigned long long di = idle >= s->sensor_idle ? idle - s->sensor_idle : 0;
        if (dt) cpu_pct = (int)(((dt > di ? dt - di : 0) * 100 + dt / 2) / dt);
        if (cpu_pct < 0) cpu_pct = 0;
        if (cpu_pct > 100) cpu_pct = 100;
    }
    if (stat_ok) {
        s->sensor_total = total;
        s->sensor_idle = idle;
    }

    int cpu_temp = first ? -1 : s->cpu_temp;
    int mem_temp = first ? -1 : s->mem_temp;
    int disk_temp = first ? -1 : s->disk_temp;
    int t = hwmon_temp("k10temp");
    if (t >= 0) cpu_temp = t;
    t = hwmon_temp("lm75");
    if (t < 0) t = hwmon_temp("tmp75b");
    if (t >= 0) mem_temp = t;
    t = hwmon_temp("nvme");
    if (t >= 0) disk_temp = t;

    int mem_pct = first ? 0 : s->mem_pct;
    int disk_pct = first ? 0 : s->disk_pct;
    char mem_detail[32] = "", disk_detail[32] = "";
    mem_status(&mem_pct, mem_detail, sizeof mem_detail);
    disk_status(&disk_pct, disk_detail, sizeof disk_detail);

    bool changed = first || cpu_pct != old_cpu || cpu_temp != old_ct || mem_temp != old_mt ||
                   disk_temp != old_dt || mem_pct != old_mp || disk_pct != old_dp ||
                   cores != old_cores || strcmp(mem_detail, old_mem) || strcmp(disk_detail, old_disk);
    s->sensors_ready = true;
    s->cpu_pct = cpu_pct;
    s->cpu_temp = cpu_temp;
    s->cpu_cores = cores;
    s->mem_pct = mem_pct;
    s->mem_temp = mem_temp;
    s->disk_pct = disk_pct;
    s->disk_temp = disk_temp;
    snprintf(s->mem_detail, sizeof s->mem_detail, "%s", mem_detail);
    snprintf(s->disk_detail, sizeof s->disk_detail, "%s", disk_detail);
    s->sensor_next = now + 2000;
    return changed;
}

static const char *optimize_state_path(void) {
    const char *path = getenv("ALLPLAY_ROOTD_OPTIMIZE");
    return path && *path ? path : "/run/allplay-rootd.optimize";
}

static bool optimize_state_read(char *status, size_t capacity, long long *stamp,
                                int *procs, int *mem_mb, int *garbage_kb) {
    FILE *f = fopen(optimize_state_path(), "r");
    if (!f) return false;
    char value[24] = "";
    long long ms = 0;
    int p = 0, m = 0, g = 0;
    int n = fscanf(f, "%23s %lld %d %d %d", value, &ms, &p, &m, &g);
    fclose(f);
    if (n < 2 || !value[0]) return false;
    snprintf(status, capacity, "%s", value);
    if (stamp) *stamp = ms;
    if (procs) *procs = p;
    if (mem_mb) *mem_mb = m;
    if (garbage_kb) *garbage_kb = g;
    return true;
}

static const char *qt_patch_state_path(void) {
    const char *path = getenv("ALLPLAY_ROOTD_QT_PATCH");
    return path && *path ? path : "/run/allplay-rootd.qtpatch";
}

static int qt_patch_state_read(void) {
    FILE *f = fopen(qt_patch_state_path(), "re");
    if (!f) return -1;
    char tag[8] = "";
    int value = -1;
    int n = fscanf(f, "%7s %d", tag, &value);
    fclose(f);
    if (n != 2 || strcmp(tag, "v1") || (value != 0 && value != 1)) return -1;
    return value;
}

static bool refresh_optimize(CarPlaySettings *s, long long now) {
    bool changed = false;
    if (s->optimize_error[0] && now >= s->optimize_error_until) {
        s->optimize_error[0] = 0;
        changed = true;
    }
    if (s->optimize_pending) {
        char status[24] = "";
        long long stamp = 0;
        int procs = 0, mem_mb = 0, garbage_kb = 0;
        bool done = optimize_state_read(status, sizeof status, &stamp, &procs, &mem_mb, &garbage_kb) &&
                    stamp >= s->optimize_request_ms;
        if (done && !strcmp(status, "done")) {
            s->optimize_pending = false;
            s->optimize_done = true;
            s->optimize_error[0] = 0;
            double mb = garbage_kb / 1024.0;
            if (procs > 0 && garbage_kb > 0)
                snprintf(s->optimize_summary, sizeof s->optimize_summary,
                         "上次已清理 %d 个进程 · 释放 %dMB · %.1fMB 缓存", procs, mem_mb, mb);
            else if (procs > 0)
                snprintf(s->optimize_summary, sizeof s->optimize_summary,
                         "上次已清理 %d 个进程 · 释放 %dMB", procs, mem_mb);
            else if (garbage_kb > 0)
                snprintf(s->optimize_summary, sizeof s->optimize_summary,
                         "上次已清理 %.1fMB 日志缓存", mb);
            else
                snprintf(s->optimize_summary, sizeof s->optimize_summary,
                         "当前已很干净，暂无可清理的无用进程和缓存");
            if (procs > 0 || garbage_kb > 0)
                snprintf(s->toast, sizeof s->toast, "优化完成：清理 %d 个进程 · %.1fMB 日志缓存",
                         procs, mb);
            else
                snprintf(s->toast, sizeof s->toast, "优化完成：当前已很干净");
            s->toast_until = now + 2800;
            changed = true;
        } else if (done && !strcmp(status, "failed")) {
            s->optimize_pending = false;
            snprintf(s->optimize_error, sizeof s->optimize_error, "优化失败，请重试");
            s->optimize_error_until = now + 3500;
            snprintf(s->toast, sizeof s->toast, "优化失败，请重试");
            s->toast_until = now + 3500;
            changed = true;
        } else if (s->optimize_pending && now >= s->optimize_deadline) {
            s->optimize_pending = false;
            snprintf(s->optimize_error, sizeof s->optimize_error, "请求超时，请重试");
            s->optimize_error_until = now + 3500;
            snprintf(s->toast, sizeof s->toast, "优化请求超时，请重试");
            s->toast_until = now + 3500;
            changed = true;
        }
        if (s->optimize_pending) changed = true; // keep the spinner moving
    }
    if (s->toast[0] && now >= s->toast_until) {
        s->toast[0] = 0;
        changed = true;
    }
    return changed;
}

static bool refresh_confirm_arms(CarPlaySettings *s, long long now) {
    bool changed = false;
    if (s->qt_restart_armed && now >= s->qt_restart_armed_until) {
        s->qt_restart_armed = false;
        s->qt_restart_armed_until = 0;
        if (!strcmp(s->toast, QT_RESTART_ARM_PROMPT)) {
            s->toast[0] = 0;
            s->toast_until = 0;
        }
        changed = true;
    }
    if (s->service_armed && now >= s->service_armed_until) {
        s->service_armed = false;
        s->service_armed_until = 0;
        if (!strcmp(s->toast, SERVICE_ARM_PROMPT)) {
            s->toast[0] = 0;
            s->toast_until = 0;
        }
        changed = true;
    }
    return changed;
}

bool settings_refresh(CarPlaySettings *s) {
    long long now = now_ms();
    if (now < s->next_refresh) return false;
    s->next_refresh = now + 250;
    bool changed = refresh_switches(s, now);
    if (refresh_repair(s, now)) changed = true;
    if (refresh_service_mode(s, now)) changed = true;
    if (refresh_confirm_arms(s, now)) changed = true;
    if (refresh_optimize(s, now)) changed = true;
    if (!s->sensors_ready || now >= s->sensor_next) {
        if (sensor_sample(s, now)) changed = true;
    }
    const char *path = getenv("ALLPLAY_ROOTD_DEVICES");
    PairedDevices next = {0};
    bool available = devices_read(path && *path ? path : DEVICES_PATH, &next);
    if (!available) next = (PairedDevices){0};
    if (available != s->devices_available || !same_devices(&s->devices, &next)) {
        // The same phone may have independent bonds on two controllers.
        if (strcmp(s->devices.adapter, next.adapter)) s->confirm_id[0] = 0;
        s->devices_available = available;
        s->devices = next;
        if (!confirmation(s)) s->confirm_id[0] = 0;
        s->notice = NULL;
        changed = true;
    }
    if (refresh_search(s, now)) changed = true;
    if (s->page >= pages(s)) s->page = pages(s) ? pages(s) - 1 : 0;
    if (s->notice && now >= s->notice_until) {
        s->notice = NULL;
        changed = true;
    }
    return changed;
}

static bool phone_request(const CarPlaySettings *s, const PairedDevice *d, const char *command) {
    char target[sizeof s->devices.adapter + sizeof d->id];
    snprintf(target, sizeof target, "%s %s", s->devices.adapter, d->id);
    return ask_allplay_rootd(command, target);
}

static void device_request(CarPlaySettings *s, const PairedDevice *d, bool forget) {
    bool sent = phone_request(s, d, forget ? "forget" : "connect");
    s->notice = !sent ? "请求发送失败，请稍后重试" :
                forget ? "已发送取消配对请求" : "已发送连接请求";
    s->notice_until = now_ms() + 3500;
}

// Placement, painting and touch use the same local coordinates. The native
// phone image stays intact even when the controls sit on the left dock.
void settings_place(CarPlaySettings *s, bool native, int w, int h,
                    int video_x, int video_y, int video_h) {
    // Layout restoration and video timing are only available in native QtCar.
    s->native = native;
    if (!s->nav_volume_ready) nav_volume_load(s);
    // Resizing and list changes can both shorten the visible page.
    settings_scroll(s, w, h, 0);
    if (!native) {
        s->bar = (SettingsBar){w - GEAR_MARGIN - GEAR_SIZE, h - GEAR_MARGIN - GEAR_SIZE,
                               GEAR_SIZE, GEAR_SIZE, SETTINGS_CORNER};
        return;
    }
    const int count = (s->layout_flags & ALLPLAY_CONTROLS) ? 2 : 1;
    int below = h - video_y - video_h;
    if (below >= STRIP_H + 16) {
        // The 1180x1020 right window has 178 spare rows below a 16:9 image.
        s->bar = (SettingsBar){(w - count * STRIP_STEP) / 2, h - (below + STRIP_H) / 2,
                               count * STRIP_STEP, STRIP_H, SETTINGS_BELOW};
    } else {
        // At 1920x1080 the gap between the last recent app and Home is
        // y=694..1005 on the left dock. Prefer a side margin when available.
        int cx = video_x >= RAIL_W + 16 ? video_x / 2 : video_x + (58 * video_h + 540) / 1080;
        int cy = video_y + (840 * video_h + 540) / 1080;
        int x = cx - RAIL_W / 2, y = cy - count * RAIL_STEP / 2;
        s->bar = (SettingsBar){x < 0 ? 0 : x, y < 0 ? 0 : y,
                               RAIL_W, count * RAIL_STEP, SETTINGS_RAIL};
    }
}

static SettingsAction width_action(unsigned flags) {
    if (flags & ALLPLAY_WIDE) return SETTINGS_SHRINK;
    return flags & ALLPLAY_CAN_EXPAND ? SETTINGS_EXPAND : SETTINGS_DISABLED;
}

static SettingsAction confirmed_action(const CarPlaySettings *s, bool sim) {
    const ConfirmedSwitch *control = sim ? &s->sim_share : &s->va_block;
    if (control->state < 0 || control->wait_until) return SETTINGS_DISABLED;
    // A change between press and release invalidates the original gesture.
    if (sim) return control->state ? SETTINGS_SIM_SHARE_OFF : SETTINGS_SIM_SHARE_ON;
    return control->state ? SETTINGS_VA_BLOCK_OFF : SETTINGS_VA_BLOCK_ON;
}

static SettingsAction theater_action(const CarPlaySettings *s) {
    const ConfirmedSwitch *control = &s->theater;
    if (control->state < 0 || control->wait_until) return SETTINGS_DISABLED;
    return control->state ? SETTINGS_THEATER_OFF : SETTINGS_THEATER_ON;
}

static SettingsAction megaphone_action(const CarPlaySettings *s) {
    const ConfirmedSwitch *control = &s->megaphone;
    if (control->state < 0 || control->wait_until) return SETTINGS_DISABLED;
    return control->state ? SETTINGS_MEGAPHONE_OFF : SETTINGS_MEGAPHONE_ON;
}

static SettingsAction seat_action(const CarPlaySettings *s) {
    const ConfirmedSwitch *control = &s->seat;
    if (control->state < 0 || control->wait_until) return SETTINGS_DISABLED;
    return control->state ? SETTINGS_SEAT_OFF : SETTINGS_SEAT_ON;
}

static SettingsAction qt_patch_action(const CarPlaySettings *s) {
    const ConfirmedSwitch *control = &s->qt_patch;
    if (control->state < 0 || control->wait_until) return SETTINGS_DISABLED;
    return control->state ? SETTINGS_QT_PATCH_OFF : SETTINGS_QT_PATCH_ON;
}

static SettingsAction advanced_action(const CarPlaySettings *s, double x, double y) {
    if (!s->native) {
        if (y < ADVANCED_ROW_H) return confirmed_action(s, false);
        if (y < 2 * ADVANCED_ROW_H) return confirmed_action(s, true);
        return SETTINGS_DISABLED;
    }
    if (y < ADVANCED_ROW_H) {
        const unsigned volume = nav_volume_value(s);
        x -= NAV_X;
        if (x >= -3*NAV_STEP/2 && x < -NAV_STEP/2 && volume > ALLPLAY_NAV_VOLUME_MIN)
            return SETTINGS_NAV_VOLUME_DECREASE;
        if (x >= NAV_STEP/2 && x < 3*NAV_STEP/2 && volume < ALLPLAY_NAV_VOLUME_MAX)
            return SETTINGS_NAV_VOLUME_INCREASE;
        return SETTINGS_DISABLED;
    }
    if (y < 2 * ADVANCED_ROW_H) return theater_action(s);
    if (y < 3 * ADVANCED_ROW_H) return megaphone_action(s);
    if (y < 4 * ADVANCED_ROW_H) return seat_action(s);
    if (y < 5 * ADVANCED_ROW_H) return confirmed_action(s, false);
    if (y < 6 * ADVANCED_ROW_H) return confirmed_action(s, true);
    y -= hotspot_info_height(s);
    if (y < 6 * ADVANCED_ROW_H) return SETTINGS_DISABLED;
    if (y < 7 * ADVANCED_ROW_H) return SETTINGS_AUTO_RESTORE;
    if (y < 8 * ADVANCED_ROW_H) {
        x -= DELAY_X;
        if (x >= -3*DELAY_STEP/2 && x < -DELAY_STEP/2 &&
            s->restore_seconds > ALLPLAY_RESTORE_MIN_SECONDS)
            return SETTINGS_DELAY_DECREASE;
        if (x >= DELAY_STEP/2 && x < 3*DELAY_STEP/2 &&
            s->restore_seconds < ALLPLAY_RESTORE_MAX_SECONDS)
            return SETTINGS_DELAY_INCREASE;
        return SETTINGS_DISABLED;
    }
    if (y < 9 * ADVANCED_ROW_H) {
        const double cy = 8.5 * ADVANCED_ROW_H;
        if (x >= QT_RESTART_X - 4 && x < QT_RESTART_X + QT_RESTART_W + 4 &&
            y >= cy - QT_RESTART_H / 2.0 - 6 && y < cy + QT_RESTART_H / 2.0 + 6)
            return SETTINGS_QT_RESTART;
        return qt_patch_action(s);
    }
    if (y < 10 * ADVANCED_ROW_H) {
        if (s->confirm_service || s->service_pending) return SETTINGS_DISABLED;
        return SETTINGS_SERVICE_MODE;
    }
    return SETTINGS_DISABLED;
}

SettingsAction settings_hit(const CarPlaySettings *s, int w, int h, long x, long y) {
    if (!s->open) {
        const SettingsBar *bar = &s->bar;
        x -= bar->x;
        y -= bar->y;
        if (x < 0 || y < 0 || x >= bar->w || y >= bar->h) return SETTINGS_NONE;
        if (bar->position == SETTINGS_CORNER) {
            const int r = GEAR_SIZE / 2;
            return (x-r)*(x-r) + (y-r)*(y-r) <= r*r ? SETTINGS_OPEN : SETTINGS_NONE;
        }
        if (!(s->layout_flags & ALLPLAY_CONTROLS)) return SETTINGS_OPEN;
        int offset = bar->position == SETTINGS_RAIL ? y - RAIL_STEP : x - STRIP_STEP;
        if (offset >= -4 && offset < 4) return SETTINGS_DISABLED;
        return offset < 0 ? width_action(s->layout_flags) : SETTINGS_OPEN;
    }
    double scale = page_scale(w, h);
    double px = (x - w / 2.) / scale + PAGE_W / 2.;
    double py = (y - h / 2.) / scale + PAGE_H / 2.;
    if (s->confirm_id[0]) {
        if (py >= CONFIRM_Y-40 && py < CONFIRM_Y+40) {
            if (px >= KEEP_X-153 && px < KEEP_X+153) return SETTINGS_KEEP;
            if (px >= CONFIRM_X-153 && px < CONFIRM_X+153) return SETTINGS_CONFIRM;
        }
        return SETTINGS_DISABLED;
    }
    if (s->confirm_service) {
        if (py >= SERVICE_BTN_Y-40 && py < SERVICE_BTN_Y+40) {
            if (px >= SERVICE_CANCEL_X-SERVICE_CANCEL_W/2-4 &&
                px < SERVICE_CANCEL_X+SERVICE_CANCEL_W/2+4)
                return SETTINGS_SERVICE_CANCEL;
            if (px >= SERVICE_CONFIRM_X-SERVICE_CONFIRM_W/2-4 &&
                px < SERVICE_CONFIRM_X+SERVICE_CONFIRM_W/2+4)
                return SETTINGS_SERVICE_CONFIRM;
        }
        return SETTINGS_DISABLED;
    }
    if (py >= BACK_Y-48 && py < HEADER_H) {
        if (px >= BACK_X-48 && px < BACK_X+48)
            return searching(s) ? SETTINGS_CANCEL_SEARCH : SETTINGS_BACK;
    }
    if (py < HEADER_H || px < MARGIN || px >= PAGE_W - MARGIN) return SETTINGS_NONE;
    py += s->scroll_y / scale;
    if (py >= SENSOR_Y && py < SENSOR_Y + SENSOR_H) {
        for (int i = 0; i < 3; ++i) {
            double lx = sensor_card_left(i);
            if (px >= lx && px < lx + sensor_card_width()) return SETTINGS_SENSOR_CPU + i;
        }
        return SETTINGS_DISABLED;
    }
    if (py >= OPTIMIZE_Y && py < OPTIMIZE_Y + OPTIMIZE_H) {
        if (!s->native || s->optimize_pending || searching(s) || s->confirm_id[0] ||
            s->confirm_service) return SETTINGS_DISABLED;
        double cy = OPTIMIZE_Y + OPTIMIZE_H / 2.0;
        if (px >= OPTIMIZE_BTN_X - 4 && px < OPTIMIZE_BTN_X + OPTIMIZE_BTN_W + 4 &&
            py >= cy - OPTIMIZE_BTN_H / 2.0 - 6 && py < cy + OPTIMIZE_BTN_H / 2.0 + 6)
            return SETTINGS_OPTIMIZE;
        return SETTINGS_DISABLED;
    }
    if (!searching(s)) {
        double y_in_group = py - advanced_top(s);
        if (y_in_group >= 0 && y_in_group < advanced_height(s))
            return advanced_action(s, px, y_in_group);
    }
    if (py >= WIRE_TOP && py < WIRE_TOP + ROW_H) {
        const int cy = WIRE_TOP + ROW_H/2;
        if (px >= BT_SEG_X - 4 && px < BT_SEG_X + BT_SEG_W + 4 &&
            py >= cy - BT_SEG_H/2 - 6 && py < cy + BT_SEG_H/2 + 6) {
            if (!bt_adapter_available(s)) return SETTINGS_DISABLED;
            const double bx = BT_SEG_X + BT_SEG_PAD;
            if (px >= bx && px < bx + BT_SEG_BTN_W) return SETTINGS_BT_ADAPTER_AUTO;
            if (px >= bx + BT_SEG_BTN_W + BT_SEG_GAP &&
                px < bx + 2*BT_SEG_BTN_W + BT_SEG_GAP) return SETTINGS_BT_ADAPTER_FRONT;
            if (px >= bx + 2*(BT_SEG_BTN_W + BT_SEG_GAP) &&
                px < bx + 3*BT_SEG_BTN_W + 2*BT_SEG_GAP) return SETTINGS_BT_ADAPTER_REAR;
            return SETTINGS_DISABLED;
        }
        return SETTINGS_BLUETOOTH;
    }
    if (py >= WIRE_TOP + ROW_H && py < WIRE_TOP + 2*ROW_H) return SETTINGS_HOTSPOT;
    if (py >= REPAIR_Y && py < REPAIR_Y + REPAIR_H &&
        px >= MARGIN && px < PAGE_W - MARGIN) return SETTINGS_REPAIR;
    if (py >= DEVICES_Y - 30 && py < DEVICES_Y + 30) {
        if (px >= SEARCH_X-SEARCH_W/2-10 && px < SEARCH_X+SEARCH_W/2+10) {
            if (searching(s)) return SETTINGS_CANCEL_SEARCH;
            if (can_discover(s)) return SETTINGS_DISCOVER;
        }
        if (s->page && px >= PREVIOUS_X-40 && px < PREVIOUS_X+40) return SETTINGS_PREVIOUS;
        if (s->page + 1 < pages(s) && px >= NEXT_X-40 && px < NEXT_X+40) return SETTINGS_NEXT;
    }
    if (py >= LIST_Y && py < LIST_Y + device_rows(s) * DEVICE_ROW_H) {
        int row = (int)(py - LIST_Y) / DEVICE_ROW_H;
        size_t index = s->page * SETTINGS_ROWS + row;
        const PairedDevices *list = visible_devices(s);
        if (index < list->count) {
            const PairedDevice *d = &list->items[index];
            if (searching(s)) {
                if (px >= FORGET_X-68 && px < FORGET_X+68)
                    return can_pair(s, d) ? SETTINGS_PAIR + row : SETTINGS_DISABLED;
                return SETTINGS_NONE;
            }
            if (px >= CONNECT_X-64 && px < CONNECT_X+64)
                return can_connect(s, d) ? SETTINGS_CONNECT + row : SETTINGS_DISABLED;
            if (px >= FORGET_X-68 && px < FORGET_X+68)
                return can_forget(d) ? SETTINGS_FORGET + row : SETTINGS_DISABLED;
        }
    }
    return SETTINGS_NONE;
}

void settings_activate(CarPlaySettings *s, SettingsAction action) {
    if (s->confirm_service && action != SETTINGS_SERVICE_CANCEL &&
        action != SETTINGS_SERVICE_CONFIRM)
        return;
    // Touching any other control cancels an armed confirmation.
    if (action != SETTINGS_QT_RESTART && s->qt_restart_armed) {
        s->qt_restart_armed = false;
        s->qt_restart_armed_until = 0;
        if (!strcmp(s->toast, QT_RESTART_ARM_PROMPT)) {
            s->toast[0] = 0;
            s->toast_until = 0;
        }
    }
    if (action != SETTINGS_SERVICE_MODE && s->service_armed) {
        s->service_armed = false;
        s->service_armed_until = 0;
        if (!strcmp(s->toast, SERVICE_ARM_PROMPT)) {
            s->toast[0] = 0;
            s->toast_until = 0;
        }
    }
    if (action == SETTINGS_DISCOVER || (action >= SETTINGS_PAIR && action < SETTINGS_PAIR + SETTINGS_ROWS)) {
        // A new snapshot can arrive between the last repaint and release.
        // As on a refresh during a press, discard a stale row selection.
        s->next_refresh = 0;
        if (settings_refresh(s) || s->confirm_id[0] || !can_discover(s)) return;
        if (action == SETTINGS_DISCOVER) {
            if (searching(s)) return;
            if (ask_allplay_rootd("discover", s->devices.adapter)) {
                settings_clear_hotspot_info(s);
                s->scroll_y = 0;
                strcpy(s->search.phones.adapter, s->devices.adapter);
                s->search.hci = s->radios.hci;
                s->search.wait_until = now_ms() + 5000;
                s->search.previous_page = s->page;
                s->page = 0;
                s->notice = NULL;
                return;
            }
        } else {
            size_t index = s->page * SETTINGS_ROWS + (action - SETTINGS_PAIR);
            if (!searching(s) || index >= s->search.phones.count) return;
            const PairedDevice *d = &s->search.phones.items[index];
            if (!can_pair(s, d)) return;
            if (phone_request(s, d, "pair")) {
                strcpy(s->search.requested, d->id);
                s->notice = NULL;
                return;
            }
        }
        s->notice = "请求发送失败，请稍后重试";
        s->notice_until = now_ms() + 3500;
        return;
    }
    if (action >= SETTINGS_CONNECT && action < SETTINGS_FORGET + SETTINGS_ROWS) {
        if (searching(s)) return;
        bool forget = action >= SETTINGS_FORGET;
        int row = action - (forget ? SETTINGS_FORGET : SETTINGS_CONNECT);
        size_t index = s->page * SETTINGS_ROWS + row;
        if (index >= s->devices.count || s->confirm_id[0]) return;
        const PairedDevice *d = &s->devices.items[index];
        if (forget && can_forget(d)) {
            settings_clear_hotspot_info(s);
            strcpy(s->confirm_id, d->id);
        } else if (!forget && can_connect(s, d)) device_request(s, d, false);
        return;
    }
    switch (action) {
    case SETTINGS_OPEN:
        s->open = true;
        nav_volume_load(s);
        s->next_refresh = 0;
        s->sensor_next = 0;
        s->toast[0] = 0;
        settings_refresh(s);
        s->confirm_id[0] = 0;
        s->confirm_service = false;
        s->notice = NULL;
        s->page = 0;
        s->scroll_y = 0;
        break;
    case SETTINGS_CANCEL_SEARCH: end_search(s, true); break;
    case SETTINGS_BACK:
        if (s->repair_step == 1) {
            ask_allplay_rootd("bluetooth", "on");
            ask_allplay_rootd("hotspot", "on");
            s->repair_step = 0;
            s->repair_notice = NULL;
        }
        s->scroll_y = 0;
        if (searching(s)) end_search(s, true);
        else {
            settings_clear_hotspot_info(s);
            s->open = false;
        }
        break;
    case SETTINGS_STATS: s->show_stats = !s->show_stats; break;
    case SETTINGS_BLUETOOTH:
        end_search(s, true);
        toggle(&s->bluetooth, "bluetooth");
        break;
    case SETTINGS_BT_ADAPTER_AUTO:
    case SETTINGS_BT_ADAPTER_FRONT:
    case SETTINGS_BT_ADAPTER_REAR: {
        if (!s->open || searching(s) || s->confirm_id[0] || s->confirm_service) break;
        long long now = now_ms();
        refresh_switches(s, now);
        if (!bt_adapter_available(s)) break;
        AdapterSeat next = action == SETTINGS_BT_ADAPTER_AUTO ? ADAPTER_SEAT_AUTO :
                           action == SETTINGS_BT_ADAPTER_FRONT ? ADAPTER_SEAT_FRONT : ADAPTER_SEAT_REAR;
        if (s->radios.bt_adapter == next) break;
        if (ask_allplay_rootd("bt-adapter", allplay_seat_name(next))) {
            s->notice = action == SETTINGS_BT_ADAPTER_AUTO ? "已切换为「自动」选择蓝牙" :
                        action == SETTINGS_BT_ADAPTER_FRONT ? "已切换为「前排」蓝牙，切换后会重新连接" :
                                                              "已切换为「后排」蓝牙，切换后会重新连接";
        } else {
            s->notice = "请求发送失败，请稍后重试";
        }
        s->notice_until = now + 3500;
        break;
    }
    case SETTINGS_HOTSPOT:
        settings_clear_hotspot_info(s);
        toggle(&s->hotspot, "hotspot");
        break;
    case SETTINGS_AUTO_RESTORE:
    case SETTINGS_DELAY_DECREASE:
    case SETTINGS_DELAY_INCREASE:
        if (!s->native || !s->open || searching(s) || s->confirm_id[0]) break;
        if (action == SETTINGS_AUTO_RESTORE) s->auto_restore = !s->auto_restore;
        if (action == SETTINGS_DELAY_DECREASE && s->restore_seconds > ALLPLAY_RESTORE_MIN_SECONDS)
            --s->restore_seconds;
        if (action == SETTINGS_DELAY_INCREASE && s->restore_seconds < ALLPLAY_RESTORE_MAX_SECONDS)
            ++s->restore_seconds;
        restore_settings_save(s);
        break;
    case SETTINGS_NAV_VOLUME_DECREASE:
    case SETTINGS_NAV_VOLUME_INCREASE: {
        if (!s->native || !s->open || searching(s) || s->confirm_id[0]) break;
        unsigned volume = nav_volume_value(s);
        if (action == SETTINGS_NAV_VOLUME_DECREASE && volume > ALLPLAY_NAV_VOLUME_MIN)
            volume = volume >= ALLPLAY_NAV_VOLUME_MIN + ALLPLAY_NAV_VOLUME_STEP
                         ? volume - ALLPLAY_NAV_VOLUME_STEP : ALLPLAY_NAV_VOLUME_MIN;
        if (action == SETTINGS_NAV_VOLUME_INCREASE && volume < ALLPLAY_NAV_VOLUME_MAX)
            volume = volume + ALLPLAY_NAV_VOLUME_STEP <= ALLPLAY_NAV_VOLUME_MAX
                         ? volume + ALLPLAY_NAV_VOLUME_STEP : ALLPLAY_NAV_VOLUME_MAX;
        s->nav_volume = volume;
        s->nav_volume_ready = true;
        nav_volume_save(volume);
        break;
    }
    case SETTINGS_THEATER_ON:
    case SETTINGS_THEATER_OFF: {
        if (!s->native || !s->open || searching(s) || s->confirm_id[0]) break;
        long long now = now_ms();
        refresh_switches(s, now);
        if (action != theater_action(s)) break;
        bool sent = ask_allplay_rootd("theater", s->theater.state ? "off" : "on");
        s->theater.wait_until = sent ? now + 8000 : 0;
        s->theater.error = sent ? NULL : "发送失败，请重试";
        break;
    }
    case SETTINGS_MEGAPHONE_ON:
    case SETTINGS_MEGAPHONE_OFF: {
        if (!s->native || !s->open || searching(s) || s->confirm_id[0]) break;
        long long now = now_ms();
        refresh_switches(s, now);
        if (action != megaphone_action(s)) break;
        bool sent = ask_allplay_rootd("megaphone", s->megaphone.state ? "off" : "on");
        s->megaphone.wait_until = sent ? now + 8000 : 0;
        s->megaphone.error = sent ? NULL : "发送失败，请重试";
        break;
    }
    case SETTINGS_SEAT_ON:
    case SETTINGS_SEAT_OFF: {
        if (!s->native || !s->open || searching(s) || s->confirm_id[0]) break;
        long long now = now_ms();
        refresh_switches(s, now);
        if (action != seat_action(s)) break;
        bool sent = ask_allplay_rootd("seat", s->seat.state ? "off" : "on");
        s->seat.wait_until = sent ? now + 8000 : 0;
        s->seat.error = sent ? NULL : "发送失败，请重试";
        break;
    }
    case SETTINGS_VA_BLOCK_ON:
    case SETTINGS_VA_BLOCK_OFF:
    case SETTINGS_SIM_SHARE_ON:
    case SETTINGS_SIM_SHARE_OFF: {
        if (!s->open || searching(s) || s->confirm_id[0]) break;
        long long now = now_ms();
        refresh_switches(s, now);
        bool sim = action == SETTINGS_SIM_SHARE_ON || action == SETTINGS_SIM_SHARE_OFF;
        if (action != confirmed_action(s, sim)) break;
        ConfirmedSwitch *control = sim ? &s->sim_share : &s->va_block;
        bool sent = ask_allplay_rootd(sim ? "sim-share" : "va-block", control->state ? "off" : "on");
        if (sim && sent) settings_clear_hotspot_info(s);
        control->wait_until = sent ? now + 3000 : 0;
        control->error = sent ? NULL : "发送失败，请重试";
        break;
    }
    case SETTINGS_REPAIR: {
        if (!s->native || !s->open || searching(s) || s->confirm_id[0] ||
            s->confirm_service || s->repair_step) break;
        bool sent = ask_allplay_rootd("bluetooth", "off");
        sent = ask_allplay_rootd("hotspot", "off") && sent;
        if (!sent) {
            s->repair_notice = "请求发送失败，请重试";
            s->repair_notice_until = now_ms() + 3500;
            break;
        }
        s->bluetooth.wait_until = 0;
        s->hotspot.wait_until = 0;
        s->repair_step = 1;
        s->repair_next = now_ms() + 900;
        s->repair_notice = NULL;
        break;
    }
    case SETTINGS_OPTIMIZE: {
        if (!s->native || !s->open || searching(s) || s->confirm_id[0] ||
            s->confirm_service || s->optimize_pending) break;
        long long now = now_ms();
        s->optimize_request_ms = now;
        if (!ask_allplay_rootd("optimize", "run")) {
            snprintf(s->optimize_error, sizeof s->optimize_error, "请求发送失败，请重试");
            s->optimize_error_until = now + 3500;
            snprintf(s->toast, sizeof s->toast, "请求发送失败，请重试");
            s->toast_until = now + 3500;
            break;
        }
        s->optimize_pending = true;
        s->optimize_deadline = now + 10000;
        s->optimize_error[0] = 0;
        s->optimize_summary[0] = 0;
        s->toast[0] = 0;
        break;
    }
    case SETTINGS_SENSOR_CPU:
    case SETTINGS_SENSOR_MEM:
    case SETTINGS_SENSOR_DISK: {
        long long now = now_ms();
        char temp[16];
        if (action == SETTINGS_SENSOR_CPU) {
            sensor_temp_text(s->cpu_temp, temp, sizeof temp);
            snprintf(s->toast, sizeof s->toast, "CPU 使用率 %d%% · 温度 %s", s->cpu_pct, temp);
        } else if (action == SETTINGS_SENSOR_MEM) {
            sensor_temp_text(s->mem_temp, temp, sizeof temp);
            snprintf(s->toast, sizeof s->toast, "内存使用率 %d%% · 温度 %s · %s",
                     s->mem_pct, temp, s->mem_detail);
        } else {
            sensor_temp_text(s->disk_temp, temp, sizeof temp);
            snprintf(s->toast, sizeof s->toast, "磁盘使用率 %d%% · 温度 %s · %s",
                     s->disk_pct, temp, s->disk_detail);
        }
        s->toast_until = now + 2400;
        break;
    }
    case SETTINGS_QT_PATCH_ON:
    case SETTINGS_QT_PATCH_OFF: {
        if (!s->native || !s->open || searching(s) || s->confirm_id[0] ||
            s->confirm_service) break;
        long long now = now_ms();
        refresh_switches(s, now);
        if (action != qt_patch_action(s)) break;
        bool going_on = action == SETTINGS_QT_PATCH_ON;
        bool sent = ask_allplay_rootd("qt-patch", going_on ? "on" : "off");
        s->qt_patch.wait_until = sent ? now + 3000 : 0;
        s->qt_patch.error = sent ? NULL : "发送失败，请重试";
        break;
    }
    case SETTINGS_QT_RESTART: {
        if (!s->native || !s->open || searching(s) || s->confirm_id[0] ||
            s->confirm_service) break;
        long long now = now_ms();
        if (!s->qt_restart_armed || now >= s->qt_restart_armed_until) {
            s->qt_restart_armed = true;
            s->qt_restart_armed_until = now + CONFIRM_ARM_MS;
            snprintf(s->toast, sizeof s->toast, "%s", QT_RESTART_ARM_PROMPT);
            s->toast_until = s->qt_restart_armed_until;
            break;
        }
        s->qt_restart_armed = false;
        s->qt_restart_armed_until = 0;
        s->toast[0] = 0;
        if (!ask_allplay_rootd("qt-restart", "run")) {
            snprintf(s->toast, sizeof s->toast, "请求发送失败，请重试");
            s->toast_until = now + 3500;
            break;
        }
        snprintf(s->toast, sizeof s->toast, "正在重启 QtCar…");
        s->toast_until = now + 3000;
        break;
    }
    case SETTINGS_SERVICE_MODE: {
        if (!s->native || !s->open || searching(s) || s->confirm_id[0] ||
            s->confirm_service || s->service_pending) break;
        long long now = now_ms();
        if (!s->service_armed || now >= s->service_armed_until) {
            s->service_armed = true;
            s->service_armed_until = now + CONFIRM_ARM_MS;
            snprintf(s->toast, sizeof s->toast, "%s", SERVICE_ARM_PROMPT);
            s->toast_until = s->service_armed_until;
            break;
        }
        s->service_armed = false;
        s->service_armed_until = 0;
        s->toast[0] = 0;
        s->service_request_ms = now;
        if (!ask_allplay_rootd("service-mode", "enter")) {
            s->service_notice = "请求发送失败，请重试";
            s->service_notice_until = now + 3500;
            break;
        }
        s->service_pending = true;
        s->service_deadline = now + 10000;
        s->service_notice = "正在进入维修模式…";
        s->service_notice_until = 0;
        break;
    }
    case SETTINGS_SERVICE_CANCEL:
        s->confirm_service = false;
        break;
    case SETTINGS_SERVICE_CONFIRM: {
        if (!s->confirm_service || s->service_pending) break;
        long long now = now_ms();
        s->service_request_ms = now;
        if (!ask_allplay_rootd("service-mode", "enter")) {
            s->confirm_service = false;
            s->service_notice = "请求发送失败，请重试";
            s->service_notice_until = now + 3500;
            break;
        }
        s->confirm_service = false;
        s->service_pending = true;
        s->service_deadline = now + 10000;
        s->service_notice = "正在进入维修模式…";
        s->service_notice_until = 0;
        break;
    }
    case SETTINGS_PREVIOUS: if (s->page) --s->page; break;
    case SETTINGS_NEXT: if (s->page + 1 < pages(s)) ++s->page; break;
    case SETTINGS_KEEP: s->confirm_id[0] = 0; break;
    case SETTINGS_CONFIRM: {
        const PairedDevice *d = confirmation(s);
        if (d) device_request(s, d, true);
        s->confirm_id[0] = 0;
        break;
    }
    default: break;
    }
}

// Soft light palette matching the approved settings mock-up.
enum {
    PAGE_BG = 0xf4f6f8, SURFACE = 0xffffff, SUBTLE = 0xf0f3f5,
    INK = 0x1c2127, SECONDARY = 0x6e7882, SECTION = 0x4c555f,
    ICON = 0x37414c, DIVIDER = 0xeceff2, MUTED = 0x9aa3ac,
    CONNECTED = 0x1aa85c, GREEN = 0x138a4d, GREEN_DARK = 0x0d6b3c,
    GREEN_ICON = 0x128b52, GREEN_TILE = 0xe9f7ef,
    BLUE_ICON = 0x1f74d8, BLUE_TILE = 0xeaf3ff,
    MINT = 0xe9f8f1, MINT_BORDER = 0xcdecdc,
    PENDING = 0xd58a15, FAILED = 0xd64545
};

static void color(cairo_t *c, unsigned rgb) {
    cairo_set_source_rgb(c, (rgb >> 16) / 255., ((rgb >> 8) & 255) / 255., (rgb & 255) / 255.);
}

static void disc(cairo_t *c, double x, double y, double r, unsigned rgb) {
    color(c, rgb);
    cairo_arc(c, x, y, r, 0, tau);
    cairo_fill(c);
}

static void rounded_box(cairo_t *c, double x, double y, double w, double h, double r) {
    carplay_rounded(c, x + w/2., y + h/2., w, h, r);
}

static void label(cairo_t *c, const char *text, int x, int y, int size, bool bold, unsigned rgb) {
    color(c, rgb);
    cairo_select_font_face(c, "Noto Sans CJK SC", CAIRO_FONT_SLANT_NORMAL,
                           bold ? CAIRO_FONT_WEIGHT_BOLD : CAIRO_FONT_WEIGHT_NORMAL);
    cairo_set_font_size(c, size);
    cairo_font_extents_t ext;
    cairo_font_extents(c, &ext);
    cairo_move_to(c, x, y + (ext.ascent - ext.descent) / 2);
    cairo_show_text(c, text);
    cairo_new_path(c);
}

static int text_width(cairo_t *c, const char *text, int size, bool bold) {
    cairo_select_font_face(c, "Noto Sans CJK SC", CAIRO_FONT_SLANT_NORMAL,
                           bold ? CAIRO_FONT_WEIGHT_BOLD : CAIRO_FONT_WEIGHT_NORMAL);
    cairo_set_font_size(c, size);
    cairo_text_extents_t ext;
    cairo_text_extents(c, text, &ext);
    return (int)(ext.x_bearing + ext.width + .5);
}

static void label_right(cairo_t *c, const char *text, int right, int y, int size,
                        bool bold, unsigned rgb) {
    int w = text_width(c, text, size, bold);
    label(c, text, right - w, y, size, bold, rgb);
}

static void label_center(cairo_t *c, const char *text, int x, int y, int size,
                         bool bold, unsigned rgb) {
    color(c, rgb);
    carplay_label(c, text, x, y, size, bold);
}

static void icon_begin(cairo_t *c, double x, double y, double size,
                       unsigned rgb, double stroke) {
    cairo_save(c);
    cairo_translate(c, x, y);
    cairo_scale(c, size / 24.0, size / 24.0);
    color(c, rgb);
    cairo_set_line_width(c, stroke);
}

static double ix(double x) { return x - 12.0; }
static double iy(double y) { return y - 12.0; }

static void card_box(cairo_t *c, double x, double y, double w, double h, double r) {
    cairo_set_source_rgba(c, .07, .13, .18, .045);
    rounded_box(c, x, y + 5, w, h, r);
    cairo_fill(c);
    cairo_set_source_rgba(c, .07, .13, .18, .035);
    rounded_box(c, x - 2, y + 2, w + 4, h, r);
    cairo_fill(c);
    color(c, SURFACE);
    rounded_box(c, x, y, w, h, r);
    cairo_fill(c);
}

static void pill(cairo_t *c, double cx, double cy, double w, double h,
                 const char *text, unsigned bg, unsigned fg, bool dot,
                 unsigned dot_color, int font_size, bool bold) {
    color(c, bg);
    rounded_box(c, cx - w/2, cy - h/2, w, h, h/2);
    cairo_fill(c);
    if (dot) {
        disc(c, cx - w/2 + 18, cy, 4, dot_color);
        label(c, text, (int)(cx - w/2 + 30), (int)cy - 1, font_size, bold, fg);
    } else {
        color(c, fg);
        cairo_select_font_face(c, "Noto Sans CJK SC", CAIRO_FONT_SLANT_NORMAL,
                               bold ? CAIRO_FONT_WEIGHT_BOLD : CAIRO_FONT_WEIGHT_NORMAL);
        cairo_set_font_size(c, font_size);
        cairo_text_extents_t ext;
        cairo_text_extents(c, text, &ext);
        cairo_move_to(c, cx - (ext.x_bearing + ext.width)/2,
                      cy - 1 - ext.y_bearing - ext.height/2);
        cairo_show_text(c, text);
        cairo_new_path(c);
    }
}

static void pill_right(cairo_t *c, double right, double cy, const char *text,
                       bool dot, unsigned dot_color, unsigned bg, unsigned fg) {
    int tw = text_width(c, text, 18, false);
    int w = tw + (dot ? 58 : 34);
    if (w < 96) w = 96;
    pill(c, right - w/2, cy, w, 34, text, bg, fg, dot, dot_color, 18, false);
}

static void gear_icon(cairo_t *c, int x, int y, double scale) {
    cairo_save(c);
    cairo_translate(c, x, y);
    cairo_scale(c, scale, scale);
    cairo_set_line_width(c, 3.5);
    for (int i = 0; i < 8; ++i) {
        cairo_rotate(c, tau/8);
        cairo_line_to(c, 16, -6);
        cairo_line_to(c, 21, -4);
        cairo_line_to(c, 21, 4);
        cairo_line_to(c, 16, 6);
    }
    cairo_close_path(c);
    cairo_new_sub_path(c);
    cairo_arc(c, 0, 0, 7, 0, tau);
    cairo_stroke(c);
    cairo_restore(c);
}

static void width_icon(cairo_t *c, int x, int y, bool wide) {
    cairo_set_line_width(c, 3);
    for (int i = 0; i < 4; ++i) {
        int dx = (i & 1) ? 1 : -1, dy = (i & 2) ? 1 : -1;
        int r = wide ? 5 : 15, end = wide ? 15 : 5;
        cairo_move_to(c, x + dx*end, y + dy*r);
        cairo_line_to(c, x + dx*r, y + dy*r);
        cairo_line_to(c, x + dx*r, y + dy*end);
    }
    cairo_stroke(c);
}

static void toolbar(cairo_t *c, const CarPlaySettings *s) {
    const SettingsBar bar = s->bar;
    const unsigned ink = s->status_page ? INK : 0xffffff;
    int w = bar.w, h = bar.h;
    if (bar.position == SETTINGS_CORNER) {
        color(c, ink);
        gear_icon(c, w/2, h/2, 1);
        return;
    }

    const bool rail = bar.position == SETTINGS_RAIL;
    const bool controls = s->layout_flags & ALLPLAY_CONTROLS;
    const SettingsAction action = width_action(s->layout_flags);
    for (int i = 0; i <= (int)controls; ++i) {
        bool resize = controls && i == 0;
        int cx = rail ? w/2 : STRIP_STEP/2 + i*STRIP_STEP;
        int cy = rail ? RAIL_STEP/2 + i*RAIL_STEP : h/2;
        int ix = cx - (rail ? 0 : 35), iy = cy - (rail ? 13 : 0);
        if (resize) {
            color(c, action == SETTINGS_DISABLED ? 0x999999 : ink);
            width_icon(c, ix, iy, action == SETTINGS_SHRINK);
        } else {
            color(c, ink);
            gear_icon(c, ix, iy, .78);
        }
        const char *text = resize ? (action == SETTINGS_SHRINK ? "收窄" : "全屏") : "设置";
        carplay_label(c, text, cx + (rail ? 0 : 19), cy + (rail ? 19 : 0), rail ? 19 : 24, true);
    }
}

static void arrow(cairo_t *c, int x, int y, int dx, bool active) {
    color(c, active ? INK : 0xbabdc2);
    cairo_set_line_width(c, 4);
    cairo_move_to(c, x - dx/2, y - 12);
    cairo_line_to(c, x + dx/2, y);
    cairo_line_to(c, x - dx/2, y + 12);
    cairo_stroke(c);
}

static void divider_at(cairo_t *c, int x1, int x2, int y) {
    color(c, DIVIDER);
    cairo_rectangle(c, x1, y, x2 - x1, 1);
    cairo_fill(c);
}

static void divider(cairo_t *c, int y) {
    divider_at(c, 160, PAGE_W - 84, y);
}

static void draw_switch(cairo_t *c, int y, bool on) {
    const int w = 92, h = 50;
    color(c, on ? 0x21b165 : 0xccd1d6);
    rounded_box(c, SWITCH_X - w/2., y - h/2., w, h, h/2.);
    cairo_fill(c);
    int kx = SWITCH_X + (on ? 26 : -20);
    cairo_set_source_rgba(c, 0, 0, 0, .14);
    cairo_arc(c, kx, y + 2, 20, 0, tau);
    cairo_fill(c);
    disc(c, kx, y, 20, SURFACE);
}

static void icon_tile(cairo_t *c, int cx, int cy, int size, unsigned bg) {
    color(c, bg);
    rounded_box(c, cx - size/2., cy - size/2., size, size,
                size == 52 ? 14 : size < 54 ? 15 : 17);
    cairo_fill(c);
}

static void draw_bt_segment(cairo_t *c, int y, const CarPlaySettings *s) {
    const bool dim = !bt_adapter_available(s);
    cairo_save(c);
    if (dim) cairo_push_group(c);
    color(c, 0xeef1f4);
    rounded_box(c, BT_SEG_X, y - BT_SEG_H/2., BT_SEG_W, BT_SEG_H, BT_SEG_H/2.);
    cairo_fill(c);
    static const char *const labels[] = {"自动", "前排", "后排"};
    static const AdapterSeat seats[] = {
        ADAPTER_SEAT_AUTO, ADAPTER_SEAT_FRONT, ADAPTER_SEAT_REAR
    };
    const double bx = BT_SEG_X + BT_SEG_PAD;
    const double by = y - BT_SEG_BTN_H/2.;
    for (int i = 0; i < 3; ++i) {
        const double x = bx + i * (BT_SEG_BTN_W + BT_SEG_GAP);
        const bool active = s->radios.bt_adapter == seats[i];
        if (active) {
            color(c, 0xe4f5ec);
            rounded_box(c, x, by, BT_SEG_BTN_W, BT_SEG_BTN_H, BT_SEG_BTN_H/2.);
            cairo_fill(c);
            cairo_set_source_rgba(c, 18/255., 139/255., 82/255., .10);
            cairo_set_line_width(c, 1);
            rounded_box(c, x + .5, by + .5, BT_SEG_BTN_W - 1, BT_SEG_BTN_H - 1,
                        BT_SEG_BTN_H/2. - .5);
            cairo_stroke(c);
        }
        const int tw = text_width(c, labels[i], 20, active);
        label(c, labels[i], (int)(x + (BT_SEG_BTN_W - tw)/2.), y, 20, active,
              active ? 0x0f7f4b : 0x5f6a76);
    }
    if (dim) {
        cairo_pop_group_to_source(c);
        cairo_paint_with_alpha(c, .46);
    }
    cairo_restore(c);
}

static void wireless_row(cairo_t *c, bool bluetooth, const CarPlaySettings *s) {
    const SettingsSwitch *state = bluetooth ? &s->bluetooth : &s->hotspot;
    const int y = WIRE_TOP + (bluetooth ? 0 : ROW_H) + ROW_H/2;
    const RootdRadios r = s->radios;
    icon_tile(c, 110, y, 58, bluetooth ? 0xe9f7ef : 0xeaf3ff);
    cairo_save(c);
    cairo_translate(c, 110, y);
    if (bluetooth) {
        color(c, GREEN_ICON);
        cairo_set_line_width(c, 3.7);
        cairo_move_to(c, 0, -18);
        cairo_line_to(c, 0, 18);
        cairo_move_to(c, 0, -18);
        cairo_line_to(c, 14, -8);
        cairo_line_to(c, -11, 9);
        cairo_move_to(c, 0, 18);
        cairo_line_to(c, 14, 8);
        cairo_line_to(c, -11, -9);
        cairo_stroke(c);
    } else {
        color(c, BLUE_ICON);
        cairo_set_line_width(c, 3.4);
        for (int rad = 11; rad <= 25; rad += 7) {
            cairo_arc(c, 0, 10, rad, -0.375*tau, -0.125*tau);
            cairo_stroke(c);
        }
        disc(c, 0, 12, 3.3, BLUE_ICON);
    }
    cairo_restore(c);
    label(c, bluetooth ? "CarPlay 蓝牙" : "Wi-Fi 热点", 160, y - 13, 25, true, INK);
    if (bluetooth) {
        const AdapterSeat pref = r.bt_adapter;
        const bool forced = pref == ADAPTER_SEAT_FRONT || pref == ADAPTER_SEAT_REAR;
        const char *seat = pref == ADAPTER_SEAT_FRONT ? "前排" :
                           pref == ADAPTER_SEAT_REAR ? "后排" : "";
        const char *base = pref == ADAPTER_SEAT_AUTO ? "靠近自动重连" :
                           pref == ADAPTER_SEAT_FRONT ? "固定使用前排蓝牙" : "固定使用后排蓝牙";
        const char *role_seat = r.role == ADAPTER_REAR ? "前排" :
                                r.role == ADAPTER_FRONT ? "后排" : "";
        char subtitle[96];
        if (r.hci == HCI_MISSING) {
            if (forced) snprintf(subtitle, sizeof subtitle, "%s · 未找到%s蓝牙", base, seat);
            else snprintf(subtitle, sizeof subtitle, "%s · 未找到蓝牙", base);
        } else if (r.hci < 0) {
            snprintf(subtitle, sizeof subtitle, "%s · 状态未知", base);
        } else if (forced && (!role_seat[0] || strcmp(role_seat, seat))) {
            snprintf(subtitle, sizeof subtitle, "%s · 当前 hci%d", base, r.hci);
        } else if (role_seat[0]) {
            snprintf(subtitle, sizeof subtitle, "%s · 当前 %s · hci%d", base, role_seat, r.hci);
        } else {
            snprintf(subtitle, sizeof subtitle, "%s · 当前 hci%d", base, r.hci);
        }
        label(c, subtitle, 160, y + 17, 18, false, SECONDARY);
        draw_bt_segment(c, y, s);
    } else {
        label(c, "为无线 CarPlay 提供网络连接", 160, y + 17, 18, false, SECONDARY);
        char detail[64] = "";
        unsigned bg = 0xf0f5f3, fg = 0x48685a;
        bool bad = false, warn = false, dot = false;
        if (state->pending) {
            snprintf(detail, sizeof detail, "切换中");
            warn = true;
        } else if (r.wifi == WIFI_MISSING) {
            snprintf(detail, sizeof detail, "无可用热点设备");
            bad = true;
        } else if (r.wifi == WIFI_NO_LINK) {
            snprintf(detail, sizeof detail, "热点接口未就绪");
            bad = true;
        } else if (r.wifi == WIFI_READY && s->network.ifname[0]) {
            snprintf(detail, sizeof detail, "%s · %s", s->network.ifname, s->network.ip);
            dot = true;
        } else if (r.wifi == WIFI_READY) {
            snprintf(detail, sizeof detail, "热点已就绪");
            dot = true;
        } else if (r.wifi == WIFI_STANDBY) {
            snprintf(detail, sizeof detail, "热点待机");
        } else if (r.wifi == WIFI_STARTING) {
            snprintf(detail, sizeof detail, "热点准备中");
            warn = true;
        } else {
            snprintf(detail, sizeof detail, "状态未知");
        }
        if (bad) { bg = 0xfdeeee; fg = FAILED; }
        else if (warn) { bg = 0xfff4e3; fg = 0xb8730e; }
        if (detail[0]) pill_right(c, 1004, y, detail, dot, CONNECTED, bg, fg);
    }
    draw_switch(c, y, state->on);
}

static void repair_bolt(cairo_t *c, int x, int y) {
    icon_begin(c, x, y, 34, GREEN_ICON, 1.4);
    cairo_move_to(c, ix(13.4), iy(3.6));
    cairo_line_to(c, ix(6.4), iy(13.2));
    cairo_line_to(c, ix(11.2), iy(13.2));
    cairo_line_to(c, ix(10.0), iy(20.4));
    cairo_line_to(c, ix(17.2), iy(10.2));
    cairo_line_to(c, ix(12.4), iy(10.2));
    cairo_close_path(c);
    cairo_fill_preserve(c);
    cairo_stroke(c);
    cairo_restore(c);
}

static void repair_refresh_size(cairo_t *c, int x, int y, int size) {
    icon_begin(c, x, y, size, GREEN_ICON, 2.4);
    cairo_arc(c, 0, 0, 9, tau/2, 5.442);
    cairo_line_to(c, ix(21), iy(8));
    cairo_stroke(c);
    cairo_move_to(c, ix(21), iy(3));
    cairo_line_to(c, ix(21), iy(8));
    cairo_line_to(c, ix(16), iy(8));
    cairo_stroke(c);
    cairo_arc(c, 0, 0, 9, 0, 2.30);
    cairo_line_to(c, ix(3), iy(16));
    cairo_stroke(c);
    cairo_move_to(c, ix(3), iy(21));
    cairo_line_to(c, ix(3), iy(16));
    cairo_line_to(c, ix(8), iy(16));
    cairo_stroke(c);
    cairo_restore(c);
}

static void repair_refresh(cairo_t *c, int x, int y) {
    repair_refresh_size(c, x, y, 20);
}

static void repair_card(cairo_t *c, const CarPlaySettings *s) {
    const int y = REPAIR_Y, h = REPAIR_H, cy = y + h/2;
    const bool busy = s->repair_step != 0;
    const bool available = s->native && s->radios.hci != HCI_MISSING &&
                           s->radios.wifi != WIFI_MISSING;
    const bool enabled = available && !busy && !searching(s) && !s->confirm_id[0] &&
                         !s->confirm_service;

    cairo_set_source_rgba(c, .09, .43, .29, .05);
    rounded_box(c, MARGIN, y + 5, PAGE_W - 2*MARGIN, h, 24);
    cairo_fill(c);
    cairo_pattern_t *fill = cairo_pattern_create_linear(MARGIN, 0, PAGE_W - MARGIN, 0);
    cairo_pattern_add_color_stop_rgb(fill, 0, 238/255., 249/255., 243/255.);
    cairo_pattern_add_color_stop_rgb(fill, 1, 247/255., 253/255., 250/255.);
    rounded_box(c, MARGIN, y, PAGE_W - 2*MARGIN, h, 24);
    cairo_set_source(c, fill);
    cairo_fill_preserve(c);
    cairo_pattern_destroy(fill);
    color(c, 0xcfe9db);
    cairo_set_line_width(c, 1.2);
    cairo_stroke(c);

    icon_tile(c, 108, cy, 58, GREEN_TILE);
    repair_bolt(c, 108, cy);

    const char *title = "一键修复连接";
    const char *sub = "蓝牙或热点异常时，自动重置并重连 iPhone";
    if (s->repair_step == 1) sub = "正在重置蓝牙和热点…";
    else if (s->repair_step == 2) sub = "正在重置连接并重连 iPhone…";
    else if (s->repair_notice) sub = s->repair_notice;
    else if (searching(s)) sub = "请先完成当前搜索，再使用一键修复";
    label(c, title, 156, cy - 14, 25, true, 0x173d2d);
    label(c, sub, 156, cy + 16, 18, false, 0x5d776a);

    const bool active = enabled || busy;
    const int bx = 846, bw = 240, bh = 58, br = 29;
    const double by = cy - bh/2.;
    cairo_set_source_rgba(c, .08, .43, .29, .09);
    rounded_box(c, bx, by + 4, bw, bh, br);
    cairo_fill(c);
    cairo_pattern_t *button_fill = cairo_pattern_create_linear(0, by, 0, by + bh);
    cairo_pattern_add_color_stop_rgb(button_fill, 0, 1, 1, 1);
    cairo_pattern_add_color_stop_rgb(button_fill, 1, 249/255., 253/255., 251/255.);
    rounded_box(c, bx, by, bw, bh, br);
    cairo_set_source(c, button_fill);
    cairo_fill_preserve(c);
    cairo_pattern_destroy(button_fill);
    color(c, active ? 0xbfe3cf : 0xd5ddd9);
    cairo_set_line_width(c, 1.5);
    cairo_stroke(c);

    const char *action = busy ? "修复中…" : "一键修复";
    int tw = text_width(c, action, 24, true);
    int group = 34 + 12 + tw;
    int left = bx + (bw - group)/2;
    disc(c, left + 17, cy, 17, active ? 0xe3f5eb : 0xeef1ef);
    repair_refresh(c, left + 17, cy);
    label(c, action, left + 34 + 12, cy - 1, 24, true, active ? GREEN_ICON : MUTED);
}


static void cpu_icon(cairo_t *c, int x, int y) {
    icon_begin(c, x, y, 27, BLUE_ICON, 1.9);
    carplay_rounded(c, 0, 0, 11.5, 11.5, 2.2);
    cairo_stroke(c);
    cairo_rectangle(c, -2.2, -2.2, 4.4, 4.4);
    cairo_stroke(c);
    for (int i = -1; i <= 1; ++i) {
        double d = i * 3.3;
        cairo_move_to(c, d, -8.4); cairo_line_to(c, d, -5.75);
        cairo_move_to(c, d, 5.75); cairo_line_to(c, d, 8.4);
        cairo_move_to(c, -8.4, d); cairo_line_to(c, -5.75, d);
        cairo_move_to(c, 5.75, d); cairo_line_to(c, 8.4, d);
    }
    cairo_stroke(c);
    cairo_restore(c);
}

static void memory_icon(cairo_t *c, int x, int y) {
    icon_begin(c, x, y, 27, GREEN_ICON, 1.9);
    carplay_rounded(c, 0, 0, 15, 9.5, 2.2);
    cairo_stroke(c);
    cairo_rectangle(c, -5.0, -2.6, 3.2, 5.2);
    cairo_rectangle(c, -0.7, -2.6, 3.2, 5.2);
    cairo_rectangle(c, 3.6, -2.6, 1.9, 5.2);
    cairo_stroke(c);
    for (int i = -1; i <= 1; ++i) {
        double d = i * 4.4;
        cairo_move_to(c, d, -4.75); cairo_line_to(c, d, -7.5);
        cairo_move_to(c, d, 4.75); cairo_line_to(c, d, 7.5);
    }
    cairo_stroke(c);
    cairo_restore(c);
}

static void disk_icon(cairo_t *c, int x, int y) {
    icon_begin(c, x, y, 27, BLUE_ICON, 1.9);
    carplay_rounded(c, 0, -1.0, 16, 11.5, 2.4);
    cairo_stroke(c);
    cairo_move_to(c, -5.5, 2.0);
    cairo_line_to(c, 4.5, 2.0);
    cairo_stroke(c);
    disc(c, 4.8, -4.5, 1.35, BLUE_ICON);
    cairo_restore(c);
}

static void sensor_card(cairo_t *c, const CarPlaySettings *s, int index) {
    static const char *const names[3] = {"CPU", "内存", "磁盘"};
    const double x = sensor_card_left(index), y = SENSOR_Y, w = sensor_card_width();
    const int pct = index == 0 ? s->cpu_pct : index == 1 ? s->mem_pct : s->disk_pct;
    const int temp = index == 0 ? s->cpu_temp : index == 1 ? s->mem_temp : s->disk_temp;
    const char *detail = index == 0 ? "" : index == 1 ? s->mem_detail : s->disk_detail;
    char cores[24] = "";
    if (index == 0) snprintf(cores, sizeof cores, "%d 核", s->cpu_cores);
    if (index == 0) detail = cores;
    const unsigned tile_bg = index == 1 ? GREEN_TILE : BLUE_TILE;
    const unsigned accent = index == 1 ? GREEN_ICON : BLUE_ICON;

    card_box(c, x, y, w, SENSOR_H, 26);
    const int row_y = (int)(y + 42);
    const int icon_cx = (int)(x + 22 + 24);
    icon_tile(c, icon_cx, row_y, 48, tile_bg);
    if (index == 0) cpu_icon(c, icon_cx, row_y);
    else if (index == 1) memory_icon(c, icon_cx, row_y);
    else disk_icon(c, icon_cx, row_y);
    label(c, names[index], (int)(x + 22 + 48 + 14), row_y, 20, true, INK);

    char tbuf[16];
    sensor_temp_text(temp, tbuf, sizeof tbuf);
    pill(c, x + w - 22 - 34, row_y, 68, 30, tbuf, GREEN_TILE, GREEN_ICON, false, 0, 17, true);

    char pb[16];
    snprintf(pb, sizeof pb, "%d%%", pct);
    label(c, pb, (int)(x + 22), (int)(y + 88), 32, true, INK);
    label_right(c, detail, (int)(x + w - 22), (int)(y + 92), 16, false, SECONDARY);

    const double bar_x = x + 22, bar_y = y + SENSOR_H - 22, bar_w = w - 44, bar_h = 7;
    color(c, 0xe5ebef);
    rounded_box(c, bar_x, bar_y, bar_w, bar_h, bar_h / 2);
    cairo_fill(c);
    if (pct > 0) {
        double fw = bar_w * (pct > 100 ? 100 : pct) / 100.0;
        if (fw < bar_h) fw = bar_h;
        color(c, accent);
        rounded_box(c, bar_x, bar_y, fw, bar_h, bar_h / 2);
        cairo_fill(c);
    }
}

static void optimize_icon(cairo_t *c, int x, int y) {
    icon_begin(c, x, y, 34, GREEN_ICON, 2.1);
    cairo_move_to(c, ix(4.2), iy(19.8));
    cairo_line_to(c, ix(13.5), iy(10.5));
    cairo_stroke(c);
    cairo_move_to(c, ix(11.4), iy(8.4));
    cairo_line_to(c, ix(16.2), iy(13.2));
    cairo_line_to(c, ix(20.0), iy(9.4));
    cairo_line_to(c, ix(15.2), iy(4.6));
    cairo_close_path(c);
    cairo_fill(c);
    cairo_move_to(c, ix(8.2), iy(5.4));
    cairo_line_to(c, ix(8.2), iy(8.6));
    cairo_move_to(c, ix(6.6), iy(7.0));
    cairo_line_to(c, ix(9.8), iy(7.0));
    cairo_move_to(c, ix(18.6), iy(17.2));
    cairo_line_to(c, ix(18.6), iy(20.4));
    cairo_move_to(c, ix(17.0), iy(18.8));
    cairo_line_to(c, ix(20.2), iy(18.8));
    cairo_stroke(c);
    cairo_restore(c);
}

static void optimize_button_icon(cairo_t *c, int x, int y, double angle, unsigned rgb) {
    cairo_save(c);
    cairo_translate(c, x, y);
    cairo_rotate(c, angle);
    cairo_scale(c, 20 / 24.0, 20 / 24.0);
    color(c, rgb);
    cairo_move_to(c, 0, -9.5);
    cairo_line_to(c, 2.7, -2.7);
    cairo_line_to(c, 9.5, 0);
    cairo_line_to(c, 2.7, 2.7);
    cairo_line_to(c, 0, 9.5);
    cairo_line_to(c, -2.7, 2.7);
    cairo_line_to(c, -9.5, 0);
    cairo_line_to(c, -2.7, -2.7);
    cairo_close_path(c);
    cairo_fill(c);
    cairo_restore(c);
}

static void optimize_card(cairo_t *c, const CarPlaySettings *s) {
    const int y = OPTIMIZE_Y, h = OPTIMIZE_H, cy = y + h / 2;
    const bool busy = s->optimize_pending;
    const bool enabled = s->native && !busy && !searching(s) && !s->confirm_id[0] &&
                         !s->confirm_service;

    cairo_set_source_rgba(c, .09, .43, .29, .05);
    rounded_box(c, MARGIN, y + 5, PAGE_W - 2*MARGIN, h, 28);
    cairo_fill(c);
    cairo_pattern_t *fill = cairo_pattern_create_linear(MARGIN, 0, PAGE_W - MARGIN, 0);
    cairo_pattern_add_color_stop_rgb(fill, 0, 238/255., 249/255., 243/255.);
    cairo_pattern_add_color_stop_rgb(fill, 1, 247/255., 253/255., 250/255.);
    rounded_box(c, MARGIN, y, PAGE_W - 2*MARGIN, h, 28);
    cairo_set_source(c, fill);
    cairo_fill_preserve(c);
    cairo_pattern_destroy(fill);
    color(c, 0xcfe9db);
    cairo_set_line_width(c, 1.2);
    cairo_stroke(c);

    icon_tile(c, 108, cy, 58, GREEN_TILE);
    optimize_icon(c, 108, cy);

    const char *title = "优化加速";
    const char *sub = "清理无用进程、临时日志和缓存垃圾，释放内存";
    if (busy) sub = "正在清理无用进程、临时日志和缓存垃圾…";
    else if (s->optimize_error[0]) sub = s->optimize_error;
    else if (s->optimize_summary[0]) sub = s->optimize_summary;
    else if (searching(s)) sub = "请先完成当前搜索，再使用优化加速";
    label(c, title, 156, cy - 15, 27, true, 0x173d2d);
    label(c, sub, 156, cy + 17, 19, false, 0x5d776a);

    const bool active = enabled || busy;
    const int bx = OPTIMIZE_BTN_X, bw = OPTIMIZE_BTN_W, bh = OPTIMIZE_BTN_H, br = bh / 2;
    const double by = cy - bh / 2.0;
    cairo_set_source_rgba(c, .08, .43, .29, .09);
    rounded_box(c, bx, by + 4, bw, bh, br);
    cairo_fill(c);
    cairo_pattern_t *button_fill = cairo_pattern_create_linear(0, by, 0, by + bh);
    cairo_pattern_add_color_stop_rgb(button_fill, 0, 1, 1, 1);
    cairo_pattern_add_color_stop_rgb(button_fill, 1, 249/255., 253/255., 251/255.);
    rounded_box(c, bx, by, bw, bh, br);
    cairo_set_source(c, button_fill);
    cairo_fill_preserve(c);
    cairo_pattern_destroy(button_fill);
    color(c, active ? 0xbfe3cf : 0xd5ddd9);
    cairo_set_line_width(c, 1.5);
    cairo_stroke(c);

    const char *action = busy ? "优化中…" : s->optimize_done ? "再次优化" : "立即优化";
    int tw = text_width(c, action, 24, true);
    int group = 34 + 12 + tw;
    int left = bx + (bw - group) / 2;
    disc(c, left + 17, cy, 17, active ? 0xe9f7ef : 0xeef1ef);
    double angle = busy ? (double)(now_ms() % 1200) / 1200.0 * tau : 0.0;
    optimize_button_icon(c, left + 17, cy, angle, active ? GREEN_ICON : MUTED);
    label(c, action, left + 34 + 12, cy - 1, 24, true, active ? GREEN_ICON : MUTED);
}

static void status_section(cairo_t *c, const CarPlaySettings *s) {
    label(c, "车机状态", MARGIN, STATE_TITLE_Y, 24, true, SECTION);
    label_right(c, "实时数据 · 2 秒刷新", PAGE_W - MARGIN, STATE_TITLE_Y, 17, false, SECONDARY);
    for (int i = 0; i < 3; ++i) sensor_card(c, s, i);
    optimize_card(c, s);
}

static void draw_toast(cairo_t *c, const CarPlaySettings *s) {
    if (!s->toast[0]) return;
    int tw = text_width(c, s->toast, 20, false);
    int bw = tw + 64;
    if (bw > PAGE_W - 2*MARGIN) bw = PAGE_W - 2*MARGIN;
    const int bh = 56;
    const double x = (PAGE_W - bw) / 2.0, y = PAGE_H - 92.0;
    cairo_set_source_rgba(c, .10, .12, .14, .88);
    rounded_box(c, x, y, bw, bh, 28);
    cairo_fill(c);
    cairo_save(c);
    cairo_rectangle(c, x + 20, y, bw - 40, bh);
    cairo_clip(c);
    label(c, s->toast, (int)(x + 32), (int)(y + bh / 2) - 1, 20, false, 0xffffff);
    cairo_restore(c);
}

static void phone(cairo_t *c, int x, int y, double scale) {
    cairo_save(c);
    cairo_translate(c, x, y);
    cairo_scale(c, scale, scale);
    color(c, BLUE_ICON);
    cairo_set_line_width(c, 3.3);
    carplay_rounded(c, 0, 0, 16, 28, 4.8);
    cairo_stroke(c);
    color(c, BLUE_ICON);
    carplay_rounded(c, 0, -9.6, 6, 2.2, 1.1);
    cairo_fill(c);
    disc(c, 0, 10.2, 1.8, BLUE_ICON);
    cairo_restore(c);
}

static void device_name(cairo_t *c, const PairedDevice *d, int x, int y, int width, bool center) {
    cairo_save(c);
    cairo_rectangle(c, center ? x - width/2 : x, y-20, width, 40);
    cairo_clip(c);
    char name[sizeof d->name + 3];
    strcpy(name, d->name);
    size_t len = strlen(name);
    cairo_select_font_face(c, "Noto Sans CJK SC", CAIRO_FONT_SLANT_NORMAL, CAIRO_FONT_WEIGHT_BOLD);
    cairo_set_font_size(c, 25);
    cairo_text_extents_t ext;
    while (len) {
        cairo_text_extents(c, name, &ext);
        if (ext.width <= width) break;
        do --len; while (len && ((unsigned char)name[len] & 0xc0) == 0x80);
        strcpy(name + len, "…");
    }
    if (center) {
        color(c, INK);
        carplay_label(c, name, x, y, 25, true);
    } else label(c, name, x, y, 25, true, INK);
    cairo_restore(c);
}

static void button(cairo_t *c, int x, int y, int w, int h, const char *title,
                   unsigned bg, unsigned fg, bool enabled) {
    color(c, enabled ? bg : SUBTLE);
    rounded_box(c, x - w/2., y - h/2., w, h, h/2.);
    cairo_fill(c);
    color(c, enabled ? fg : MUTED);
    carplay_label(c, title, x, y - 1, 22, true);
}

static void device_row(cairo_t *c, const CarPlaySettings *s, const PairedDevice *d, int y) {
    const unsigned f = d->flags;
    bool scan = searching(s);
    bool waiting = scan && ((f & DEVICE_CONNECTING) || !strcmp(s->search.requested, d->id));
    bool eligible = scan && can_pair(s, d);
    const char *status = "未连接";
    unsigned tint = 0x9aa3ac;
    if (scan) {
        status = waiting ? "等待 iPhone 确认" : (f & DEVICE_BLOCKED) ? "蓝牙已阻止" :
                 eligible ? "可配对" : "暂不可配对";
        if (waiting) tint = PENDING;
        else if (f & DEVICE_BLOCKED) tint = FAILED;
    } else if (f & DEVICE_ACTIVE) {
        status = "CarPlay 已连接";
        tint = CONNECTED;
    } else if (f & DEVICE_REMOVING) {
        status = "正在取消配对";
        tint = PENDING;
    } else if (f & DEVICE_BLOCKED) {
        status = "蓝牙已阻止";
        tint = FAILED;
    } else if (f & DEVICE_CONNECTING) {
        status = "CarPlay 连接中";
        tint = PENDING;
    } else if (f & DEVICE_CONNECTED) {
        status = "蓝牙已连接";
        tint = 0x4d796d;
    }
    const char *detail = "";
    if (!scan) {
        if (f & DEVICE_ACTIVE) detail = " · 请先结束投屏再取消配对";
        else if (f & (DEVICE_REMOVE_FAILED | DEVICE_CONNECT_FAILED)) {
            detail = f & DEVICE_REMOVE_FAILED ? " · 取消配对失败" : " · CarPlay 连接失败";
            tint = FAILED;
        } else if (!(f & DEVICE_IAP)) detail = " · 无 CarPlay 服务";
    }

    icon_tile(c, 108, y, 52, BLUE_TILE);
    phone(c, 108, y, .95);
    device_name(c, d, 150, y - 11, 470, false);
    disc(c, 154, y + 17, 4, tint);
    char line[160];
    snprintf(line, sizeof line, "%s%s", status, detail);
    cairo_save(c);
    cairo_rectangle(c, 165, y + 2, 640, 30);
    cairo_clip(c);
    label(c, line, 165, y + 15, 18, false, SECONDARY);
    cairo_restore(c);

    if (scan) {
        unsigned bg = waiting ? 0xfff4e3 : eligible ? 0xe9f8f1 : 0xf0f3f5;
        unsigned fg = waiting ? 0xb8730e : eligible ? 0x117440 : MUTED;
        if (f & DEVICE_BLOCKED) { bg = 0xfdeeee; fg = FAILED; }
        pill(c, FORGET_X, y, 136, 42, waiting ? "等待确认" : "配对", bg, fg,
             waiting, PENDING, 18, true);
        return;
    }
    unsigned cbg, cfg;
    bool cdot = false;
    unsigned cdotc = CONNECTED;
    const char *connect = f & DEVICE_ACTIVE ? "已连接" :
                          f & DEVICE_CONNECTING ? "连接中" : "连接";
    if (f & DEVICE_ACTIVE) { cbg = MINT; cfg = 0x127f46; cdot = true; }
    else if (f & DEVICE_CONNECTING) { cbg = 0xfff4e3; cfg = 0xb8730e; }
    else if (can_connect(s, d)) { cbg = 0xe8f6ee; cfg = 0x117440; }
    else { cbg = SUBTLE; cfg = MUTED; }
    pill(c, CONNECT_X, y, 128, 42, connect, cbg, cfg, cdot, cdotc, 18, true);
    bool forget_ok = can_forget(d);
    pill(c, FORGET_X, y, 136, 42, "取消配对", forget_ok ? 0xffeeee : SUBTLE,
         forget_ok ? 0xb52d2d : MUTED, false, 0, 18, false);
}

static void confirm_forget(cairo_t *c, const PairedDevice *d) {
    cairo_set_source_rgba(c, .08, .08, .09, .26);
    cairo_paint(c);
    card_box(c, PAGE_W/2 - 379, PAGE_H/2 - 182, 758, 364, 32);
    label(c, "取消与这台设备的配对？", PAGE_W/2, PAGE_H/2 - 124, 30, true, INK);
    device_name(c, d, PAGE_W/2, PAGE_H/2 - 62, 652, true);
    char address[DEVICE_ID_SIZE];
    strcpy(address, d->id);
    for (char *p = address; *p; ++p) if (*p == '_') *p = ':';
    color(c, SECONDARY);
    carplay_label(c, address, PAGE_W/2, PAGE_H/2 - 20, 20, false);
    color(c, SECONDARY);
    carplay_label(c, "车机会移除此设备，以后连接需要重新配对。", PAGE_W/2, PAGE_H/2 + 25, 22, false);
    button(c, KEEP_X, CONFIRM_Y, 306, 76, "保留配对", SUBTLE, INK, true);
    button(c, CONFIRM_X, CONFIRM_Y, 306, 76, "确认取消配对", 0xc83535, 0xffffff, true);
}

static void begin_advanced_icon(cairo_t *c, int y, bool green) {
    icon_tile(c, 108, y, 52, green ? GREEN_TILE : BLUE_TILE);
    icon_begin(c, 108, y, 38, green ? GREEN_ICON : BLUE_ICON, 2.4);
}

static void wifi_icon(cairo_t *c) {
    cairo_arc(c, 0, 5.45, 5.2, -2.363, -0.779);
    cairo_stroke(c);
    cairo_arc(c, 0, 5.51, 9.2, -2.357, -0.783);
    cairo_stroke(c);
    cairo_arc(c, 0, 5.665, 13.2, -2.342, -0.799);
    cairo_stroke(c);
    disc(c, 0, 4.9, 1.9, BLUE_ICON);
}

static void draw_confirmed_switch(cairo_t *c, int y, const ConfirmedSwitch *control) {
    if (control->state < 0) {
        label_right(c, "不可用", SWITCH_X - 64, y, 18, false, MUTED);
        return;
    }
    if (control->wait_until)
        label_right(c, "切换中", SWITCH_X - 64, y, 18, false, SECONDARY);
    else if (control->error)
        label_right(c, control->error, SWITCH_X - 64, y, 17, false, FAILED);
    draw_switch(c, y, control->state > 0);
}

static void draw_theater(cairo_t *c, const CarPlaySettings *s, int y) {
    begin_advanced_icon(c, y, true);
    carplay_rounded(c, 0, 0, 17, 14.4, 3.2);
    cairo_stroke(c);
    cairo_move_to(c, ix(9.7), iy(8.3));
    cairo_line_to(c, ix(15.2), iy(12));
    cairo_line_to(c, ix(9.7), iy(15.7));
    cairo_close_path(c);
    cairo_fill(c);
    cairo_restore(c);
    label(c, "行车观看剧场", 150, y, 25, true, INK);
    draw_confirmed_switch(c, y, &s->theater);
}

static void draw_megaphone(cairo_t *c, const CarPlaySettings *s, int y) {
    begin_advanced_icon(c, y, false);
    cairo_move_to(c, ix(4), iy(9.8));
    cairo_line_to(c, ix(4), iy(14.2));
    cairo_curve_to(c, ix(4), iy(14.86), ix(4.54), iy(15.4), ix(5.2), iy(15.4));
    cairo_line_to(c, ix(7.4), iy(15.4));
    cairo_line_to(c, ix(15.2), iy(19.5));
    cairo_curve_to(c, ix(15.75), iy(19.82), ix(16.5), iy(19.4), ix(16.5), iy(18.7));
    cairo_line_to(c, ix(16.5), iy(5.3));
    cairo_curve_to(c, ix(16.5), iy(4.6), ix(15.75), iy(4.18), ix(15.2), iy(4.5));
    cairo_line_to(c, ix(7.4), iy(8.6));
    cairo_line_to(c, ix(5.2), iy(8.6));
    cairo_curve_to(c, ix(4.54), iy(8.6), ix(4), iy(9.14), ix(4), iy(9.8));
    cairo_close_path(c);
    cairo_stroke(c);
    cairo_move_to(c, ix(7.6), iy(15.5));
    cairo_line_to(c, ix(7.6), iy(17.9));
    cairo_curve_to(c, ix(7.6), iy(19.0), ix(8.5), iy(19.9), ix(9.6), iy(19.9));
    cairo_line_to(c, ix(10.3), iy(19.9));
    cairo_stroke(c);
    cairo_arc(c, 3.57, 0, 4.2, -0.73, 0.73);
    cairo_stroke(c);
    cairo_restore(c);
    label(c, "行车个性喇叭", 150, y, 25, true, INK);
    draw_confirmed_switch(c, y, &s->megaphone);
}

static void draw_seat(cairo_t *c, const CarPlaySettings *s, int y) {
    begin_advanced_icon(c, y, true);
    cairo_move_to(c, ix(7.8), iy(4.4));
    cairo_curve_to(c, ix(9.1), iy(4.2), ix(10.4), iy(5.4), ix(9.9), iy(6.8));
    cairo_line_to(c, ix(8.9), iy(13.0));
    cairo_line_to(c, ix(14.1), iy(13.0));
    cairo_curve_to(c, ix(15.5), iy(13.0), ix(16.6), iy(14.1), ix(16.6), iy(15.5));
    cairo_line_to(c, ix(16.6), iy(17.3));
    cairo_line_to(c, ix(9.6), iy(17.3));
    cairo_curve_to(c, ix(8.0), iy(17.3), ix(6.9), iy(16.2), ix(7.2), iy(15.0));
    cairo_line_to(c, ix(5.6), iy(7.0));
    cairo_curve_to(c, ix(5.4), iy(5.4), ix(6.4), iy(4.3), ix(7.8), iy(4.4));
    cairo_close_path(c);
    cairo_stroke(c);
    cairo_move_to(c, ix(5.8), iy(20.2));
    cairo_line_to(c, ix(16.4), iy(20.2));
    cairo_stroke(c);
    cairo_set_line_width(c, 2.0);
    cairo_move_to(c, ix(20.2), iy(7.6));
    cairo_line_to(c, ix(20.2), iy(16.4));
    cairo_move_to(c, ix(18.4), iy(9.4));
    cairo_line_to(c, ix(20.2), iy(7.6));
    cairo_line_to(c, ix(22.0), iy(9.4));
    cairo_move_to(c, ix(18.4), iy(14.6));
    cairo_line_to(c, ix(20.2), iy(16.4));
    cairo_line_to(c, ix(22.0), iy(14.6));
    cairo_stroke(c);
    cairo_restore(c);
    label(c, "座椅调节功能", 150, y, 25, true, INK);
    draw_confirmed_switch(c, y, &s->seat);
}

static void draw_va_block(cairo_t *c, const CarPlaySettings *s, int y) {
    begin_advanced_icon(c, y, false);
    cairo_move_to(c, ix(12), iy(3.5));
    cairo_line_to(c, ix(19.2), iy(6.2));
    cairo_line_to(c, ix(19.2), iy(11.7));
    cairo_curve_to(c, ix(19.2), iy(16.0), ix(16.3), iy(19.0), ix(12), iy(20.6));
    cairo_curve_to(c, ix(7.7), iy(19.0), ix(4.8), iy(16.0), ix(4.8), iy(11.7));
    cairo_line_to(c, ix(4.8), iy(6.2));
    cairo_close_path(c);
    cairo_stroke(c);
    cairo_move_to(c, ix(5.5), iy(20.2));
    cairo_line_to(c, ix(18.5), iy(3.8));
    cairo_stroke(c);
    cairo_restore(c);
    label(c, "屏蔽 OTA 更新", 150, y, 25, true, INK);
    draw_confirmed_switch(c, y, &s->va_block);
}

static void hotspot_detail(cairo_t *c, int y, const char *title, const char *value) {
    label(c, title, 150, y, 17, false, SECONDARY);
    cairo_select_font_face(c, "Noto Sans CJK SC", CAIRO_FONT_SLANT_NORMAL, CAIRO_FONT_WEIGHT_NORMAL);
    cairo_set_font_size(c, 17);
    cairo_text_extents_t ext;
    cairo_text_extents(c, value, &ext);
    double width = ext.x_bearing + ext.width;
    double room = PAGE_W - 84 - 260;
    cairo_save(c);
    cairo_translate(c, 260, y);
    if (width > room) cairo_scale(c, room / width, 1);
    label(c, value, 0, 0, 17, false, INK);
    cairo_restore(c);
}

static void draw_sim_share(cairo_t *c, const CarPlaySettings *s, int y) {
    begin_advanced_icon(c, y, false);
    wifi_icon(c);
    cairo_restore(c);
    label(c, "热点共享 SIM 流量", 150, y - 12, 25, true, INK);
    label(c, "连接热点的设备上网时会消耗车载流量", 150, y + 14, 18, false, SECONDARY);
    if (hotspot_info_height(s)) {
        hotspot_detail(c, y + 51, "热点名称", s->hotspot_info.value.ssid);
        hotspot_detail(c, y + 82, "热点密码", s->hotspot_info.value.password);
    }
    draw_confirmed_switch(c, y, &s->sim_share);
    if (s->sim_share.wait_until || s->sim_share.error) return;
    const char *status = NULL;
    unsigned tint = PENDING;
    switch (s->sim_share.state) {
    case SIM_SHARE_WAIT_AP: status = "等待热点"; break;
    case SIM_SHARE_WAIT_CELL: status = "等待蜂窝网络"; break;
    case SIM_SHARE_ACTIVE: status = "共享中"; tint = CONNECTED; break;
    case SIM_SHARE_ERROR: status = "配置异常"; tint = FAILED; break;
    default: break;
    }
    if (!status) return;
    int w = text_width(c, status, 18, false);
    disc(c, SWITCH_X - 74 - w, y, 4, tint);
    label(c, status, SWITCH_X - 64 - w, y, 18, false, tint == FAILED ? FAILED : SECONDARY);
}

static void draw_auto_restore(cairo_t *c, const CarPlaySettings *s, int y) {
    begin_advanced_icon(c, y, true);
    carplay_rounded(c, ix(9.4), iy(9.5), 11.8, 9.8, 2.6);
    cairo_stroke(c);
    color(c, GREEN_TILE);
    carplay_rounded(c, ix(14.6), iy(14.6), 11.8, 10, 2.6);
    cairo_fill(c);
    color(c, GREEN_ICON);
    carplay_rounded(c, ix(14.6), iy(14.6), 11.8, 10, 2.6);
    cairo_stroke(c);
    cairo_move_to(c, ix(12.2), iy(14.6));
    cairo_line_to(c, ix(16.8), iy(14.6));
    cairo_move_to(c, ix(15.0), iy(12.8));
    cairo_line_to(c, ix(16.8), iy(14.6));
    cairo_line_to(c, ix(15.0), iy(16.4));
    cairo_stroke(c);
    cairo_restore(c);
    label(c, "上车自动恢复窗口", 150, y, 25, true, INK);
    draw_switch(c, y, s->auto_restore);
}

static void step_button(cairo_t *c, int x, int y, bool plus, bool enabled) {
    disc(c, x, y, DELAY_RADIUS, enabled ? 0xe8f7ee : 0xf1f3f4);
    color(c, enabled ? GREEN_ICON : MUTED);
    cairo_set_line_width(c, 3);
    cairo_move_to(c, x - 9, y);
    cairo_line_to(c, x + 9, y);
    if (plus) {
        cairo_move_to(c, x, y - 9);
        cairo_line_to(c, x, y + 9);
    }
    cairo_stroke(c);
}

static void draw_nav_volume(cairo_t *c, const CarPlaySettings *s, int y) {
    begin_advanced_icon(c, y, false);
    cairo_move_to(c, ix(4), iy(9.4));
    cairo_line_to(c, ix(6.5), iy(9.4));
    cairo_line_to(c, ix(11), iy(5.9));
    cairo_line_to(c, ix(11), iy(18.1));
    cairo_line_to(c, ix(6.5), iy(14.6));
    cairo_line_to(c, ix(4), iy(14.6));
    cairo_line_to(c, ix(3), iy(13.6));
    cairo_line_to(c, ix(3), iy(10.4));
    cairo_close_path(c);
    cairo_stroke(c);
    cairo_arc(c, ix(11.526), iy(12), 4.3, -0.74, 0.74);
    cairo_stroke(c);
    cairo_arc(c, ix(11.677), iy(12), 7.8, -0.747, 0.747);
    cairo_stroke(c);
    cairo_restore(c);
    label(c, "导航音量", 150, y, 25, true, INK);
    const unsigned volume = nav_volume_value(s);
    step_button(c, NAV_X - NAV_STEP, y, false, volume > ALLPLAY_NAV_VOLUME_MIN);
    step_button(c, NAV_X + NAV_STEP, y, true, volume < ALLPLAY_NAV_VOLUME_MAX);
    char percent[16];
    snprintf(percent, sizeof percent, "%u%%", volume);
    color(c, INK);
    carplay_label(c, percent, NAV_X, y - 1, 26, true);
}

static void draw_restore_delay(cairo_t *c, const CarPlaySettings *s, int y) {
    begin_advanced_icon(c, y, false);
    cairo_move_to(c, ix(4), iy(8.2));
    cairo_line_to(c, ix(4), iy(6));
    cairo_curve_to(c, ix(4), iy(4.9), ix(4.9), iy(4), ix(6), iy(4));
    cairo_line_to(c, ix(8.2), iy(4));
    cairo_move_to(c, ix(15.8), iy(4));
    cairo_line_to(c, ix(18), iy(4));
    cairo_curve_to(c, ix(19.1), iy(4), ix(20), iy(4.9), ix(20), iy(6));
    cairo_line_to(c, ix(20), iy(8.2));
    cairo_move_to(c, ix(20), iy(15.8));
    cairo_line_to(c, ix(20), iy(18));
    cairo_curve_to(c, ix(20), iy(19.1), ix(19.1), iy(20), ix(18), iy(20));
    cairo_line_to(c, ix(15.8), iy(20));
    cairo_move_to(c, ix(8.2), iy(20));
    cairo_line_to(c, ix(6), iy(20));
    cairo_curve_to(c, ix(4.9), iy(20), ix(4), iy(19.1), ix(4), iy(18));
    cairo_line_to(c, ix(4), iy(15.8));
    cairo_stroke(c);
    cairo_arc(c, 0, 0, 5, 0, tau);
    cairo_stroke(c);
    cairo_move_to(c, 0, -2.6);
    cairo_line_to(c, 0, 0);
    cairo_line_to(c, 1.9, 1.3);
    cairo_stroke(c);
    cairo_restore(c);
    label(c, "恢复全屏延时", 150, y, 25, true, INK);
    step_button(c, DELAY_X - DELAY_STEP, y, false, s->restore_seconds > ALLPLAY_RESTORE_MIN_SECONDS);
    step_button(c, DELAY_X + DELAY_STEP, y, true, s->restore_seconds < ALLPLAY_RESTORE_MAX_SECONDS);
    char seconds[24];
    snprintf(seconds, sizeof seconds, "%u 秒", s->restore_seconds);
    color(c, INK);
    carplay_label(c, seconds, DELAY_X, y - 1, 26, true);
}

static void draw_qt_patch(cairo_t *c, const CarPlaySettings *s, int y) {
    begin_advanced_icon(c, y, false);
    cairo_arc(c, 0, 0, 9, tau/2, 5.442);
    cairo_line_to(c, ix(21), iy(8));
    cairo_stroke(c);
    cairo_move_to(c, ix(21), iy(3));
    cairo_line_to(c, ix(21), iy(8));
    cairo_line_to(c, ix(16), iy(8));
    cairo_stroke(c);
    cairo_arc(c, 0, 0, 9, 0, 2.30);
    cairo_line_to(c, ix(3), iy(16));
    cairo_stroke(c);
    cairo_move_to(c, ix(3), iy(21));
    cairo_line_to(c, ix(3), iy(16));
    cairo_line_to(c, ix(8), iy(16));
    cairo_stroke(c);
    cairo_restore(c);
    label(c, "QtCar 防重启补丁", 150, y - 12, 25, true, INK);
    label(c, "模块上电不再重启，可手动重启刷新配置", 150, y + 14, 18, false, SECONDARY);

    if (s->qt_patch.state < 0) {
        label_right(c, "不可用", SWITCH_X - 64, y, 18, false, MUTED);
        return;
    }

    const int bx = QT_RESTART_X, bw = QT_RESTART_W, bh = QT_RESTART_H, br = bh / 2;
    const double by = y - bh / 2.;
    const bool armed = s->qt_restart_armed;
    cairo_set_source_rgba(c, .08, .43, .29, armed ? .16 : .09);
    rounded_box(c, bx, by + 4, bw, bh, br);
    cairo_fill(c);
    if (armed) {
        color(c, 0x15a35e);
        rounded_box(c, bx, by, bw, bh, br);
        cairo_fill_preserve(c);
        color(c, 0x0f7d46);
        cairo_set_line_width(c, 1.5);
        cairo_stroke(c);
    } else {
        cairo_pattern_t *fill = cairo_pattern_create_linear(0, by, 0, by + bh);
        cairo_pattern_add_color_stop_rgb(fill, 0, 1, 1, 1);
        cairo_pattern_add_color_stop_rgb(fill, 1, 249/255., 253/255., 251/255.);
        rounded_box(c, bx, by, bw, bh, br);
        cairo_set_source(c, fill);
        cairo_fill_preserve(c);
        cairo_pattern_destroy(fill);
        color(c, 0xbfe3cf);
        cairo_set_line_width(c, 1.5);
        cairo_stroke(c);
    }
    const char *action = armed ? "再点一次确认" : "重启 QtCar";
    int tw = text_width(c, action, 20, true);
    int group = 30 + 9 + tw;
    int left = bx + (bw - group) / 2;
    disc(c, left + 15, y, 15, armed ? SURFACE : 0xe3f5eb);
    repair_refresh_size(c, left + 15, y, 18);
    label(c, action, left + 30 + 9, y - 1, 20, true, armed ? SURFACE : GREEN_ICON);

    if (s->qt_patch.wait_until)
        label_right(c, "切换中", QT_RESTART_X - 14, y, 18, false, SECONDARY);
    else if (s->qt_patch.error)
        label_right(c, s->qt_patch.error, QT_RESTART_X - 14, y, 17, false, FAILED);
    draw_switch(c, y, s->qt_patch.state > 0);
}

static void draw_service_mode(cairo_t *c, const CarPlaySettings *s, int y) {
    icon_tile(c, 108, y, 52, GREEN_TILE);
    icon_begin(c, 108, y, 36, GREEN_ICON, 2.4);
    cairo_move_to(c, ix(14.7), iy(6.3));
    cairo_curve_to(c, ix(15.25), iy(6.5), ix(15.25), iy(7.5), ix(14.7), iy(7.7));
    cairo_line_to(c, ix(16.3), iy(9.3));
    cairo_curve_to(c, ix(16.5), iy(9.85), ix(17.5), iy(9.85), ix(17.7), iy(9.3));
    cairo_line_to(c, ix(21.47), iy(5.53));
    cairo_arc(c, ix(16.0), iy(8.0), 6.0, -0.424, 1.996);
    cairo_line_to(c, ix(6.62), iy(20.38));
    cairo_arc(c, ix(5.12), iy(18.88), 2.12, 0.785, 3.927);
    cairo_line_to(c, ix(10.53), iy(10.47));
    cairo_arc(c, ix(16.0), iy(8.0), 6.0, 2.717, 5.135);
    cairo_line_to(c, ix(14.7), iy(6.3));
    cairo_close_path(c);
    cairo_stroke(c);
    cairo_restore(c);

    const bool armed = s->service_armed && !s->service_pending;
    const bool notice = !armed && s->service_notice && s->service_notice[0];
    label(c, "维修模式", 150, notice ? y - 12 : y, 25, true, INK);
    if (notice) {
        unsigned rgb = s->service_pending ? SECONDARY :
                       !strcmp(s->service_notice, "已进入维修模式") ? GREEN : FAILED;
        label(c, s->service_notice, 150, y + 14, 17, false, rgb);
    }

    const bool disabled = s->service_pending;
    const double bx = SERVICE_BTN_X - SERVICE_BTN_W / 2.0;
    const double by = y - SERVICE_BTN_H / 2.0;
    const double br = SERVICE_BTN_H / 2.0;
    if (armed) {
        cairo_set_source_rgba(c, .08, .43, .29, .16);
        rounded_box(c, bx, by + 3, SERVICE_BTN_W, SERVICE_BTN_H, br);
        cairo_fill(c);
        cairo_pattern_t *fill = cairo_pattern_create_linear(0, by, 0, by + SERVICE_BTN_H);
        cairo_pattern_add_color_stop_rgb(fill, 0, 29/255., 172/255., 103/255.);
        cairo_pattern_add_color_stop_rgb(fill, 1, 18/255., 136/255., 80/255.);
        rounded_box(c, bx, by, SERVICE_BTN_W, SERVICE_BTN_H, br);
        cairo_set_source(c, fill);
        cairo_fill_preserve(c);
        cairo_pattern_destroy(fill);
        color(c, 0x0d6b3c);
        cairo_set_line_width(c, 1.3);
        cairo_stroke(c);
    } else if (disabled) {
        color(c, 0xf1f3f4);
        rounded_box(c, bx, by, SERVICE_BTN_W, SERVICE_BTN_H, br);
        cairo_fill_preserve(c);
        color(c, 0xe2e7ea);
        cairo_set_line_width(c, 1.2);
        cairo_stroke(c);
    } else {
        cairo_set_source_rgba(c, .08, .43, .29, .09);
        rounded_box(c, bx, by + 3, SERVICE_BTN_W, SERVICE_BTN_H, br);
        cairo_fill(c);
        cairo_pattern_t *fill = cairo_pattern_create_linear(0, by, 0, by + SERVICE_BTN_H);
        cairo_pattern_add_color_stop_rgb(fill, 0, 1, 1, 1);
        cairo_pattern_add_color_stop_rgb(fill, 0.55, 247/255., 253/255., 250/255.);
        cairo_pattern_add_color_stop_rgb(fill, 1, 232/255., 247/255., 238/255.);
        rounded_box(c, bx, by, SERVICE_BTN_W, SERVICE_BTN_H, br);
        cairo_set_source(c, fill);
        cairo_fill_preserve(c);
        cairo_pattern_destroy(fill);
        color(c, 0xbfe3cf);
        cairo_set_line_width(c, 1.5);
        cairo_stroke(c);
    }
    const unsigned fg = armed ? SURFACE : disabled ? MUTED : GREEN_ICON;
    const char *text = armed ? "确认进入" : disabled ? "进入中" : "进入";
    int tw = text_width(c, text, 23, true);
    if (armed) {
        label(c, text, SERVICE_BTN_X - tw / 2, y - 1, 23, true, fg);
    } else {
        int group = 26 + 7 + tw;
        int left = (int)(bx + (SERVICE_BTN_W - group) / 2.0);
        disc(c, left + 13, y, 13, disabled ? 0xeef1ef : 0xe3f5eb);
        icon_begin(c, left + 13, y, 16, fg, 2.7);
        cairo_move_to(c, ix(9), iy(5));
        cairo_line_to(c, ix(16), iy(12));
        cairo_line_to(c, ix(9), iy(19));
        cairo_stroke(c);
        cairo_restore(c);
        label(c, text, left + 26 + 7, y - 1, 23, true, fg);
    }
}

static void advanced_settings(cairo_t *c, const CarPlaySettings *s) {
    int top = advanced_top(s), height = advanced_height(s);
    label(c, "高级功能", MARGIN, top - 22, 24, true, SECTION);
    card_box(c, MARGIN, top, PAGE_W - 2*MARGIN, height, 24);
    int row = top;
    if (s->native) {
        draw_nav_volume(c, s, row + ADVANCED_ROW_H/2);
        row += ADVANCED_ROW_H;
        divider(c, row);
        draw_theater(c, s, row + ADVANCED_ROW_H/2);
        row += ADVANCED_ROW_H;
        divider(c, row);
        draw_megaphone(c, s, row + ADVANCED_ROW_H/2);
        row += ADVANCED_ROW_H;
        divider(c, row);
        draw_seat(c, s, row + ADVANCED_ROW_H/2);
        row += ADVANCED_ROW_H;
        divider(c, row);
    }
    draw_va_block(c, s, row + ADVANCED_ROW_H/2);
    row += ADVANCED_ROW_H;
    divider(c, row);
    draw_sim_share(c, s, row + ADVANCED_ROW_H/2);
    if (!s->native) return;
    row += ADVANCED_ROW_H + hotspot_info_height(s);
    divider(c, row);
    draw_auto_restore(c, s, row + ADVANCED_ROW_H/2);
    row += ADVANCED_ROW_H;
    divider(c, row);
    draw_restore_delay(c, s, row + ADVANCED_ROW_H/2);
    row += ADVANCED_ROW_H;
    divider(c, row);
    draw_qt_patch(c, s, row + ADVANCED_ROW_H/2);
    row += ADVANCED_ROW_H;
    divider(c, row);
    draw_service_mode(c, s, row + ADVANCED_ROW_H/2);
}

static void confirm_service_mode(cairo_t *c) {
    cairo_set_source_rgba(c, 16/255., 24/255., 32/255., .38);
    cairo_paint(c);
    card_box(c, SERVICE_CARD_X, SERVICE_CARD_Y, SERVICE_CARD_W, SERVICE_CARD_H, 30);
    label_center(c, "进入维修模式", PAGE_W/2, SERVICE_CARD_Y + 50, 30, true, INK);
    label_center(c, "车辆会切换到维修模式界面，部分功能暂时不可用。",
                 PAGE_W/2, SERVICE_CARD_Y + 100, 20, false, SECONDARY);
    const int box_x = PAGE_W/2 - 250, box_y = SERVICE_CARD_Y + 134;
    color(c, 0xf1f8f4);
    rounded_box(c, box_x, box_y, 500, 118, 18);
    cairo_fill(c);
    label(c, "仅限车辆停稳并挂入 P 挡时执行", box_x + 34, box_y + 40, 20, true, 0x2d5743);
    label(c, "请确认当前处于驻车状态，避免在行驶中操作", box_x + 34, box_y + 78, 19, false, 0x48685a);
    button(c, SERVICE_CANCEL_X, SERVICE_BTN_Y, SERVICE_CANCEL_W, SERVICE_BTN_H,
           "取消", 0xedf0f4, 0x67737f, true);
    button(c, SERVICE_CONFIRM_X, SERVICE_BTN_Y, SERVICE_CONFIRM_W, SERVICE_BTN_H,
           "确认进入", 0x15a35e, SURFACE, true);
}

static void devices(cairo_t *c, const CarPlaySettings *s) {
    const PairedDevices *list = visible_devices(s);
    bool scan = searching(s);
    bool failed = scan && !s->search.wait_until && !list->ready && !list->count;
    bool waiting = scan && !failed && (s->search.requested[0] || (!list->ready && list->count));
    label(c, scan ? "搜索新手机" : "已配对的设备", MARGIN, DEVICES_Y, 24, true, SECTION);
    const char *hint = s->notice;
    if (scan) {
        if (!hint) hint = waiting ? "等待 iPhone 确认" : failed ? "请返回后重试" : "搜索最长约 90 秒";
        pill(c, SEARCH_X, DEVICES_Y, SEARCH_W, 36, waiting || failed ? "返回列表" : "取消搜索",
             SUBTLE, INK, false, 0, 16, true);
        color(c, SECONDARY);
        carplay_label(c, waiting ? "请在 iPhone 上确认配对并允许 CarPlay。返回列表不会取消已发起的配对。" :
                      "让 iPhone 停留在「设置 → 蓝牙」页面。在车机上点「配对」，不要在手机上点车机。",
                      PAGE_W/2, PAGE_H - 34, 19, false);
    } else {
        if (can_discover(s))
            pill(c, SEARCH_X, DEVICES_Y, SEARCH_W, 36, "配对新手机", 0x117440, SURFACE,
                 false, 0, 16, true);
        else
            pill(c, SEARCH_X, DEVICES_Y, SEARCH_W, 36, "配对新手机", 0xe6ebef, 0x969fa8,
                 false, 0, 16, true);
        if (!hint && list->count && (!s->bluetooth.on || !s->hotspot.on))
            hint = "请打开蓝牙和热点后连接";
        else if (!hint && list->count && !list->ready)
            hint = "当前无法发起新连接";
    }
    if (hint) label_right(c, hint, SEARCH_X - SEARCH_W/2 - 18, DEVICES_Y, 18, false, SECONDARY);
    if (pages(s) > 1) {
        char index[48];
        snprintf(index, sizeof index, "%zu / %zu", s->page + 1, pages(s));
        arrow(c, PREVIOUS_X, DEVICES_Y, -12, s->page > 0);
        arrow(c, NEXT_X, DEVICES_Y, 12, s->page + 1 < pages(s));
        color(c, SECONDARY);
        carplay_label(c, index, (PREVIOUS_X + NEXT_X)/2, DEVICES_Y, 19, false);
    }
    size_t first = s->page * SETTINGS_ROWS;
    int rows = device_rows(s);
    int center = PAGE_W/2, y = LIST_Y + rows * DEVICE_ROW_H/2;
    card_box(c, MARGIN, LIST_Y, PAGE_W - 2*MARGIN, rows * DEVICE_ROW_H, 22);
    if (!list->count) {
        disc(c, center, y-34, 48, BLUE_TILE);
        phone(c, center, y-34, 1.6);
        color(c, SECTION);
        const char *title = s->devices_available ? "暂无已配对设备" : "暂时无法读取设备列表";
        const char *detail = can_discover(s) ? "点击「配对新手机」开始搜索" :
                             "请确认 CarPlay 蓝牙已开启，稍后重试";
        if (scan) {
            title = failed ? (s->search.requested[0] ? "配对未成功" : "无法开始搜索") :
                    s->search.wait_until ? "正在启动搜索" : "正在搜索附近的手机";
            detail = failed ? "请返回列表后重新搜索" : "找到手机后，请核对设备名称和地址尾号";
        }
        carplay_label(c, title, center, y+45, 25, false);
        color(c, SECONDARY);
        carplay_label(c, detail, center, y+89, 20, false);
        return;
    }
    for (int i = 0; i < rows; ++i) {
        int top = LIST_Y + i * DEVICE_ROW_H;
        if (i) divider_at(c, 150, PAGE_W - 84, top);
        device_row(c, s, &list->items[first + i], top + DEVICE_ROW_H/2);
    }
}

static void settings_body(cairo_t *c, const CarPlaySettings *s) {
    status_section(c, s);
    label(c, "无线连接", MARGIN, WIRE_TITLE_Y, 24, true, SECTION);
    if (s->mfi_missing)
        label_right(c, "缺少 MFi 认证", PAGE_W - MARGIN, WIRE_TITLE_Y, 18, false, FAILED);
    else {
        char count[32];
        int on = (s->bluetooth.on ? 1 : 0) + (s->hotspot.on ? 1 : 0);
        snprintf(count, sizeof count, "%d 项已开启", on);
        label_right(c, count, PAGE_W - MARGIN, WIRE_TITLE_Y, 17, false, on ? 0x189652 : MUTED);
    }
    card_box(c, MARGIN, WIRE_TOP, PAGE_W - 2*MARGIN, 2*ROW_H, 26);
    divider_at(c, 160, PAGE_W - 84, WIRE_TOP + ROW_H);
    wireless_row(c, true, s);
    wireless_row(c, false, s);

    repair_card(c, s);
    devices(c, s);
    if (!searching(s)) advanced_settings(c, s);
}

void settings_discard_cache(CarPlaySettings *s) {
    if (s->body_cache) {
        cairo_surface_destroy(s->body_cache);
        s->body_cache = NULL;
    }
    s->body_cache_w = s->body_cache_h = s->body_cache_bottom = 0;
    s->body_cache_scale = 0;
}

static void settings_build_cache(CarPlaySettings *s, double scale, int bottom) {
    settings_discard_cache(s);
    int cw = (int)(PAGE_W * scale + 0.999999);
    int ch = (int)(bottom * scale + 0.999999);
    if (cw <= 0 || ch <= 0) return;
    cairo_surface_t *surface = cairo_image_surface_create(CAIRO_FORMAT_ARGB32, cw, ch);
    if (cairo_surface_status(surface) != CAIRO_STATUS_SUCCESS) {
        cairo_surface_destroy(surface);
        return;
    }
    cairo_t *cc = cairo_create(surface);
    if (cairo_status(cc) != CAIRO_STATUS_SUCCESS) {
        cairo_destroy(cc);
        cairo_surface_destroy(surface);
        return;
    }
    cairo_set_line_cap(cc, CAIRO_LINE_CAP_ROUND);
    cairo_set_line_join(cc, CAIRO_LINE_JOIN_ROUND);
    cairo_scale(cc, scale, scale);
    settings_body(cc, s);
    cairo_destroy(cc);
    s->body_cache = surface;
    s->body_cache_w = cw;
    s->body_cache_h = ch;
    s->body_cache_bottom = bottom;
    s->body_cache_scale = scale;
}

void settings_page_metrics(int w, int h, double *scale_out, double *x_out,
                           double *y_out, double *body_out) {
    double scale = page_scale(w, h);
    if (scale_out) *scale_out = scale;
    if (x_out) *x_out = (w - PAGE_W*scale)/2.0;
    if (y_out) *y_out = (h - PAGE_H*scale)/2.0;
    if (body_out) *body_out = (h/scale + PAGE_H)/2.0 - HEADER_H;
}

int settings_page_width(void) { return PAGE_W; }
int settings_body_extent(const CarPlaySettings *s) { return body_bottom(s); }
int settings_body_clip_top(int w, int h) {
    double scale = page_scale(w, h);
    double ty = (h - PAGE_H*scale)/2.0;
    return (int)(ty + HEADER_H*scale + 0.5);
}

static void settings_header(cairo_t *c, const CarPlaySettings *s) {
    cairo_set_source_rgba(c, .07, .13, .18, .06);
    cairo_arc(c, BACK_X, BACK_Y + 3, 32, 0, tau);
    cairo_fill(c);
    disc(c, BACK_X, BACK_Y, 32, SURFACE);
    arrow(c, BACK_X + 1, BACK_Y, -13, true);
    label(c, "CarPlay 设置", 136, BACK_Y - 1, 37, true, INK);

    bool ready = s->bluetooth.on && s->hotspot.on && !s->bluetooth.unknown &&
                 !s->hotspot.unknown && s->radios.hci != HCI_MISSING &&
                 s->radios.wifi != WIFI_MISSING;
    pill(c, 1068, BACK_Y, 112, 34, ready ? "连接正常" : "连接异常",
         ready ? 0xe7f7ee : 0xfdeeee, ready ? 0x148249 : FAILED,
         true, ready ? 0x1aa85c : FAILED, 17, false);
}

void settings_draw_backdrop(cairo_t *c, const CarPlaySettings *s, int w, int h) {
    cairo_set_line_cap(c, CAIRO_LINE_CAP_ROUND);
    cairo_set_line_join(c, CAIRO_LINE_JOIN_ROUND);
    if (!s->open) return;
    cairo_pattern_t *bg = cairo_pattern_create_linear(0, 0, 0, PAGE_H);
    cairo_pattern_add_color_stop_rgb(bg, 0, 250/255., 251/255., 252/255.);
    cairo_pattern_add_color_stop_rgb(bg, 1, 239/255., 242/255., 245/255.);
    cairo_set_source(c, bg);
    cairo_paint(c);
    cairo_pattern_destroy(bg);

    double scale = page_scale(w, h);
    cairo_translate(c, (w - PAGE_W*scale)/2, (h - PAGE_H*scale)/2);
    cairo_scale(c, scale, scale);
    settings_header(c, s);
}

void settings_draw_body_scaled(cairo_t *c, const CarPlaySettings *s, double scale) {
    cairo_set_line_cap(c, CAIRO_LINE_CAP_ROUND);
    cairo_set_line_join(c, CAIRO_LINE_JOIN_ROUND);
    cairo_scale(c, scale, scale);
    settings_body(c, s);
}

static void settings_overlay_logical(cairo_t *c, const CarPlaySettings *s,
                                     int w, int h, double scale, double body) {
    int limit = scroll_limit(s, w, h);
    if (limit) {
        double track = body - 32;
        double thumb = track * body / (body + limit / scale);
        double top = HEADER_H + 16 + (track - thumb) * s->scroll_y / limit;
        color(c, 0xc7c9cd);
        rounded_box(c, PAGE_W - MARGIN/2, top, 6, thumb, 3);
        cairo_fill(c);
    }
    draw_toast(c, s);
    const PairedDevice *d = confirmation(s);
    if (s->confirm_service) confirm_service_mode(c);
    else if (d) confirm_forget(c, d);
}

void settings_draw_overlay(cairo_t *c, const CarPlaySettings *s, int w, int h) {
    if (!s->open) return;
    cairo_set_line_cap(c, CAIRO_LINE_CAP_ROUND);
    cairo_set_line_join(c, CAIRO_LINE_JOIN_ROUND);
    double scale = page_scale(w, h);
    cairo_save(c);
    cairo_translate(c, (w - PAGE_W*scale)/2, (h - PAGE_H*scale)/2);
    cairo_scale(c, scale, scale);
    double body = (h/scale + PAGE_H)/2 - HEADER_H;
    settings_overlay_logical(c, s, w, h, scale, body);
    cairo_restore(c);
}

void settings_draw(cairo_t *c, CarPlaySettings *s, int w, int h) {
    cairo_set_line_cap(c, CAIRO_LINE_CAP_ROUND);
    cairo_set_line_join(c, CAIRO_LINE_JOIN_ROUND);
    if (!s->open) {
        cairo_set_operator(c, CAIRO_OPERATOR_CLEAR);
        cairo_paint(c);
        cairo_set_operator(c, CAIRO_OPERATOR_OVER);
        if (s->status_page) {
            toolbar(c, s);
            return;
        }
        cairo_push_group(c);
        toolbar(c, s);
        cairo_pattern_t *glyphs = cairo_pop_group(c);
        cairo_save(c);
        cairo_translate(c, 0, 1.5);
        cairo_set_source_rgba(c, 0, 0, 0, .48);
        cairo_mask(c, glyphs);
        cairo_restore(c);
        cairo_set_source(c, glyphs);
        cairo_paint(c);
        cairo_pattern_destroy(glyphs);
        return;
    }
    cairo_pattern_t *bg = cairo_pattern_create_linear(0, 0, 0, PAGE_H);
    cairo_pattern_add_color_stop_rgb(bg, 0, 250/255., 251/255., 252/255.);
    cairo_pattern_add_color_stop_rgb(bg, 1, 239/255., 242/255., 245/255.);
    cairo_set_source(c, bg);
    cairo_paint(c);
    cairo_pattern_destroy(bg);

    double scale = page_scale(w, h);
    cairo_translate(c, (w - PAGE_W*scale)/2, (h - PAGE_H*scale)/2);
    cairo_scale(c, scale, scale);
    settings_header(c, s);

    double body = (h / scale + PAGE_H) / 2 - HEADER_H;
    const int bottom = body_bottom(s);
    if (!s->body_cache || s->body_cache_bottom != bottom || s->body_cache_scale != scale)
        settings_build_cache(s, scale, bottom);
    cairo_save(c);
    cairo_rectangle(c, 0, HEADER_H, PAGE_W, body);
    cairo_clip(c);
    cairo_translate(c, 0, -s->scroll_y / scale);
    if (s->body_cache) {
        // The body is cached at output pixel scale; draw it 1:1 while the
        // surrounding transform maps logical page coordinates to pixels.
        cairo_save(c);
        cairo_scale(c, 1.0 / scale, 1.0 / scale);
        cairo_set_source_surface(c, s->body_cache, 0, 0);
        cairo_pattern_set_filter(cairo_get_source(c), CAIRO_FILTER_NEAREST);
        cairo_paint(c);
        cairo_restore(c);
    } else {
        settings_body(c, s);
    }
    cairo_restore(c);

    settings_overlay_logical(c, s, w, h, scale, body);
}
