// allplay-rootd: privileged backend for the CarPlay settings page.
//
// carplay-view runs as the unprivileged car user.  It sends one datagram per
// switch change to /run/allplay-rootd.sock; this daemon (started as root by
// restart_media.sh) manages Bluetooth advertising, Wi-Fi SoftAP, optional
// cellular sharing and a single-host resolution override.
//
// CarPlay Bluetooth advertising is the sequence verified on 200.11:
//   1. select and power a BR/EDR controller and clear BlueZ's 180-second discoverable timeout
//   2. register profiles, pairing agent and native incoming phone mode
//   3. add the two CarPlay/iAP2 UUIDs through the kernel mgmt control channel
//      (this is what puts them in the classic Bluetooth EIR)
//   4. make the adapter discoverable and pairable
// Off removes the two UUIDs and restores the scan settings we changed.
//
// The hotspot switch calls qcar-connman's ToggleSap on /ConnmanDbus.  It waits
// for SapEnabled and, like the proven manual sequence, retries false -> true
// when the first true did not actually start beaconing.
#define _GNU_SOURCE
#include "carplay_log.h"
#include "rootd_adapter.h"
#include "rootd_bluetooth.h"
#include "rootd_iap2.h"
#include "rootd_pairing.h"
#include "rootd_profile.h"
#include "rootd_reconnect.h"
#include "rootd_state.h"
#include "rootd_wifi.h"
#include "rootd_firewall.h"
#include "rootd_sim_share.h"
#include "rootd_prefs.h"
#include "hotspot_info.h"
#include "rootd_control.h"
#include "rootd_discovery.h"
#include "rootd_domain.h"
#include "rootd_input_peers.h"
#include "rootd_restore.h"
#include "rootd_video.h"
#include "rootd_theater.h"
#include "rootd_megaphone.h"
#include "rootd_seat.h"
#include "rootd_service_mode.h"
#include "rootd_optimize.h"
#include "rootd_qt_patch.h"
#include "rootd_phones.h"
#include <sys/eventfd.h>
#include <dbus/dbus.h>
#include <openssl/evp.h>
#include <openssl/pem.h>
#include <errno.h>
#include <fcntl.h>
#include <limits.h>
#include <poll.h>
#include <pwd.h>
#include <signal.h>
#include <spawn.h>
#include <stdarg.h>
#include <stdbool.h>
#include <stdint.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <sys/file.h>
#include <sys/ioctl.h>
#include <sys/socket.h>
#include <sys/stat.h>
#include <sys/un.h>
#include <sys/wait.h>
#include <time.h>
#include <unistd.h>

#define CONTROL_PATH "/run/allplay-rootd.sock"
#define LOCK_PATH "/run/allplay-rootd.lock"
#define ADAPTER_IFACE "org.bluez.Adapter1"
#define CONNMAN_DEST "com.car.ConnmanDbus"
#define CONNMAN_PATH "/ConnmanDbus"
#define CONNMAN_IFACE "com.car.ConnmanDbus"
// Fallback hotspot for cars whose kernel lacks 802.1d bridge support:
// a standalone AP interface started by our helper scripts on the QCA Wi-Fi.
#define LOCAL_AP_DIR "/run/allplay-localap"
#define LOCAL_AP_ENABLED LOCAL_AP_DIR "/enabled"
#define LOCAL_AP_START "/home/car/carplay_ap/start.sh"
#define LOCAL_AP_STOP "/home/car/carplay_ap/stop.sh"
// Hardware-level Bluetooth recovery used after the light CarPlay toggle fails.
#define BT_DEEP_SCRIPT "/home/car/bt_recover.sh"
#define BT_DEEP_MAX_ATTEMPTS 2u
#define BT_DEEP_COOLDOWN_MS 15000LL
#define BT_DEEP_TIMEOUT_MS 60000LL
#ifndef ALLPLAY_BT_ADAPTER_FILE
#define ALLPLAY_BT_ADAPTER_FILE "/home/car/allplay/carplay_bt_adapter"
#endif
#ifndef ALLPLAY_SWITCH_PREFS_FILE
#define ALLPLAY_SWITCH_PREFS_FILE "/home/car/allplay/carplay_switches"
#endif
#define ALLPLAY_UI "/usr/car/UI/apps"
#define ALLPLAY_UI_APP "/usr/car/UI/apps/AllPlayView"
#define ALLPLAY_SCHED_SO "/usr/car/UI/apps/AllPlayView/allplay_sched4.so"
#define ALLPLAY_VIEW_SO "/usr/car/UI/apps/AllPlayView/libAllPlayView.so"
#define QTCAR_PIDFILE "/run/service/qtcar/qtcar.pid"
#define XPIN_CONTROL "/sys/kernel/security/xpin/control"
#define XPIN_IOC_ADD_EXCEPTIONS _IOW('X', 0x01, unsigned int)

// Main-thread selection. The dispatcher takes its own immutable copy.
static AllplayAdapter adapter;
static RootdRadios radios = {.hci = HCI_UNKNOWN};
static AdapterSeat bt_adapter = ADAPTER_SEAT_AUTO;
static bool bt_adapter_missing;
static gid_t viewer_group;
static uid_t viewer_uid;
static Hotspot hotspot;
static bool share_requested;
static SimShareState share_state = SIM_SHARE_OFF;
static int info_listener = -1;
static bool handoff_ready;
static char failed_adapter[18];
// A radio may already be in use by the vehicle when CarPlay starts.
static struct {
    bool uuids, pairable, discoverable;
    dbus_uint32_t timeout;
} changed;

static volatile sig_atomic_t running = 1;
static DBusConnection *bus;
static enum { BT_OFF, BT_STARTING, BT_PREPARED, BT_ADVERTISING } bt_state;
static long long last_bt_tick;
static long long next_iap2_refresh;
static long long next_switch_check;
static long long next_ota_guard_check;
static int actual_bt = -1, actual_hotspot = -1;
static int theater_state = -1;
static int megaphone_state = -1;
static int seat_state = -1;
// Desired switch states saved across rootd and QtCar restarts.
static RootdPrefs switch_prefs = {-1, -1, -1, -1};
static pid_t bt_deep_pid;
static long long bt_deep_deadline;
static long long bt_deep_cooldown_until;
static unsigned bt_enable_fails;
static unsigned bt_deep_attempts;

static void publish_switches(int bluetooth, unsigned pending) {
    radios.bt_adapter = bt_adapter;
    rootd_state_publish(bluetooth, actual_hotspot, pending, radios, rootd_domain_status(), share_state,
                        rootd_mfi_missing(), theater_state, megaphone_state);
}

static bool tick_advanced_switches(void) {
    bool changed = rootd_theater_tick(&theater_state);
    if (rootd_megaphone_tick(&megaphone_state)) changed = true;
    if (rootd_seat_tick(&seat_state)) changed = true;
    rootd_service_mode_tick();
    rootd_optimize_tick();
    return changed;
}

// Main thread only. Keep the pre-suspend intent separate from the live
// values published to the UI while the two services are coming back.
enum { WAKE_BT = 1u, WAKE_AP = 2u };
static struct {
    unsigned wanted, repair, watch;
    bool ap_off_requested, ap_cycled, ap_restart;
    unsigned ap_attempts;
    long long freeze_until, watch_until, bt_due, ap_due, ap_bad_since;
} radio;

static void on_signal(int sig) {
    (void)sig;
    running = 0;
}

static void logmsg(const char *fmt, ...) {
    va_list ap;
    va_start(ap, fmt);
    fputs("allplay-rootd: ", stderr);
    vfprintf(stderr, fmt, ap);
    fputc('\n', stderr);
    va_end(ap);
    fflush(stderr);
}

static long long now_ms(void) {
    struct timespec ts;
    clock_gettime(CLOCK_MONOTONIC, &ts);
    return (long long)ts.tv_sec * 1000 + ts.tv_nsec / 1000000;
}

static const char *bt_adapter_path(void) {
    const char *path = getenv("ALLPLAY_BT_ADAPTER_FILE");
    return path && *path ? path : ALLPLAY_BT_ADAPTER_FILE;
}

static AdapterSeat parse_bt_adapter(const char *text) {
    if (!strcmp(text, "front") || !strcmp(text, "front\n") || !strcmp(text, "front\r\n")) return ADAPTER_SEAT_FRONT;
    if (!strcmp(text, "rear") || !strcmp(text, "rear\n") || !strcmp(text, "rear\r\n")) return ADAPTER_SEAT_REAR;
    return ADAPTER_SEAT_AUTO;
}

static void load_bt_adapter_pref(void) {
    bt_adapter = ADAPTER_SEAT_AUTO;
    FILE *f = fopen(bt_adapter_path(), "re");
    if (!f) return;
    char line[16] = {0};
    if (fgets(line, sizeof line, f)) bt_adapter = parse_bt_adapter(line);
    fclose(f);
}

static const char *switch_prefs_path(void) {
    const char *path = getenv("ALLPLAY_SWITCH_PREFS_FILE");
    return path && *path ? path : ALLPLAY_SWITCH_PREFS_FILE;
}

static void save_switch_prefs(void) {
    if (!rootd_prefs_save(switch_prefs_path(), &switch_prefs))
        logmsg("cannot save switch preferences %s: %s", switch_prefs_path(), strerror(errno));
}

static bool saved_va_block_on(void) {
    RootdPrefs saved;
    return rootd_prefs_load(switch_prefs_path(), &saved) && saved.va_block == 1;
}

static void save_bt_adapter_pref(AdapterSeat seat) {
    const char *path = bt_adapter_path();
    char tmp[PATH_MAX];
    int n = snprintf(tmp, sizeof tmp, "%s.tmp.%ld", path, (long)getpid());
    if (n <= 0 || (size_t)n >= sizeof tmp) return;
    FILE *f = fopen(tmp, "we");
    if (!f) {
        logmsg("cannot save Bluetooth adapter preference %s: %s", path, strerror(errno));
        return;
    }
    bool ok = fprintf(f, "%s\n", allplay_seat_name(seat)) > 0;
    if (fclose(f) != 0) ok = false;
    if (ok && rename(tmp, path) == 0) return;
    logmsg("cannot save Bluetooth adapter preference %s: %s", path, strerror(errno));
    unlink(tmp);
}

static void qtcar_tick(void);
static void bt_tick(void);
static const char *root_base(void);
static void base_path(char *out, size_t cap, const char *rel);
static void ensure_ota_guard(void);
static void refresh_iap2_config(void);
static int sap_enabled(void);
static unsigned pending_switches(void);
static void clear_handoff(void) {
    rootd_reconnect_ready(false);
    rootd_iap2_clear_config();
    handoff_ready = false;
    next_iap2_refresh = 0;
}

static void sync_sharing(const Hotspot *ap) {
    if (share_requested && ap) {
        if (info_listener < 0) {
            info_listener = rootd_control_info_listen(HOTSPOT_INFO_PATH, viewer_group);
            if (info_listener < 0) logmsg("hotspot info listener: %s", strerror(errno));
        }
    } else if (info_listener >= 0) {
        close(info_listener);
        info_listener = -1;
        unlink(HOTSPOT_INFO_PATH);
    }
    SimShareState next = rootd_sim_share_sync(share_requested, ap, now_ms());
    if (next != share_state) {
        const char *status = next == SIM_SHARE_OFF ? "off" :
                             next == SIM_SHARE_WAIT_AP ? "waiting for hotspot" :
                             next == SIM_SHARE_WAIT_CELL ? "waiting for cellular" :
                             next == SIM_SHARE_ACTIVE ? "routing active" : "rule update failed";
        logmsg("sim-share: %s", status);
        share_state = next;
    }
}

