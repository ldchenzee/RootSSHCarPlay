#pragma once

#include "adapter_address.h"

#ifdef __cplusplus
extern "C" {
#endif

// A controller can be present while the corresponding switch is off.
// Unknown (e.g. a bus timeout) must not be presented as missing hardware.
enum { HCI_MISSING = -2, HCI_UNKNOWN = -1 };
typedef enum {
    WIFI_UNKNOWN, WIFI_MISSING, WIFI_STANDBY, WIFI_READY, WIFI_NO_LINK, WIFI_STARTING
} WifiDevice;
// Positive states mean sharing is requested. Only ACTIVE confirms routing.
typedef enum {
    SIM_SHARE_UNAVAILABLE = -1, SIM_SHARE_OFF = 0, SIM_SHARE_WAIT_AP,
    SIM_SHARE_WAIT_CELL, SIM_SHARE_ACTIVE, SIM_SHARE_ERROR
} SimShareState;
typedef struct {
    int hci; // HCI index or one of the negative values above
    AdapterRole role;
    WifiDevice wifi;
    AdapterSeat bt_adapter; // Saved Bluetooth chip preference; AUTO by default.
} RootdRadios;
typedef struct {
    int bluetooth, hotspot;
    unsigned pending;
    RootdRadios radios;
    int va_block; // -1 unavailable, 0 off, 1 on
    SimShareState sim_share;
    bool mfi_missing; // True only after both the chip and file identity are unavailable.
    int theater; // -1 unavailable, 0 off, 1 on
    int megaphone; // -1 unavailable, 0 off, 1 on
} RootdState;

// v8 <bluetooth> <hotspot> <pending> <hci> <role> <wifi> <bt_adapter> <va_block> <sim_share> <mfi_missing> <theater> <megaphone>
// Older snapshots omit the later fields; the viewer presents missing switches as unavailable.
bool rootd_state_read(const char *path, RootdState *out);

#ifndef DEVICES_VIEW_ONLY
// Called on the rootd main thread under its single-instance lock.
void rootd_state_open(void);
bool rootd_state_previous(int *bluetooth, int *hotspot);
// Pending bit 0 means Bluetooth is changing, bit 1 means hotspot is changing.
// No passwords, network names or device addresses.
void rootd_state_publish(int bluetooth, int hotspot, unsigned pending_mask, RootdRadios radios,
                         int va_block, SimShareState sim_share, bool mfi_missing, int theater, int megaphone);
void rootd_state_close(void);
#endif

#ifdef __cplusplus
}
#endif
