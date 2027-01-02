add_library(rootd-iap2 STATIC rootd_iap2.cpp)
target_link_libraries(rootd-iap2 PUBLIC allplay_core)
add_library(rootd-devices STATIC rootd_devices.c)
target_link_libraries(rootd-devices PUBLIC adapter_address PkgConfig::DBUS)
add_library(rootd-adapter STATIC rootd_adapter.c)
target_link_libraries(rootd-adapter PUBLIC rootd-devices)
add_library(rootd-bluetooth STATIC rootd_bluetooth.c rootd_profile.c rootd_pairing.c
    rootd_reconnect.c rootd_phones.c rootd_discovery.c)
target_link_libraries(rootd-bluetooth PUBLIC rootd-devices rootd-iap2 Threads::Threads)
foreach(target IN ITEMS rootd-iap2 rootd-devices rootd-adapter rootd-bluetooth)
    target_compile_options(${target} PRIVATE -Wall -Wextra -Wpedantic)
endforeach()

add_executable(allplay-rootd allplay_rootd.c rootd_state.c rootd_control.c rootd_domain.c rootd_prefs.c
    rootd_mfi.cpp rootd_mfi_channel.cpp mfi_device.cpp
    rootd_input_peers.c rootd_restore.c rootd_video.c rootd_theater.c rootd_megaphone.c rootd_seat.c rootd_service_mode.c rootd_optimize.c rootd_qt_patch.c rootd_wifi.c rootd_firewall.c rootd_net.c rootd_sim_share.c)
target_link_libraries(allplay-rootd PRIVATE rootd-adapter rootd-bluetooth OpenSSL::Crypto
    allplay_appbox_offsets)

add_executable(allplay-ota-guard ota_guard.c rootd_prefs.c)
target_compile_options(allplay-ota-guard PRIVATE -Wall -Wextra -Wpedantic)