static void withdraw_hotspot(void) {
    sync_sharing(NULL);
    clear_handoff();
    if (hotspot.index) rootd_reconnect_hotspot_changed();
    hotspot = (Hotspot){0};
    hotspot_publish(HOTSPOT_PATH, NULL, viewer_group);
    rootd_firewall_sync(NULL, viewer_uid, now_ms());
}

static bool bluetooth_disable(void);
static bool read_property(const char *dest, const char *path, const char *iface,
                          const char *name, int type, void *out);

static void radio_request(unsigned bit, bool on) {
    // A new switch command supersedes only that switch's automatic work.
    radio.repair &= ~bit;
    radio.watch &= ~bit;
    if (on) radio.wanted |= bit;
    else radio.wanted &= ~bit;
    if (bit == WAKE_AP) radio.ap_off_requested = !on;
}

static void observe_suspend(void) {
    // pm-suspend touches this marker BEFORE turning peripherals off. Freeze
    // the snapshot through the hooks, even if ConnMan reports false early.
    // An aborted suspend must not trigger any radio writes.
    static bool initialized;
    static struct timespec marker;
    static long long last_sleep;
    struct stat st;
    long long t = now_ms();
    if (stat("/var/.last_failed_pm_suspend_devs", &st) == 0 &&
        (marker.tv_sec != st.st_mtim.tv_sec || marker.tv_nsec != st.st_mtim.tv_nsec)) {
        marker = st.st_mtim;
        if (initialized) radio.freeze_until = t + 90000;
    }
    // Only BOOTTIME counts time spent asleep. Neither a clock correction
    // nor waiting for a D-Bus reply should look like a wake.
    struct timespec boot;
    t = now_ms();
    if (clock_gettime(CLOCK_BOOTTIME, &boot) || now_ms() - t > 50) return;
    long long slept = (long long)boot.tv_sec * 1000 + boot.tv_nsec / 1000000 - t;
    long long delta = slept - last_sleep;
    last_sleep = slept;
    if (!initialized) { initialized = true; return; }
    if (delta < 500) return;
    radio.freeze_until = 0;
    radio.watch = radio.repair = radio.wanted;
    radio.watch_until = t + 30000;
    radio.bt_due = t + 2000;
    radio.ap_due = t + 5000;
    radio.ap_bad_since = 0;
    radio.ap_cycled = radio.ap_restart = false;
    radio.ap_attempts = 0;
    logmsg("resume after %lld ms, restore bluetooth=%d hotspot=%d", delta,
           !!(radio.wanted & WAKE_BT), !!(radio.wanted & WAKE_AP));
    if (!radio.repair) return;
    rootd_reconnect_ready(false);
    if (radio.repair & WAKE_AP) withdraw_hotspot();
    next_switch_check = 0;
}

static bool ensure_bus(void) {
    if (bus && dbus_connection_get_is_connected(bus)) return true;
    if (bus) {
        dbus_connection_close(bus);
        dbus_connection_unref(bus);
        bus = NULL;
    }
    DBusError err;
    dbus_error_init(&err);
    bus = dbus_bus_get_private(DBUS_BUS_SYSTEM, &err);
    if (!bus) {
        logmsg("system bus connect failed: %s", err.message ? err.message : "?");
        dbus_error_free(&err);
        return false;
    }
    dbus_connection_set_exit_on_disconnect(bus, FALSE);
    return true;
}

// Takes ownership of msg.  Returns the reply (caller unrefs) or NULL.
static DBusMessage *bus_call(DBusMessage *msg, int timeout_ms) {
    if (!ensure_bus()) {
        dbus_message_unref(msg);
        return NULL;
    }
    const char *member = dbus_message_get_member(msg);
    DBusError err;
    dbus_error_init(&err);
    DBusMessage *reply = dbus_connection_send_with_reply_and_block(
        bus, msg, timeout_ms, &err);
    if (reply && dbus_message_get_type(reply) == DBUS_MESSAGE_TYPE_ERROR) {
        dbus_message_unref(reply);
        reply = NULL;
    }
    if (!reply) {
        logmsg("D-Bus %s failed: %s", member ? member : "?",
               err.message ? err.message : "?");
    }
    dbus_error_free(&err);
    dbus_message_unref(msg);
    return reply;
}

static bool set_adapter_variant(const char *property, char type,
                                const void *value) {
    if (!ensure_bus() || rootd_adapter_live(bus, &adapter) != 1) return false;
    DBusMessage *msg = dbus_message_new_method_call(
        adapter.owner, adapter.path, DBUS_INTERFACE_PROPERTIES, "Set");
    if (!msg) return false;
    DBusMessageIter it, var;
    const char *iface = ADAPTER_IFACE;
    dbus_message_iter_init_append(msg, &it);
    if (!dbus_message_iter_append_basic(&it, DBUS_TYPE_STRING, &iface) ||
        !dbus_message_iter_append_basic(&it, DBUS_TYPE_STRING, &property)) {
        dbus_message_unref(msg);
        return false;
    }
    char sig[2] = { type, '\0' };
    if (!dbus_message_iter_open_container(&it, DBUS_TYPE_VARIANT, sig, &var)) {
        dbus_message_unref(msg);
        return false;
    }
    if (type == DBUS_TYPE_BOOLEAN) {
        dbus_bool_t v = *(const dbus_bool_t *)value;
        dbus_message_iter_append_basic(&var, DBUS_TYPE_BOOLEAN, &v);
    } else if (type == DBUS_TYPE_UINT32) {
        dbus_uint32_t v = *(const dbus_uint32_t *)value;
        dbus_message_iter_append_basic(&var, DBUS_TYPE_UINT32, &v);
    } else {
        dbus_message_iter_abandon_container(&it, &var);
        dbus_message_unref(msg);
        return false;
    }
    dbus_message_iter_close_container(&it, &var);
    DBusMessage *reply = bus_call(msg, 5000);
    if (!reply) return false;
    dbus_message_unref(reply);
    return true;
}

static bool adapter_bool(const char *property, bool value) {
    dbus_bool_t v = value ? TRUE : FALSE;
    return set_adapter_variant(property, DBUS_TYPE_BOOLEAN, &v);
}

static void adapter_timeout_zero(void) {
    dbus_uint32_t timeout, zero = 0;
    if (read_property(adapter.owner, adapter.path, ADAPTER_IFACE, "DiscoverableTimeout",
                      DBUS_TYPE_UINT32, &timeout) && timeout &&
        set_adapter_variant("DiscoverableTimeout", DBUS_TYPE_UINT32, &zero))
        changed.timeout = timeout;
}

static bool enable_scan_flag(const char *name, bool *modified) {
    dbus_bool_t enabled;
    if (!read_property(adapter.owner, adapter.path, ADAPTER_IFACE, name,
                       DBUS_TYPE_BOOLEAN, &enabled)) return false;
    if (enabled) return true;
    if (!adapter_bool(name, true)) return false;
    *modified = true;
    return true;
}

static bool enable_scan(void) {
    adapter_timeout_zero();
    return enable_scan_flag("Pairable", &changed.pairable) &&
           enable_scan_flag("Discoverable", &changed.discoverable);
}

static AdapterUuidResult publish_carplay_uuids(void) {
    // Off and hard failure must clean up even a partially installed pair.
    changed.uuids = true;
    AdapterUuidResult result = rootd_adapter_set_uuid(&adapter, CARPLAY_UUID, true);
    if (result == ADAPTER_UUID_OK)
        result = rootd_adapter_set_uuid(&adapter, WIRELESS_IAP_UUID, true);
    if (result == ADAPTER_UUID_BUSY)
        logmsg("hci%u UUID update still busy, keeping profiles for retry", adapter.index);
    return result;
}

static int adapter_live(void) {
    return rootd_adapter_live(ensure_bus() ? bus : NULL, &adapter);
}

static void forget_adapter(void) {
    clear_handoff();
    allplay_publish_address(ADAPTER_ADDRESS_PATH, NULL, viewer_group);
    rootd_phones_close(DEVICES_PATH);
    adapter = (AllplayAdapter){0};
    radios.hci = HCI_UNKNOWN;
    radios.role = ADAPTER_UNKNOWN;
    memset(&changed, 0, sizeof changed);
}

static bool adapter_matches_seat(const AllplayAdapter *candidate, AdapterSeat seat) {
    return seat == ADAPTER_SEAT_AUTO || candidate->role == allplay_seat_role(seat);
}

static bool select_adapter(void) {
    AllplayAdapter next;
    int result = rootd_adapter_find_pref(ensure_bus() ? bus : NULL, failed_adapter,
                                         allplay_seat_role(bt_adapter), &next);
    if (result != 1) {
        if (adapter.path[0]) forget_adapter();
        bt_adapter_missing = result == 2;
        radios.hci = (result == 0 || result == 2) ? HCI_MISSING : HCI_UNKNOWN;
        radios.role = ADAPTER_UNKNOWN;
        return false;
    }
    bt_adapter_missing = false;
    if (!allplay_same_adapter(&next, &adapter)) {
        forget_adapter();
        adapter = next;
        logmsg("selected hci%u (%s, BR/EDR)", adapter.index,
               adapter.role == ADAPTER_REAR ? "rear" :
               adapter.role == ADAPTER_FRONT ? "front" : "unassigned");
    }
    radios.hci = adapter.index;
    radios.role = adapter.role;
    return true;
}

static void retry_adapter(void) {
    logmsg("hci%u setup failed, will try another available controller", adapter.index);
    strcpy(failed_adapter, adapter.address);
    bluetooth_disable();
    bt_state = BT_STARTING;
    last_bt_tick = now_ms();
}

static bool bluetooth_enable(void) {
    if (bt_state == BT_ADVERTISING) {
        if (rootd_bluetooth_running() && actual_bt == 1 && adapter_live() == 1) return true;
        bluetooth_disable();
    }
    last_bt_tick = now_ms();
    if (bt_state == BT_PREPARED && adapter_live() != 1) {
        // A busy UUID update can leave a live dispatcher on the old adapter.
        bluetooth_disable();
        bt_state = BT_STARTING;
    }
    if (bt_state != BT_PREPARED) {
        bt_state = BT_STARTING;
        if (!select_adapter()) {
            if (bt_adapter_missing)
                logmsg("no %s Bluetooth adapter found, will retry", allplay_seat_name(bt_adapter));
            else
                logmsg("%s, will retry", radios.hci == HCI_MISSING ?
                       "no usable BlueZ BR/EDR adapter" : "Bluetooth inventory unavailable");
            return false;
        }
        if (!adapter_bool("Powered", true)) goto failed;
        // One-click repair sends Bluetooth off then on through this path.
        // BlueZ 200.11 may leave paired phones Trusted=false/Blocked=true;
        // fix those flags before advertising so the repair also unblocks
        // the phone instead of only cycling the CarPlay profiles.
        int pairing_repaired = rootd_adapter_repair_pairing_flags(bus, &adapter);
        if (pairing_repaired > 0)
            logmsg("repaired BlueZ pairing flags for %d paired phone(s)", pairing_repaired);
        else if (pairing_repaired < 0)
            logmsg("Bluetooth pairing flag repair unavailable, continuing");
        if (!rootd_adapter_services(bus, &adapter))
            logmsg("hci%u service policy unavailable, leaving it unchanged", adapter.index);
        bt_state = BT_PREPARED;
        publish_switches(0, rootd_control_pending() | 1u);
    }
    // BlueZ profiles are global. A registration failure is not evidence
    // against this controller. Retry on the same one while it is present.
    if (!rootd_bluetooth_start(&adapter)) return false;
    if (adapter_live() != 1) goto failed;
    AdapterUuidResult result = publish_carplay_uuids();
    if (result == ADAPTER_UUID_BUSY) return false; // Keep BT_PREPARED and the selected HCI.
    if (result != ADAPTER_UUID_OK) goto failed;
    if (!allplay_publish_address(ADAPTER_ADDRESS_PATH, adapter.address, viewer_group)) {
        logmsg("cannot publish Bluetooth address for the receiver");
        goto failed;
    }
    // The following switch reconciliation binds iAP2 to the current AP.
    if (!rootd_bluetooth_running() || !enable_scan() || adapter_live() != 1) goto failed;
    bt_state = BT_ADVERTISING;
    failed_adapter[0] = 0;
    last_bt_tick = now_ms();
    logmsg("CarPlay Bluetooth advertising enabled on hci%u", adapter.index);
    return true;

failed:
    retry_adapter();
    return false;
}

