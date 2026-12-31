#pragma once
#include <stdbool.h>
#include <stdint.h>
#include <sys/types.h>

#define ADAPTER_ADDRESS_PATH "/run/allplay-rootd.adapter"

typedef enum { ADAPTER_UNKNOWN, ADAPTER_FRONT, ADAPTER_REAR } AdapterRole;

// User-facing Bluetooth chip choice. The seat labels follow the existing
// settings page, which shows ADAPTER_REAR as 前排 and ADAPTER_FRONT as 后排.
// Keep that historical role/label mapping in one place.
typedef enum { ADAPTER_SEAT_AUTO = 0, ADAPTER_SEAT_FRONT = 1, ADAPTER_SEAT_REAR = 2 } AdapterSeat;

static inline AdapterRole allplay_seat_role(AdapterSeat seat) {
    return seat == ADAPTER_SEAT_FRONT ? ADAPTER_REAR :
           seat == ADAPTER_SEAT_REAR ? ADAPTER_FRONT : ADAPTER_UNKNOWN;
}

static inline AdapterSeat allplay_role_seat(AdapterRole role) {
    return role == ADAPTER_REAR ? ADAPTER_SEAT_FRONT :
           role == ADAPTER_FRONT ? ADAPTER_SEAT_REAR : ADAPTER_SEAT_AUTO;
}

static inline const char *allplay_seat_name(AdapterSeat seat) {
    return seat == ADAPTER_SEAT_FRONT ? "front" :
           seat == ADAPTER_SEAT_REAR ? "rear" : "auto";
}

// Immutable for a BlueZ registration. An HCI index alone can be reused.
typedef struct {
    uint16_t index;
    char path[sizeof "/org/bluez/hci65534"];
    char address[18];
    AdapterRole role;
    char owner[256];
} AllplayAdapter;

#ifdef __cplusplus
extern "C" {
#endif

bool allplay_normalize_address(const char *value, char out[18]);
bool allplay_same_adapter(const AllplayAdapter *a, const AllplayAdapter *b);
// Single rootd writer. A NULL address withdraws the current snapshot.
bool allplay_publish_address(const char *path, const char *address, gid_t group);
bool allplay_read_address(const char *path, char out[18]);

#ifdef __cplusplus
}
#endif