static const char *bt_deep_script(void) {
    const char *s = getenv("ALLPLAY_BT_DEEP_SCRIPT");
    return s && *s ? s : BT_DEEP_SCRIPT;
}

static bool bt_deep_allowed(void) {
    if (bt_deep_pid > 0 || bt_deep_attempts >= BT_DEEP_MAX_ATTEMPTS || bt_adapter_missing) return false;
    if (!(radio.wanted & WAKE_BT) || bt_state == BT_OFF) return false;
    if (now_ms() < bt_deep_cooldown_until) return false;
    return access(bt_deep_script(), R_OK) == 0;
}

static void bt_deep_cancel(void) {
    if (bt_deep_pid <= 0) return;
    if (kill(-bt_deep_pid, SIGKILL) != 0) kill(bt_deep_pid, SIGKILL);
    int status;
    while (waitpid(bt_deep_pid, &status, 0) < 0 && errno == EINTR) {}
    bt_deep_pid = 0;
    bt_deep_deadline = 0;
    logmsg("Bluetooth hardware recovery cancelled");
}

static void bt_deep_start(void) {
    if (!bt_deep_allowed()) return;
    const char *script = bt_deep_script();
    logmsg("Bluetooth unavailable, starting deep hardware recovery (%u/%u): %s",
           bt_deep_attempts + 1, BT_DEEP_MAX_ATTEMPTS, script);
    // Drop stale BlueZ registrations before bluetoothd and the controller are rebuilt.
    rootd_bluetooth_stop();
    forget_adapter();
    clear_handoff();
    failed_adapter[0] = 0;
    bt_state = BT_STARTING;
    actual_bt = 0;
    pid_t pid = fork();
    if (pid < 0) {
        logmsg("Bluetooth deep recovery fork failed: %s", strerror(errno));
        bt_deep_cooldown_until = now_ms() + BT_DEEP_COOLDOWN_MS;
        return;
    }
    if (pid == 0) {
        setsid();
        int dn = open("/dev/null", O_RDWR);
        if (dn >= 0) {
            dup2(dn, 0);
            dup2(dn, 1);
            dup2(dn, 2);
            if (dn > 2) close(dn);
        }
        execl("/bin/sh", "sh", script, (char *)NULL);
        _exit(127);
    }
    bt_deep_pid = pid;
    ++bt_deep_attempts;
    bt_deep_deadline = now_ms() + BT_DEEP_TIMEOUT_MS;
    bt_enable_fails = 0;
    publish_switches(0, pending_switches() | 1u);
}

static void bt_deep_tick(void) {
    if (bt_deep_pid <= 0) return;
    int status = 0;
    pid_t r = waitpid(bt_deep_pid, &status, WNOHANG);
    long long t = now_ms();
    if (r == 0) {
        if (t < bt_deep_deadline) return;
        logmsg("Bluetooth hardware recovery timed out; stopping");
        if (kill(-bt_deep_pid, SIGKILL) != 0) kill(bt_deep_pid, SIGKILL);
        while (waitpid(bt_deep_pid, &status, 0) < 0 && errno == EINTR) {}
        bt_deep_pid = 0;
        rootd_bluetooth_stop();
        forget_adapter();
        clear_handoff();
        failed_adapter[0] = 0;
        if (bt_state != BT_OFF) bt_state = BT_STARTING;
        bt_deep_cooldown_until = t + BT_DEEP_COOLDOWN_MS;
        last_bt_tick = 0;
        next_switch_check = 0;
        return;
    }
    if (r != bt_deep_pid) {
        if (errno != EINTR) bt_deep_pid = 0;
        return;
    }
    bt_deep_pid = 0;
    int code = WIFEXITED(status) ? WEXITSTATUS(status) : -1;
    logmsg("Bluetooth hardware recovery finished (status=%d), retrying", code);
    rootd_bluetooth_stop();
    forget_adapter();
    clear_handoff();
    failed_adapter[0] = 0;
    if (bt_state != BT_OFF) bt_state = BT_STARTING;
    bt_enable_fails = 0;
    bt_deep_cooldown_until = t + (code == 0 ? 5000LL : BT_DEEP_COOLDOWN_MS);
    last_bt_tick = 0;
    next_switch_check = 0;
    if (bt_state != BT_OFF) publish_switches(0, pending_switches() | 1u);
}

static bool bt_try_enable(void) {
    bool ok = bluetooth_enable();
    if (ok) {
        bt_enable_fails = 0;
        bt_deep_attempts = 0;
        return true;
    }
    ++bt_enable_fails;
    // Missing controller / missing adapter is definitive; otherwise allow one soft retry.
    if (bt_deep_pid <= 0 && bt_deep_allowed() &&
        (radios.hci == HCI_MISSING || bt_enable_fails >= 2))
        bt_deep_start();
    return false;
}

static bool bluetooth_disable(void) {
    logmsg("disable CarPlay Bluetooth advertising");
    if (rootd_discovery_active())
        rootd_discovery_tick(bus, NULL, NULL, PAIRING_PATH, viewer_group, now_ms());
    unlink(PAIRING_PATH);
    clear_handoff();
    allplay_publish_address(ADAPTER_ADDRESS_PATH, NULL, viewer_group);
    bool prepared = bt_state == BT_ADVERTISING || bt_state == BT_PREPARED;
    bt_state = BT_OFF;
    next_iap2_refresh = 0;
    rootd_bluetooth_stop();
    bool ok = true;
    if (prepared) {
        // A recycled index must not receive the old controller's shutdown.
        if (adapter_live() == 1) {
            if (changed.discoverable && !adapter_bool("Discoverable", false)) ok = false;
            if (changed.pairable && !adapter_bool("Pairable", false)) ok = false;
            dbus_uint32_t timeout;
            if (changed.timeout &&
                read_property(adapter.owner, adapter.path, ADAPTER_IFACE, "DiscoverableTimeout",
                              DBUS_TYPE_UINT32, &timeout) && !timeout &&
                !set_adapter_variant("DiscoverableTimeout", DBUS_TYPE_UINT32, &changed.timeout)) ok = false;
            if (changed.uuids) {
                if (rootd_adapter_set_uuid(&adapter, CARPLAY_UUID, false) != ADAPTER_UUID_OK) ok = false;
                if (rootd_adapter_set_uuid(&adapter, WIRELESS_IAP_UUID, false) != ADAPTER_UUID_OK) ok = false;
                if (!ok) logmsg("hci%u Bluetooth cleanup incomplete", adapter.index);
            }
        }
        rootd_firewall_sync(NULL, viewer_uid, now_ms());
    }
    forget_adapter();
    logmsg("CarPlay Bluetooth advertising disabled");
    return ok;
}

static bool read_property(const char *dest, const char *path, const char *iface,
                          const char *name, int type, void *out) {
    DBusMessage *msg = dbus_message_new_method_call(
        dest, path, DBUS_INTERFACE_PROPERTIES, "Get");
    if (!msg) return false;
    if (!dbus_message_append_args(msg, DBUS_TYPE_STRING, &iface,
                                  DBUS_TYPE_STRING, &name, DBUS_TYPE_INVALID)) {
        dbus_message_unref(msg);
        return false;
    }
    DBusMessage *reply = bus_call(msg, 800);
    if (!reply) return false;
    DBusMessageIter it, var;
    bool result = false;
    if (dbus_message_iter_init(reply, &it) &&
        dbus_message_iter_get_arg_type(&it) == DBUS_TYPE_VARIANT) {
        dbus_message_iter_recurse(&it, &var);
        if (dbus_message_iter_get_arg_type(&var) == type) {
            dbus_message_iter_get_basic(&var, out);
            result = true;
        }
    }
    dbus_message_unref(reply);
    return result;
}

static int read_boolean(const char *dest, const char *path, const char *iface, const char *name) {
    dbus_bool_t b;
    return read_property(dest, path, iface, name, DBUS_TYPE_BOOLEAN, &b) ? !!b : -1;
}

static bool local_ap_enabled(void) {
    return access(LOCAL_AP_ENABLED, F_OK) == 0;
}

static bool local_ap_string(const char *name, char *out, size_t cap) {
    if (!cap) return false;
    out[0] = '\0';
    char path[128];
    if (snprintf(path, sizeof path, "%s/%s", LOCAL_AP_DIR, name) >= (int)sizeof path) return false;
    FILE *f = fopen(path, "re");
    if (!f) return false;
    char *r = fgets(out, (int)cap, f);
    fclose(f);
    if (!r) { out[0] = '\0'; return false; }
    size_t n = strlen(out);
    while (n && (out[n - 1] == '\n' || out[n - 1] == '\r' ||
                 out[n - 1] == ' ' || out[n - 1] == '\t'))
        out[--n] = '\0';
    return n > 0;
}

static int run_local_ap(const char *script) {
    pid_t pid = fork();
    if (pid < 0) return -1;
    if (pid == 0) {
        execl("/bin/sh", "sh", script, (char *)NULL);
        _exit(127);
    }
    int status = 0;
    while (waitpid(pid, &status, 0) < 0) {
        if (errno != EINTR) return -1;
    }
    return WIFEXITED(status) ? WEXITSTATUS(status) : -1;
}

static int sap_enabled(void) {
    if (local_ap_enabled()) return 1;
    return read_boolean(CONNMAN_DEST, CONNMAN_PATH, CONNMAN_IFACE, "SapEnabled");
}

static int bluetooth_active(void) {
    if (bt_state != BT_ADVERTISING || !rootd_bluetooth_running()) return 0;
    // A known peer can reconnect even after discovery/pairing has ended.
    return read_boolean(adapter.owner, adapter.path, ADAPTER_IFACE, "Powered");
}

static unsigned pending_switches(void) {
    return rootd_control_pending() |
        ((bt_state == BT_STARTING || bt_state == BT_PREPARED || bt_deep_pid > 0) ? 1u : 0u);
}

static void resume_radios(void);

// Keep toggles independent. ConnMan can also change the AP outside CarPlay.
// Do not turn a previously disabled hotspot on just because a phone is nearby.
static void sync_switches(void) {
    if (bt_state == BT_OFF) {
        // Keep paired phones available for management without powering a radio.
        if (adapter_live() != 1) select_adapter();
    } else if (bt_state == BT_ADVERTISING) {
        int live = adapter_live();
        if (live == 0) {
            bluetooth_disable();
            bt_state = BT_STARTING;
        } else {
            radios.hci = live == 1 ? adapter.index : HCI_UNKNOWN;
            radios.role = live == 1 ? adapter.role : ADAPTER_UNKNOWN;
        }
    }
    actual_bt = bluetooth_active();
    actual_hotspot = sap_enabled();
    Hotspot next;
    radios.wifi = rootd_wifi_probe(actual_hotspot, now_ms(), &next);
    // SapEnabled can stay true through a rename, DHCP change or AP restart.
    // Retire the old handoff before publishing a different identity.
    if (hotspot.index && !hotspot_equal(&hotspot, &next)) withdraw_hotspot();
    observe_suspend();
    resume_radios();
    if (radio.repair & WAKE_AP) {
        if (hotspot.index) withdraw_hotspot();
        if (radios.wifi == WIFI_READY) radios.wifi = WIFI_STARTING;
    } else if (radios.wifi == WIFI_READY) {
        if (hotspot_publish(HOTSPOT_PATH, &next, viewer_group)) {
            if (!hotspot.index) logmsg("selected hotspot %s (index %u, /%u)",
                                       next.ifname, next.index, next.prefix);
            hotspot = next;
        } else {
            withdraw_hotspot();
            radios.wifi = WIFI_UNKNOWN;
        }
    }
    const bool ap_ready = actual_hotspot == 1 && hotspot.index && radios.wifi == WIFI_READY &&
                          !(radio.repair & WAKE_AP);
    sync_sharing(ap_ready && running && !(rootd_control_pending() & WAKE_AP) ? &hotspot : NULL);
    const bool usable = actual_bt == 1 && ap_ready;
    // Keep the firmware's policy if it does not use interface-specific chains.
    // Never add a broad fallback to the host's INPUT or OUTPUT chain.
    static bool policy_warned;
    bool policy = rootd_firewall_sync(usable ? &hotspot : NULL, viewer_uid, now_ms());
    if (!policy && !policy_warned)
        logmsg("cannot synchronize dedicated hotspot firewall rules, check existing policy");
    policy_warned = !policy;
    if (!usable) clear_handoff();
    else if (!handoff_ready && now_ms() >= next_iap2_refresh) refresh_iap2_config();
    unsigned pending = pending_switches();
    publish_switches(actual_bt, pending);
    rootd_reconnect_ready(running && !pending && !radio.repair && usable && handoff_ready &&
                          !rootd_discovery_active());
    // An incoming toggle may have paused attempts while we published.
    if (rootd_control_pending()) rootd_reconnect_ready(false);
    next_switch_check = now_ms() + 3000;
}

static bool connman_get_string(const char *property, char *out, size_t cap, int timeout_ms) {
    if (cap) out[0] = '\0';
    if (local_ap_enabled()) {
        if (!strcmp(property, "SapSsid")) return local_ap_string("ssid", out, cap);
        if (!strcmp(property, "SapPwd")) return local_ap_string("pwd", out, cap);
    }
    DBusMessage *msg = dbus_message_new_method_call(
        CONNMAN_DEST, CONNMAN_PATH, "org.freedesktop.DBus.Properties", "Get");
    if (!msg) return false;
    const char *iface = CONNMAN_IFACE;
    if (!dbus_message_append_args(msg, DBUS_TYPE_STRING, &iface,
                                  DBUS_TYPE_STRING, &property, DBUS_TYPE_INVALID)) {
        dbus_message_unref(msg);
        return false;
    }
    DBusMessage *reply = bus_call(msg, timeout_ms);
    if (!reply) return false;
    bool ok = false;
    DBusMessageIter it, var;
    if (dbus_message_iter_init(reply, &it) &&
        dbus_message_iter_get_arg_type(&it) == DBUS_TYPE_VARIANT) {
        dbus_message_iter_recurse(&it, &var);
        if (dbus_message_iter_get_arg_type(&var) == DBUS_TYPE_STRING) {
            const char *s = NULL;
            dbus_message_iter_get_basic(&var, &s);
            if (s && *s && strlen(s) < cap) {
                strcpy(out, s);
                ok = true;
            }
        }
    }
    dbus_message_unref(reply);
    return ok;
}

// Never put AP credentials in the public state or on the command socket.
// The accepted peer is the verified settings executable, even without BT.
static void reply_hotspot_info(void) {
    int fd = rootd_control_info_accept(info_listener);
    if (fd < 0) return;
    HotspotInfo info = {0};
    if (share_requested && hotspot.index && actual_hotspot == 1 &&
        !(rootd_control_pending() & WAKE_AP) && sap_enabled() == 1 &&
        connman_get_string("SapSsid", info.ssid, sizeof info.ssid, 600) &&
        connman_get_string("SapPwd", info.password, sizeof info.password, 600) && running)
        send(fd, &info, sizeof info, MSG_NOSIGNAL | MSG_DONTWAIT);
    explicit_bzero(&info, sizeof info);
    close(fd);
}

static bool read_one_line(const char *path, char *out, size_t cap) {
    if (!cap) return false;
    out[0] = '\0';
    FILE *f = fopen(path, "r");
    if (!f) return false;
    char *r = fgets(out, (int)cap, f);
    fclose(f);
    if (!r) return false;
    size_t n = strlen(out);
    while (n && (out[n - 1] == '\n' || out[n - 1] == '\r' ||
                 out[n - 1] == ' ' || out[n - 1] == '\t'))
        out[--n] = '\0';
    return n > 0;
}

// Same public identifier as the receiver. Use the existing OpenSSL API
// directly so no child process or shell pipeline is needed for the handoff.
static bool phone_pubkey_hex(char out[65]) {
    char path[1024];
    base_path(path, sizeof path, "phone-state/ed25519.pem");
    FILE *file = fopen(path, "re");
    if (!file) return false;
    EVP_PKEY *key = PEM_read_PrivateKey(file, NULL, NULL, "");
    fclose(file);
    if (!key) return false;
    unsigned char raw[32];
    size_t len = sizeof raw;
    bool ok = EVP_PKEY_base_id(key) == EVP_PKEY_ED25519 &&
              EVP_PKEY_get_raw_public_key(key, raw, &len) == 1 && len == sizeof raw;
    EVP_PKEY_free(key);
    if (!ok) return false;
    static const char hex[] = "0123456789abcdef";
    for (size_t i = 0; i < len; ++i) {
        out[2*i] = hex[raw[i] >> 4];
        out[2*i+1] = hex[raw[i] & 15];
    }
    out[64] = 0;
    return true;
}

static void refresh_iap2_config(void) {
    if (!hotspot.index || (radio.repair & WAKE_AP) || rootd_mfi_missing()) return;
    char ssid[256], pwd[256] = {0}, dev[64], pk[65], path[1024];
    bool ok = false;
    if (!rootd_bluetooth_running() || adapter_live() != 1 ||
        !allplay_publish_address(ADAPTER_ADDRESS_PATH, adapter.address, viewer_group)) goto done;
    if (!connman_get_string("SapSsid", ssid, sizeof ssid, 5000) ||
        !connman_get_string("SapPwd", pwd, sizeof pwd, 5000)) goto done;
    base_path(path, sizeof path, "phone-state/device_id");
    if (!read_one_line(path, dev, sizeof dev) || !phone_pubkey_hex(pk)) goto done;
    const RootdIap2Config config = {
        .bt_mac = adapter.address, .ip = hotspot.ip, .port = ALLPLAY_AIRPLAY_PORT,
        .ssid = ssid, .passphrase = pwd, .identity = rootd_mfi_identity(),
        .device_id = dev, .public_key_hex = pk,
    };
    ok = rootd_iap2_configure(&config);
done:
    explicit_bzero(pwd, sizeof pwd);
    if (!ok) {
        rootd_iap2_clear_config();
        if (!next_iap2_refresh) logmsg("iAP2 configuration unavailable, will retry");
    }
    handoff_ready = ok;
    next_iap2_refresh = ok ? 0 : now_ms() + 5000;
}

static void bt_tick(void) {
    bt_deep_tick();
    if (radio.repair & WAKE_BT) return;
    if (bt_state == BT_OFF) return;
    if (bt_deep_pid > 0) return;
    long long t = now_ms();
    if (t - last_bt_tick < (bt_state == BT_ADVERTISING ? 1000 : 5000)) return;
    last_bt_tick = t;
    // Registration recovery is independent of directed phone reconnection.
    if (bt_state != BT_ADVERTISING || !rootd_bluetooth_running()) {
        bt_try_enable();
        next_switch_check = 0;
        return;
    }
    // Reprobe the AP before retrying a failed configuration.
    if (next_iap2_refresh && t >= next_iap2_refresh) next_switch_check = 0;
}

static bool sap_toggle(bool enabled) {
    DBusMessage *msg = dbus_message_new_method_call(
        CONNMAN_DEST, CONNMAN_PATH, CONNMAN_IFACE, "ToggleSap");
    if (!msg) return false;
    dbus_bool_t v = enabled ? TRUE : FALSE;
    if (!dbus_message_append_args(msg, DBUS_TYPE_BOOLEAN, &v, DBUS_TYPE_INVALID)) {
        dbus_message_unref(msg);
        return false;
    }
    DBusMessage *reply = bus_call(msg, 10000);
    if (!reply) return false;
    dbus_message_unref(reply);
    return true;
}

static bool wait_sap(int wanted, int ms) {
    for (int elapsed = 0; elapsed < ms; elapsed += 500) {
        if (!running || (rootd_control_pending() & 2u)) return false;
        usleep(500000);
        if (now_ms() >= next_ota_guard_check) {
            ensure_ota_guard();
            next_ota_guard_check = now_ms() + 5000;
        }
        qtcar_tick();
        if (tick_advanced_switches())
            publish_switches(actual_bt, pending_switches());
        bt_tick();
        if (sap_enabled() == wanted) return true;
    }
    return sap_enabled() == wanted;
}

static bool hotspot_enable(void) {
    logmsg("enable Wi-Fi hotspot");
    int was = sap_enabled();
    if (was == 1) {
        logmsg("hotspot already enabled");
        clear_handoff();
        return true;
    }
    if (running && sap_toggle(true) && wait_sap(1, 15000)) {
        logmsg("Wi-Fi hotspot enabled");
        return true;
    }
    if (!running || (rootd_control_pending() & 2u)) return false;
    // ConnMan tethering needs the 802.1d bridge module, which this kernel
    // does not provide. Start our standalone AP on the QCA Wi-Fi instead.
    logmsg("ConnMan hotspot unavailable, starting local CarPlay AP");
    if (run_local_ap(LOCAL_AP_START) == 0 && local_ap_enabled() &&
        wait_sap(1, 15000)) {
        logmsg("local CarPlay Wi-Fi hotspot enabled");
        return true;
    }
    // BlueZ/Connman can leave SapEnabled stuck after an earlier failure.
    // The manual recovery sequence was ToggleSap(false) then ToggleSap(true).
    if (!running || (rootd_control_pending() & 2u)) return false;
    logmsg("retrying hotspot with ToggleSap(false) then true");
    sap_toggle(false);
    for (int i = 0; i < 4; ++i) {
        if (!running || (rootd_control_pending() & 2u)) return false;
        usleep(500000);
        qtcar_tick();
        if (tick_advanced_switches())
            publish_switches(actual_bt, pending_switches());
        bt_tick();
    }
    if (running && sap_toggle(true) && wait_sap(1, 15000)) {
        logmsg("Wi-Fi hotspot enabled after retry");
        return true;
    }
    logmsg("Wi-Fi hotspot did not become enabled");
    return false;
}

static bool hotspot_disable(void) {
    logmsg("disable Wi-Fi hotspot");
    withdraw_hotspot();
    if (local_ap_enabled()) {
        if (run_local_ap(LOCAL_AP_STOP) != 0) return false;
        sap_toggle(false);
        if (!wait_sap(0, 5000)) return false;
        logmsg("local CarPlay Wi-Fi hotspot disabled");
        return true;
    }
    if (!sap_toggle(false)) return false;
    if (!wait_sap(0, 5000)) return false;
    logmsg("Wi-Fi hotspot disabled");
    return true;
}

// A live dispatcher and Powered=true do not mean that the controller retained its
// advertising state across a firmware reload.
static int advertising_ready(void) {
    if (bt_state != BT_ADVERTISING || !rootd_bluetooth_running()) return 0;
    int powered = read_boolean(adapter.owner, adapter.path, ADAPTER_IFACE, "Powered");
    if (powered != 1) return powered;
    int pairable = read_boolean(adapter.owner, adapter.path, ADAPTER_IFACE, "Pairable");
    if (pairable != 1) return pairable;
    return read_boolean(adapter.owner, adapter.path, ADAPTER_IFACE, "Discoverable");
}

static void resume_bluetooth(long long t) {
    if (t < radio.bt_due || (rootd_control_pending() & WAKE_BT)) return;
    int ready = advertising_ready();
    if (ready < 0 || (ready && !(radio.repair & WAKE_BT))) return;
    radio.repair |= WAKE_BT;
    rootd_reconnect_ready(false);
    radio.bt_due = t + 5000;
    if (!running || (rootd_control_pending() & WAKE_BT)) return;
    if (bt_state != BT_ADVERTISING || !rootd_bluetooth_running()) {
        // Lost BlueZ owner or profiles. Previous controller preparation is stale.
        if (bt_state == BT_PREPARED && !rootd_bluetooth_running()) bt_state = BT_STARTING;
        if (!bluetooth_enable()) return;
    } else if (!ready || rootd_iap2_receiver_state() < RX_CONNECTING) {
        // Keep the live profiles, agent, device choices and sessions intact.
        // The controller may have lost EIR UUIDs even if both flags are set.
        if (!adapter_bool("Powered", true)) {
            retry_adapter();
            return;
        }
        rootd_adapter_services(bus, &adapter);
        if (!running || (rootd_control_pending() & WAKE_BT)) return;
        AdapterUuidResult result = publish_carplay_uuids();
        if (result == ADAPTER_UUID_BUSY) return;
        if (result != ADAPTER_UUID_OK || !enable_scan()) {
            retry_adapter();
            return;
        }
    }
    if (advertising_ready() != 1) return;
    actual_bt = 1;
    rootd_pairing_resume();
    radio.repair &= ~WAKE_BT;
    logmsg("resume: hci%u powered, pairable and discoverable", adapter.index);
}

// SapEnabled can outlive the TCU link. Check the address used for iAP2,
// then look for a definite negative beacon report on this firmware.
static int hotspot_link(void) {
    if (radios.wifi == WIFI_UNKNOWN || radios.wifi == WIFI_STARTING) return -1;
    if (radios.wifi != WIFI_READY) return 0;
    if (access("/sys/bus/platform/devices/TCU0001:00", F_OK)) return 1;
    // Some installations cannot query the modem. In that case retain the
    // confirmed SapEnabled + UP + IPv4 result instead of blocking iAP2.
    FILE *f = popen("TCUCTL_TIMEOUT=2 /usr/bin/timeout 4 /usr/bin/tcuctl hostapd is-beaconing 2>/dev/null", "re");
    if (!f) return 1;
    char line[96] = {0};
    bool reply = fgets(line, sizeof line, f) != NULL;
    int status = pclose(f);
    line[strcspn(line, ", \r\n")] = 0;
    if (reply && status == 0 && !strcmp(line, "no")) return 0;
    if ((!reply || status != 0 || strcmp(line, "yes")) && (radio.repair & WAKE_AP))
        logmsg("resume: beacon query unavailable, using live hotspot address");
    return 1;
}

static void resume_hotspot(long long t) {
    if (rootd_control_pending() & WAKE_AP) return;
    int link = actual_hotspot == 1 ? hotspot_link() : actual_hotspot;
    if (link < 0) {
        radio.ap_bad_since = 0;
        return; // unavailable is not off
    }
    if (link == 1) {
        radio.ap_bad_since = 0;
        radio.ap_restart = false;
        radio.ap_attempts = 0;
        if (radio.repair & WAKE_AP) {
            radio.repair &= ~WAKE_AP;
            logmsg("resume: Wi-Fi hotspot and interface ready");
        }
        return;
    }
    radio.repair |= WAKE_AP;
    rootd_reconnect_ready(false);
    if (!radio.ap_bad_since) radio.ap_bad_since = t;
    if (t < radio.ap_due || !running || (rootd_control_pending() & WAKE_AP)) return;
    if (actual_hotspot == 0 || radio.ap_restart) {
        if (sap_enabled() != actual_hotspot || (rootd_control_pending() & WAKE_AP)) return;
        logmsg("resume: request Wi-Fi hotspot on");
        sap_toggle(true);
        radio.ap_restart = false;
        // Normal SapEnabled delay is up to 13 s. Back off if the modem
        // is still starting, without holding up the other switch.
        radio.ap_due = now_ms() + (16000LL << radio.ap_attempts);
        if (radio.ap_attempts < 2) ++radio.ap_attempts;
        radio.ap_bad_since = 0;
    } else if (!radio.ap_cycled && t - radio.ap_bad_since >= 15000 &&
               rootd_iap2_receiver_state() < RX_CONNECTING) {
        // One off/on cycle only for a persistently stale true. Complete it
        // on a later poll even if ConnMan's enabled flag stays stuck.
        if (sap_enabled() != 1 || (rootd_control_pending() & WAKE_AP)) return;
        logmsg("resume: hotspot enabled without usable link, restarting once");
        radio.ap_cycled = radio.ap_restart = true;
        sap_toggle(false);
        radio.ap_due = now_ms() + 2000;
    }
}

static void resume_radios(void) {
    long long t = now_ms();
    if (t >= radio.watch_until) radio.watch = 0;
    unsigned check = radio.repair | radio.watch;
    if (check & WAKE_BT) resume_bluetooth(t);
    if (running && (check & WAKE_AP)) resume_hotspot(now_ms());
    if (actual_hotspot == 0) radio.ap_off_requested = false;
    // Outside a resume, follow native hotspot changes as before. Never
    // adopt a transient off from a suspend hook or a failed D-Bus read.
    if (!(check & WAKE_AP) && t >= radio.freeze_until && !radio.ap_off_requested) {
        if (actual_hotspot == 1) radio.wanted |= WAKE_AP;
        if (actual_hotspot == 0) radio.wanted &= ~WAKE_AP;
    }
}

// ---------------------------------------------------------------------------
// QtCar AppBox launcher injection
//
// A new QtCar process starts with an empty AppManager: it does not scan
// /usr/car/UI/apps on its own.  The previous, manually-verified flow is:
//   * expose an app tree containing AllPlayView through a bind mount
//   * give the new plugin/helper inodes XPin exceptions
//   * ptrace-attach to QtCar and dlopen allplay_sched4.so
//   * call allplay_schedule(); its QTimer calls discoverApps and
//     CenterDisplay::addLauncherToBars in normal Qt event-loop context.
// This daemon repeats that flow whenever the PID in qtcar.pid changes.
// ---------------------------------------------------------------------------

static const char *root_base(void) {
    const char *b = getenv("ALLPLAY_ROOTD_BASE");
    return (b && *b) ? b : "/tmp/allplay-car";
}

static void base_path(char *out, size_t cap, const char *rel) {
    snprintf(out, cap, "%s/%s", root_base(), rel);
}

static pid_t ota_guard_child = -1;

static bool ota_guard_pid_alive(void) {
    const char *runtime = getenv("ALLPLAY_OTA_GUARD_RUNTIME_DIR");
    char path[PATH_MAX], proc[64], comm[32] = {0};
    snprintf(path, sizeof path, "%s/allplay-ota-guard.pid",
             runtime && *runtime ? runtime : "/run");
    FILE *f = fopen(path, "re");
    if (!f) return false;
    long pid = 0;
    char line[64] = {0};
    bool parsed = fgets(line, sizeof line, f) && sscanf(line, "%ld", &pid) == 1;
    fclose(f);
    if (!parsed || pid <= 1) return false;
    snprintf(proc, sizeof proc, "/proc/%ld/comm", pid);
    f = fopen(proc, "re");
    if (!f) return false;
    if (fgets(comm, sizeof comm, f) == NULL) comm[0] = 0;
    fclose(f);
    if (strncmp(comm, "allplay-ota-gua", 15)) return false;
    return kill((pid_t)pid, 0) == 0;
}

// The guard is a detached sibling binary. rootd only makes sure one instance
// exists; the guard reads the persistent switch file itself and keeps working
// while rootd/QtCar restarts.
static void ensure_ota_guard(void) {
    if (ota_guard_child > 0) {
        int status;
        if (waitpid(ota_guard_child, &status, WNOHANG) == ota_guard_child)
            ota_guard_child = -1;
    }
    if (ota_guard_pid_alive()) return;
    char path[PATH_MAX];
    base_path(path, sizeof path, "bin/allplay-ota-guard");
    static char warned[PATH_MAX];
    if (access(path, X_OK) != 0) {
        if (strcmp(warned, path)) {
            logmsg("OTA guard missing: %s", path);
            snprintf(warned, sizeof warned, "%s", path);
        }
        return;
    }
    posix_spawn_file_actions_t fa;
    posix_spawnattr_t attr;
    posix_spawn_file_actions_init(&fa);
    posix_spawn_file_actions_addopen(&fa, STDIN_FILENO, "/dev/null", O_RDONLY, 0);
    posix_spawn_file_actions_addopen(&fa, STDOUT_FILENO, "/dev/null", O_WRONLY, 0);
    posix_spawn_file_actions_addopen(&fa, STDERR_FILENO, "/dev/null", O_WRONLY, 0);
    posix_spawnattr_init(&attr);
    posix_spawnattr_setflags(&attr, POSIX_SPAWN_SETSID);
    char *argv[] = {path, NULL};
    pid_t pid;
    int err = posix_spawn(&pid, path, &fa, &attr, argv, environ);
    posix_spawnattr_destroy(&attr);
    posix_spawn_file_actions_destroy(&fa);
    if (err) {
        logmsg("cannot start OTA guard %s: %s", path, strerror(err));
        return;
    }
    ota_guard_child = pid;
    logmsg("OTA guard started pid=%ld", (long)pid);
}

static bool copy_file_atomic_mode(const char *src, const char *dst, mode_t mode) {
    int in = open(src, O_RDONLY | O_CLOEXEC);
    if (in < 0) return false;
    // O_TRUNC keeps the old inode, so an existing XPin exception stays valid.
    int out = open(dst, O_WRONLY | O_CREAT | O_TRUNC | O_CLOEXEC, mode);
    if (out < 0) {
        close(in);
        return false;
    }
    char buf[65536];
    bool ok = true;
    for (;;) {
        ssize_t n = read(in, buf, sizeof buf);
        if (n == 0) break;
        if (n < 0) {
            if (errno == EINTR) continue;
            ok = false;
            break;
        }
        ssize_t off = 0;
        while (off < n) {
            ssize_t w = write(out, buf + off, (size_t)(n - off));
            if (w < 0) {
                if (errno == EINTR) continue;
                ok = false;
                break;
            }
            off += w;
        }
        if (!ok) break;
    }
    if (fchmod(out, mode) < 0) ok = false;
    close(in);
    if (close(out) < 0) ok = false;
    return ok;
}

static bool xpin_allow_launcher_files(void) {
    char list[1024];
    base_path(list, sizeof list, "allplay-appbox.xpin");
    FILE *f = fopen(list, "w");
    if (!f) {
        logmsg("cannot write xpin list %s: %s", list, strerror(errno));
        return false;
    }
    fprintf(f, "## XPin Exceptions List\n%s\n%s\n",
            ALLPLAY_VIEW_SO, ALLPLAY_SCHED_SO);
    if (fclose(f) != 0) return false;
    int lfd = open(list, O_RDONLY | O_CLOEXEC);
    if (lfd < 0) return false;
    int cfd = open(XPIN_CONTROL, O_RDONLY | O_CLOEXEC);
    if (cfd < 0) {
        logmsg("open %s: %s", XPIN_CONTROL, strerror(errno));
        close(lfd);
        return false;
    }
    unsigned int fd = (unsigned int)lfd;
    int rc = ioctl(cfd, XPIN_IOC_ADD_EXCEPTIONS, &fd);
    if (rc < 0)
        logmsg("XPin exception import: %s", strerror(errno));
    close(cfd);
    close(lfd);
    return rc == 0;
}

static bool appbox_ready;
static bool appbox_warned;
static bool xpin_ready;

static bool prepare_appbox(void) {
    char src[1024], overlay[1024];
    base_path(src, sizeof src, "apps/AllPlayView");
    base_path(overlay, sizeof overlay, "ui-apps");

    if (access(ALLPLAY_UI_APP "/app.conf", F_OK) != 0) {
        if (access(src, R_OK) != 0) {
            if (!appbox_warned)
                logmsg("AppBox source %s is missing; launcher injection disabled", src);
            appbox_warned = true;
            return false;
        }
        char cmd[8192];
        snprintf(cmd, sizeof cmd,
                 "rm -rf '%s' && cp -a '%s' '%s' && cp -a '%s' '%s/AllPlayView' "
                 "&& mount --bind '%s' '%s'",
                 overlay, ALLPLAY_UI, overlay, src, overlay, overlay, ALLPLAY_UI);
        int rc = system(cmd);
        if (rc == -1 || !WIFEXITED(rc) || WEXITSTATUS(rc) != 0) {
            if (!appbox_warned)
                logmsg("preparing %s failed (status 0x%x)", overlay, rc);
            appbox_warned = true;
            return false;
        }
        logmsg("mounted AllPlayView overlay at %s", ALLPLAY_UI);
    }

    // Find the helper .so in the documented deploy directory or nearby
    // alternatives (the rest of the CarPlay deployment already uses one of
    // this layout).
    const char *env_sched = getenv("ALLPLAY_SCHED_SO");
    char c1[1024], c2[1024], c3[1024], c4[1024];
    base_path(c1, sizeof c1, "inject/allplay_sched4.so");
    base_path(c2, sizeof c2, "appbox/allplay_sched4.so");
    base_path(c3, sizeof c3, "appbox-inject/allplay_sched4.so");
    base_path(c4, sizeof c4, "bin/allplay_sched4.so");
    const char *candidates[] = { env_sched, c1, c2, c3, c4 };
    const char *found = NULL;
    for (size_t i = 0; i < sizeof candidates / sizeof candidates[0]; ++i)
        if (candidates[i] && *candidates[i] && access(candidates[i], R_OK) == 0) {
            found = candidates[i];
            break;
        }
    if (found) {
        if (!copy_file_atomic_mode(found, ALLPLAY_SCHED_SO, 0755)) {
            logmsg("cannot install %s: %s", ALLPLAY_SCHED_SO, strerror(errno));
            return false;
        }
    } else if (access(ALLPLAY_SCHED_SO, F_OK) != 0) {
        logmsg("allplay_sched4.so not found (put it in %s/inject/)", root_base());
        return false;
    }

    xpin_ready = xpin_allow_launcher_files();
    if (!xpin_ready)
        logmsg("XPin exceptions not confirmed; will retry before injection");
    appbox_warned = false;
    logmsg("AppBox launcher payload ready (%s)", ALLPLAY_SCHED_SO);
    return true;
}

static bool run_ptrace_call(pid_t pid) {
    const char *env_call = getenv("ALLPLAY_PTRACE_CALL");
    char c1[1024], c2[1024];
    base_path(c1, sizeof c1, "inject/ptrace_call");
    base_path(c2, sizeof c2, "bin/ptrace_call");
    const char *tool = NULL;
    if (env_call && *env_call && access(env_call, X_OK) == 0) tool = env_call;
    else if (access(c1, X_OK) == 0) tool = c1;
    else if (access(c2, X_OK) == 0) tool = c2;
    if (!tool) {
        logmsg("ptrace_call not found (put it in %s/inject/)", root_base());
        return false;
    }

    char logpath[1024];
    base_path(logpath, sizeof logpath, "rootd-inject.log");
    pid_t child = fork();
    if (child < 0) {
        logmsg("fork ptrace_call: %s", strerror(errno));
        return false;
    }
    if (child == 0) {
        signal(SIGHUP, SIG_DFL);
        signal(SIGTERM, SIG_DFL);
        signal(SIGINT, SIG_DFL);
        int fd = open(logpath, O_WRONLY | O_CREAT | O_APPEND | O_CLOEXEC, 0644);
        if (fd >= 0) {
            dup2(fd, STDOUT_FILENO);
            dup2(fd, STDERR_FILENO);
            if (fd > STDERR_FILENO) close(fd);
        }
        char pids[32];
        snprintf(pids, sizeof pids, "%ld", (long)pid);
        // These 200.11 offsets are compile-time definitions from
        // cmake/AppBoxOffsets.cmake, not literals in this source file.
#if !defined(ALLPLAY_LIBC_DLOPEN_OFFSET) || \
    !defined(ALLPLAY_LIBC_DLERROR_OFFSET) || !defined(ALLPLAY_SCHEDULE_OFFSET)
#error "missing ALLPLAY_* AppBox offsets (see cmake/AppBoxOffsets.cmake)"
#endif
        char dlopen_offset[24], schedule_offset[24], dlerror_offset[24];
        snprintf(dlopen_offset, sizeof dlopen_offset, "0x%llx",
                 (unsigned long long)ALLPLAY_LIBC_DLOPEN_OFFSET);
        snprintf(schedule_offset, sizeof schedule_offset, "0x%llx",
                 (unsigned long long)ALLPLAY_SCHEDULE_OFFSET);
        snprintf(dlerror_offset, sizeof dlerror_offset, "0x%llx",
                 (unsigned long long)ALLPLAY_LIBC_DLERROR_OFFSET);
        execl(tool, "ptrace_call", pids, dlopen_offset, ALLPLAY_SCHED_SO,
              schedule_offset, dlerror_offset, "allplay_sched4.so", (char *)NULL);
        _exit(127);
    }
    int st = 0;
    while (waitpid(child, &st, 0) < 0) {
        if (errno != EINTR) {
            logmsg("waitpid ptrace_call: %s", strerror(errno));
            return false;
        }
    }
    if (!WIFEXITED(st) || WEXITSTATUS(st) != 0) {
        logmsg("ptrace_call failed for QtCar pid %ld (status 0x%x)",
               (long)pid, st);
        return false;
    }
    return true;
}

static pid_t read_qtcar_pid(void) {
    FILE *f = fopen(QTCAR_PIDFILE, "r");
    if (!f) return 0;
    long value = 0;
    int n = fscanf(f, "%ld", &value);
    fclose(f);
    if (n != 1 || value <= 0) return 0;
    pid_t pid = (pid_t)value;
    if (pid != value) return 0;
    if (kill(pid, 0) < 0 && errno == ESRCH) return 0;
    return pid;
}

static bool relax_qtcar_apparmor(pid_t pid) {
    char path[96], label[256] = {0};
    snprintf(path, sizeof path, "/proc/%ld/attr/apparmor/current", (long)pid);
    FILE *label_file = fopen(path, "re");
    if (!label_file) {
        snprintf(path, sizeof path, "/proc/%ld/attr/current", (long)pid);
        label_file = fopen(path, "re");
    }
    if (!label_file) {
        logmsg("cannot read QtCar AppArmor label for pid=%ld", (long)pid);
        return false;
    }
    size_t n = fread(label, 1, sizeof label - 1, label_file);
    fclose(label_file);
    if (!n) return false;
    if (strstr(label, "(complain)") || !strncmp(label, "unconfined", 10))
        return true;
    if (!strstr(label, "(enforce)")) return false;

    char profile[1024];
    base_path(profile, sizeof profile, "QtCar.complain.profile");
    FILE *out = fopen(profile, "w");
    if (!out) {
        logmsg("cannot write AppArmor profile %s: %s", profile, strerror(errno));
        return false;
    }
    fputs("profile /usr/car/UI/bin/QtCar flags=(complain) {\n}\n", out);
    if (fclose(out) != 0) {
        logmsg("cannot close AppArmor profile %s: %s", profile, strerror(errno));
        return false;
    }
    pid_t child = fork();
    if (child < 0) {
        logmsg("fork apparmor_parser: %s", strerror(errno));
        return false;
    }
    if (child == 0) {
        signal(SIGHUP, SIG_DFL);
        signal(SIGTERM, SIG_DFL);
        signal(SIGINT, SIG_DFL);
        execl("/sbin/apparmor_parser", "apparmor_parser",
              "-r", "-T", "-K", profile, (char *)NULL);
        _exit(127);
    }
    int status = 0;
    while (waitpid(child, &status, 0) < 0) {
        if (errno != EINTR) {
            logmsg("waitpid apparmor_parser: %s", strerror(errno));
            return false;
        }
    }
    if (!WIFEXITED(status) || WEXITSTATUS(status) != 0) {
        logmsg("apparmor_parser failed for QtCar pid=%ld (status 0x%x)",
               (long)pid, status);
        return false;
    }
    logmsg("QtCar AppArmor enforce -> complain (pid=%ld)", (long)pid);
    return true;
}

// No request from the view can change privileges. Check for a leftover
// legacy profile at the end of a verified handshake or when a peer exits.
static void update_input_peers(const char *receiver, uid_t uid, pid_t rx, bool confirmed) {
    pid_t qtcar = read_qtcar_pid();
    bool valid = rootd_input_peers_update(ALLPLAY_UI_APP, "/usr/car/UI/bin/QtCar",
                                          receiver, uid, qtcar, rx);
    rootd_restore_tick(valid ? qtcar : 0, valid ? rx : 0, now_ms(), confirmed);
    // The new restore state machine must first record this (qtcar, receiver)
    // pair; only then switch to the old complain profile while waiting for
    // the D-Bus input handshake. Otherwise its "new pair" recovery would
    // load the factory policy immediately and undo the relaxation.
    if (valid && qtcar > 0 && rx > 0 && !rootd_restore_linked())
        relax_qtcar_apparmor(qtcar);
}

static long long last_qtcar_tick;
static pid_t tracked_qtcar_pid;
static long long tracked_qtcar_since;
static bool qtcar_injected;
static int inject_fail_count;

static void qtcar_tick(void) {
    long long t = now_ms();
    if (t - last_qtcar_tick < 1000) return;
    last_qtcar_tick = t;

    if (!appbox_ready) {
        appbox_ready = prepare_appbox();
        if (!appbox_ready) return;
    }

    pid_t pid = read_qtcar_pid();
    if (pid <= 0) {
        if (tracked_qtcar_pid) logmsg("QtCar stopped (was pid %ld)", (long)tracked_qtcar_pid);
        tracked_qtcar_pid = 0;
        qtcar_injected = false;
        return;
    }
    if (pid != tracked_qtcar_pid) {
        tracked_qtcar_pid = pid;
        tracked_qtcar_since = t;
        qtcar_injected = false;
        inject_fail_count = 0;
        logmsg("QtCar pid=%ld detected; will inject launcher after startup", (long)pid);
        return;
    }
    if (qtcar_injected) return;
    // QtCar needs several seconds to construct CenterDisplay/theAppManager.
    // Qt's singleShot in the helper also retries, but do not attach during
    // the first few seconds of dynamic-linker startup.
    if (t - tracked_qtcar_since < 8000) return;
    if (!xpin_ready) xpin_ready = xpin_allow_launcher_files();
    if (run_ptrace_call(pid)) {
        qtcar_injected = true;
        inject_fail_count = 0;
        logmsg("launcher injected into QtCar pid=%ld", (long)pid);
    } else {
        ++inject_fail_count;
        if (inject_fail_count <= 3 || inject_fail_count % 30 == 0)
            logmsg("launcher inject retry %d for pid=%ld", inject_fail_count, (long)pid);
    }
}

static void apply_adapter_pref(AdapterSeat pref) {
    if (pref == bt_adapter) return;
    AdapterSeat previous = bt_adapter;
    bt_adapter = pref;
    save_bt_adapter_pref(pref);
    logmsg("Bluetooth adapter preference: %s (was %s)", allplay_seat_name(pref),
           allplay_seat_name(previous));
    failed_adapter[0] = 0;
    bt_adapter_missing = false;
    bt_enable_fails = 0;
    bt_deep_attempts = 0;
    bt_deep_cooldown_until = 0;
    if (bt_state == BT_OFF) {
        select_adapter();
        sync_switches();
        return;
    }
    if (bt_state == BT_ADVERTISING && adapter.path[0] && adapter_live() == 1 &&
        adapter_matches_seat(&adapter, pref)) {
        // Auto can keep the current controller; the same forced seat needs no change.
        sync_switches();
        return;
    }
    logmsg("restarting Bluetooth advertising for %s adapter preference", allplay_seat_name(pref));
    if (bt_deep_pid > 0) bt_deep_cancel();
    bluetooth_disable();
    bt_state = BT_STARTING;
    last_bt_tick = now_ms();
    radio_request(WAKE_BT, true);
    publish_switches(0, pending_switches() | 1u);
    if (running) bt_try_enable();
    if (!running) return;
    sync_switches();
}

// The reader keeps consuming receiver heartbeats while ConnMan is busy.
// Only this thread changes radio state or publishes a confirmed switch value.
static void apply_switches(void) {
    int share = rootd_control_take_sim_share();
    if (share >= 0) {
        share_requested = share != 0;
        switch_prefs.sim_share = share_requested ? 1 : 0;
        save_switch_prefs();
        logmsg("sim-share %s requested (saved)", share_requested ? "on" : "off");
        if (!share_requested) {
            sync_sharing(NULL);
            publish_switches(actual_bt, pending_switches());
        }
        // Reprobe the live AP before enabling, even if the last poll was recent.
        next_switch_check = 0;
    }
    int block = rootd_control_take_va_block();
    if (block >= 0) {
        if (!rootd_domain_set(block != 0))
            logmsg("va-block %s failed: %s", block ? "on" : "off", strerror(errno));
        else {
            switch_prefs.va_block = block != 0 ? 1 : 0;
            save_switch_prefs();
            logmsg("va-block %s (saved)", block ? "on" : "off");
        }
        publish_switches(actual_bt, pending_switches());
        ensure_ota_guard();
    }
    int theater = rootd_control_take_theater();
    if (theater >= 0) {
        if (theater_state < 0)
            logmsg("theater unavailable");
        else if (!rootd_theater_start(theater != 0))
            logmsg("theater %s request ignored", theater ? "on" : "off");
        else
            logmsg("theater %s requested", theater ? "on" : "off");
    }
    int megaphone = rootd_control_take_megaphone();
    if (megaphone >= 0) {
        if (megaphone_state < 0)
            logmsg("megaphone unavailable");
        else if (!rootd_megaphone_start(megaphone != 0))
            logmsg("megaphone %s request ignored", megaphone ? "on" : "off");
        else
            logmsg("megaphone %s requested", megaphone ? "on" : "off");
    }
    int seat = rootd_control_take_seat();
    if (seat >= 0) {
        if (!rootd_seat_start(seat != 0))
            logmsg("seat %s request ignored", seat ? "on" : "off");
        else
            logmsg("seat %s requested", seat ? "on" : "off");
    }
    int service_mode = rootd_control_take_service_mode();
    if (service_mode > 0) {
        if (rootd_service_mode_start())
            logmsg("service-mode enter requested");
        else
            logmsg("service-mode enter rejected");
    }
    int optimize = rootd_control_take_optimize();
    if (optimize > 0) {
        if (rootd_optimize_start())
            logmsg("optimize requested");
        else
            logmsg("optimize request rejected");
    }
    int qt_patch = rootd_control_take_qt_patch();
    if (qt_patch >= 0) {
        if (!rootd_qt_patch_set(qt_patch != 0))
            logmsg("qt-patch %s request failed", qt_patch ? "on" : "off");
    }
    int qt_restart = rootd_control_take_qt_restart();
    if (qt_restart > 0) {
        if (rootd_qt_patch_restart())
            logmsg("qtcar restart requested");
        else
            logmsg("qtcar restart request failed");
    }
    int adapter_choice = rootd_control_take_adapter();
    if (adapter_choice >= 0) apply_adapter_pref((AdapterSeat)adapter_choice);
    int bt = rootd_control_take(true);
    if (bt >= 0) {
        bool on = bt != 0;
        switch_prefs.bluetooth = on ? 1 : 0;
        save_switch_prefs();
        logmsg("bluetooth %s requested (saved)", on ? "on" : "off");
        if (on && bt_deep_pid > 0) {
            // A deep recovery is already rebuilding the controller; keep waiting.
            radio_request(WAKE_BT, true);
            publish_switches(actual_bt, pending_switches() | 1u);
        } else {
            if (!on && bt_deep_pid > 0) bt_deep_cancel();
            failed_adapter[0] = 0;
            radio_request(WAKE_BT, on);
            if (on) {
                bt_deep_attempts = 0;
                bt_enable_fails = 0;
                bt_deep_cooldown_until = 0;
            }
            publish_switches(actual_bt, pending_switches() | 1u);
            if (on) bt_try_enable();
            else bluetooth_disable();
            if (!running) return;
            sync_switches();
        }
    }
    int hotspot = rootd_control_take(false);
    if (hotspot >= 0) {
        switch_prefs.hotspot = hotspot != 0 ? 1 : 0;
        save_switch_prefs();
        logmsg("hotspot %s requested (saved)", hotspot ? "on" : "off");
        radio_request(WAKE_AP, hotspot != 0);
        publish_switches(actual_bt, pending_switches() | 2u);
        if (hotspot) hotspot_enable();
        else hotspot_disable();
        if (running) sync_switches();
    }
}

static int send_request(int argc, char **argv) {
    // allplay-rootd --request bluetooth on
    const char *usage =
        "usage: allplay-rootd --request <bluetooth|hotspot|va-block|sim-share|theater|megaphone|seat|qt-patch> <on|off>\n"
        "       allplay-rootd --request bt-adapter <auto|front|rear>\n"
        "       allplay-rootd --request qt-restart run\n";
    if (argc != 4) {
        fputs(usage, stderr);
        return 2;
    }
    bool adapter = !strcmp(argv[2], "bt-adapter");
    bool adapter_arg = !strcmp(argv[3], "auto") || !strcmp(argv[3], "front") || !strcmp(argv[3], "rear");
    bool onoff = !strcmp(argv[3], "on") || !strcmp(argv[3], "off");
    bool known = !strcmp(argv[2], "bluetooth") || !strcmp(argv[2], "hotspot") ||
                 !strcmp(argv[2], "va-block") || !strcmp(argv[2], "sim-share") ||
                 !strcmp(argv[2], "theater") || !strcmp(argv[2], "megaphone") ||
                 !strcmp(argv[2], "seat") || !strcmp(argv[2], "qt-patch");
    bool qt_restart = !strcmp(argv[2], "qt-restart") && !strcmp(argv[3], "run");
    if ((!adapter && !qt_restart && !(known && onoff)) || (adapter && !adapter_arg)) {
        fputs(usage, stderr);
        return 2;
    }
    if ((!strcmp(argv[2], "va-block") || !strcmp(argv[2], "sim-share") ||
         !strcmp(argv[2], "theater") || !strcmp(argv[2], "megaphone") ||
         !strcmp(argv[2], "seat") || !strcmp(argv[2], "qt-patch") ||
         qt_restart) && getuid() != 0) {
        fprintf(stderr, "allplay-rootd: %s requires root\n", argv[2]);
        return 1;
    }
    int fd = socket(AF_UNIX, SOCK_DGRAM | SOCK_CLOEXEC, 0);
    if (fd < 0) {
        perror("socket");
        return 1;
    }
    struct sockaddr_un a;
    memset(&a, 0, sizeof a);
    a.sun_family = AF_UNIX;
    if (strlen(CONTROL_PATH) >= sizeof a.sun_path) {
        close(fd);
        return 1;
    }
    strcpy(a.sun_path, CONTROL_PATH);
    char line[128];
    int n = snprintf(line, sizeof line, "%s %s\n", argv[2], argv[3]);
    if (n <= 0 || (size_t)n >= sizeof line) { close(fd); return 2; }
    ssize_t sent = sendto(fd, line, (size_t)n, 0, (struct sockaddr *)&a, sizeof a);
    int rc = (sent == n) ? 0 : 1;
    if (rc) perror("sendto");
    close(fd);
    return rc;
}

static int serve(void) {
    int lock = open(LOCK_PATH, O_RDWR | O_CREAT | O_CLOEXEC, 0600);
    if (lock < 0) {
        logmsg("open lock %s: %s", LOCK_PATH, strerror(errno));
        return 1;
    }
    if (flock(lock, LOCK_EX | LOCK_NB) < 0) {
        logmsg("another allplay-rootd is already running");
        close(lock);
        return 1;
    }
    carplay_limit_log(CARPLAY_LOG_LIMIT);
    sync_sharing(NULL); // Recover only our rules after an unclean exit.

    // Keep an active OTA hosts overlay across rootd/QtCar restarts. The
    // independent OTA guard also holds iptables and the updater while rootd
    // is down; only clean stale state when the saved switch is off or the
    // overlay is not actually mounted.
    bool keep_va_hosts = saved_va_block_on();
    if (!keep_va_hosts) {
        if (!rootd_domain_set(false))
            logmsg("va-block startup cleanup: %s", strerror(errno));
    } else if (rootd_domain_status() != 1) {
        (void)rootd_domain_set(false); // remove stale staging file, not mounted
    }

    int fd = socket(AF_UNIX, SOCK_DGRAM | SOCK_CLOEXEC, 0);
    if (fd < 0) {
        logmsg("control socket: %s", strerror(errno));
        return 1;
    }
    const struct passwd *viewer = getpwnam("car");
    viewer_uid = viewer ? viewer->pw_uid : (uid_t)-1;
    int passcred = 1;
    if (setsockopt(fd, SOL_SOCKET, SO_PASSCRED, &passcred, sizeof passcred)) {
        logmsg("control credentials: %s", strerror(errno));
        close(fd);
        return 1;
    }
    char identity_dir[1024];
    base_path(identity_dir, sizeof identity_dir, "identity");
    rootd_mfi_select(identity_dir);
    unlink(CONTROL_PATH);
    struct sockaddr_un a;
    memset(&a, 0, sizeof a);
    a.sun_family = AF_UNIX;
    if (strlen(CONTROL_PATH) >= sizeof a.sun_path) {
        logmsg("control path too long");
        close(fd);
        return 1;
    }
    strcpy(a.sun_path, CONTROL_PATH);
    if (bind(fd, (struct sockaddr *)&a, sizeof a) < 0) {
        logmsg("bind %s: %s", CONTROL_PATH, strerror(errno));
        close(fd);
        return 1;
    }
    viewer_group = viewer ? viewer->pw_gid : getegid();
    char receiver_path[1024], view_path[1024];
    base_path(receiver_path, sizeof receiver_path, "bin/carplay-allplay");
    base_path(view_path, sizeof view_path, "bin/carplay-view");
    rootd_restore_start();
    int wake = rootd_control_start(fd, viewer_uid, receiver_path, view_path, update_input_peers);
    if (wake < 0) {
        logmsg("control reader startup failed");
        unlink(CONTROL_PATH);
        close(fd);
        return 1;
    }
    if (!rootd_mfi_start(viewer_group)) {
        logmsg("cannot start private MFi channel");
        rootd_control_stop();
        unlink(CONTROL_PATH);
        close(fd);
        return 1;
    }
    chmod(CONTROL_PATH, 0666);  // local clients: root and the car carplay-view
    logmsg("ready: %s", CONTROL_PATH);
    rootd_state_open();
    load_bt_adapter_pref();
    logmsg("Bluetooth adapter preference: %s", allplay_seat_name(bt_adapter));
    theater_state = rootd_theater_init();
    megaphone_state = rootd_megaphone_init();
    seat_state = rootd_seat_init();
    rootd_service_mode_init();
    rootd_optimize_init();
    (void)rootd_qt_patch_init();
    unlink(PAIRING_PATH);
    withdraw_hotspot();
    forget_adapter();
    int previous_bt = -1, previous_hotspot = -1;
    rootd_state_previous(&previous_bt, &previous_hotspot);
    if (!rootd_prefs_load(switch_prefs_path(), &switch_prefs)) {
        // First run after upgrading: migrate the last live snapshot once.
        switch_prefs.bluetooth = previous_bt == 1 ? 1 : 0;
        switch_prefs.hotspot = previous_hotspot == 1 ? 1 : 0;
        switch_prefs.va_block = rootd_domain_status() == 1 ? 1 : 0;
        switch_prefs.sim_share = 0;
        save_switch_prefs();
    } else {
        logmsg("switch preferences: bluetooth=%d hotspot=%d va-block=%d sim-share=%d",
               switch_prefs.bluetooth, switch_prefs.hotspot, switch_prefs.va_block,
               switch_prefs.sim_share);
    }
    actual_bt = -1;
    actual_hotspot = -1;
    observe_suspend();
    if (switch_prefs.va_block == 1) {
        if (rootd_domain_status() == 1) {
            logmsg("va-block kept active across restart");
        } else if (rootd_domain_set(true)) {
            logmsg("va-block restored on");
        } else {
            logmsg("va-block restore failed: %s", strerror(errno));
            switch_prefs.va_block = 0;
            save_switch_prefs();
        }
    }
    ensure_ota_guard();
    next_ota_guard_check = now_ms() + 5000;
    share_requested = switch_prefs.sim_share == 1;
    if (share_requested) logmsg("sim-share restored on");
    // Our profiles disappeared with the old daemon. Restore the last requested
    // switch states instead of dropping them when QtCar/rootd restarts.
    if (switch_prefs.bluetooth == 1) {
        radio_request(WAKE_BT, true);
        actual_bt = 1;
        publish_switches(actual_bt, pending_switches() | 1u);
        bt_try_enable();
    } else {
        radio_request(WAKE_BT, false);
    }
    if (switch_prefs.hotspot == 1) {
        radio_request(WAKE_AP, true);
        if (sap_enabled() != 1) {
            logmsg("restoring Wi-Fi hotspot on");
            publish_switches(actual_bt, pending_switches() | 2u);
            hotspot_enable();
        }
    } else {
        radio_request(WAKE_AP, false);
    }
    sync_switches();
    rootd_phones_sync(ensure_bus() ? bus : NULL, DEVICES_PATH, viewer_group, NULL,
                      adapter.path[0] ? &adapter : NULL);

    while (running) {
        bool refresh = false;
        struct pollfd p[] = {{wake, POLLIN, 0}, {info_listener, POLLIN, 0}};
        int pr = poll(p, 2, rootd_discovery_active() ? 500 : 1000);
        carplay_limit_log(CARPLAY_LOG_LIMIT);
        observe_suspend();
        if (pr > 0 && (p[0].revents & POLLIN)) {
            eventfd_t events;
            if (eventfd_read(wake, &events) == 0 && running) {
                apply_switches();
                refresh = true;
            }
        }
        if (!running) break;
        if (pr > 0 && (p[1].revents & POLLIN) && info_listener == p[1].fd)
            reply_hotspot_info();
        if (now_ms() >= next_ota_guard_check) {
            ensure_ota_guard();
            next_ota_guard_check = now_ms() + 5000;
        }
        qtcar_tick();
        if (tick_advanced_switches())
            publish_switches(actual_bt, pending_switches());
        bt_tick();
        PairCommand pair;
        bool requested = rootd_control_pair(&pair);
        if (requested || rootd_discovery_active()) {
            bool available = bt_state == BT_ADVERTISING && actual_bt == 1 &&
                             !(pending_switches() & 1u) && !(radio.repair & WAKE_BT) &&
                             rootd_iap2_receiver_state() < RX_CONNECTING && rootd_bluetooth_running();
            bool active = rootd_discovery_active();
            if (available && requested && pair.action == PAIR_DISCOVER)
                rootd_reconnect_ready(false);
            rootd_discovery_tick(ensure_bus() ? bus : NULL, available ? &adapter : NULL,
                                 requested ? &pair : NULL, PAIRING_PATH, viewer_group, now_ms());
            if (active != rootd_discovery_active() || requested) next_switch_check = 0;
        }
        if (now_ms() >= next_switch_check) {
            sync_switches();
            refresh = true;
        }
        if (refresh && running) {
            DeviceCommand cmd;
            bool action = rootd_control_device(&cmd);
            rootd_phones_sync(ensure_bus() ? bus : NULL, DEVICES_PATH, viewer_group,
                              action ? &cmd : NULL, adapter.path[0] ? &adapter : NULL);
        }
    }

    rootd_reconnect_ready(false);
    share_requested = false;
    sync_sharing(NULL);
    rootd_mfi_stop();
    rootd_control_stop();
    bool restored = rootd_restore_close();
    if (switch_prefs.va_block == 1) {
        logmsg("va-block kept active for OTA guard");
    } else if (!rootd_domain_set(false)) {
        logmsg("va-block shutdown cleanup: %s", strerror(errno));
        restored = false;
    }
    rootd_input_peers_close();
    rootd_theater_close();
    rootd_megaphone_close();
    rootd_seat_close();
    rootd_service_mode_close();
    rootd_optimize_close();
    bt_deep_cancel();
    rootd_state_close();
    withdraw_hotspot();
    if (share_state != SIM_SHARE_OFF) restored = false;
    bluetooth_disable();
    unlink(CONTROL_PATH);
    close(fd);
    if (bus) {
        dbus_connection_close(bus);
        dbus_connection_unref(bus);
        bus = NULL;
    }
    close(lock);
    return restored ? 0 : 1;
}

// Direct daemon invocations must provide the same diagnostics as the launcher.
// The helper's lock covers both entry points. Only wait for its short-lived
// launcher, never for a mount, file copy or checksum.
static void start_usb_diagnostics(void) {
    char path[PATH_MAX];
    ssize_t n = readlink("/proc/self/exe", path, sizeof path);
    if (n <= 0 || (size_t)n >= sizeof path) {
        logmsg("cannot resolve USB helper directory");
        return;
    }
    path[n] = 0;
    char *last = strrchr(path, '/');
    if (!last || (size_t)(last - path) + sizeof "/allplay-usb" > sizeof path) return;
    strcpy(last, "/allplay-usb");
    char *args[] = {path, "--background", NULL};
    pid_t pid;
    int err = posix_spawn(&pid, path, NULL, NULL, args, environ);
    if (err) {
        logmsg("cannot start USB diagnostics: %s", strerror(err));
        return;
    }
    int status;
    pid_t result;
    do result = waitpid(pid, &status, 0); while (result < 0 && errno == EINTR);
    if (result < 0 || !WIFEXITED(status) || WEXITSTATUS(status))
        logmsg("USB diagnostics launcher failed");
}

int main(int argc, char **argv) {
    setvbuf(stderr, NULL, _IOLBF, 0);
    if (argc > 1 && !strcmp(argv[1], "--request"))
        return send_request(argc, argv);
    if (argc == 2 && !strcmp(argv[1], "--video-restore")) {
        if (getuid() != 0) {
            fputs("allplay-rootd: --video-restore requires root\n", stderr);
            return 1;
        }
        return rootd_video_restore();
    }
    if (argc > 1 && !strcmp(argv[1], "--help")) {
        fputs("allplay-rootd: privileged CarPlay settings backend\n"
              "  allplay-rootd\n"
              "  allplay-rootd --request bluetooth on|off\n"
              "  allplay-rootd --request hotspot on|off\n"
              "  allplay-rootd --request sim-share on|off  (root only)\n"
              "  allplay-rootd --request va-block on|off  (all OTA domains, root only)\n"
              "  allplay-rootd --request theater on|off  (root only)\n"
              "  allplay-rootd --request megaphone on|off  (root only)\n"
              "  allplay-rootd --request seat on|off  (root only)\n"
              "  allplay-rootd --video-restore  (root only, internal)\n", stderr);
        return 0;
    }
    if (argc != 1) {
        fputs("usage: allplay-rootd [--request ...]\n", stderr);
        return 2;
    }
    start_usb_diagnostics();
    if (!dbus_threads_init_default()) return 1;
    signal(SIGPIPE, SIG_IGN);
    signal(SIGHUP, SIG_IGN);
    struct sigaction sa;
    memset(&sa, 0, sizeof sa);
    sa.sa_handler = on_signal;
    sigemptyset(&sa.sa_mask);
    sigaction(SIGTERM, &sa, NULL);
    sigaction(SIGINT, &sa, NULL);
    return serve();
}
