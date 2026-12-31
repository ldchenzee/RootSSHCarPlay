#!/bin/sh
# CarPlay 开机自启全链路（放在 /home/car/carplay_boot.sh，由 fixip.sh 触发）
# 顺序：假云端 -> runmode 白名单 -> 蓝牙供电/qca2 固件/bluetoothd -> 解除 iPhone 屏蔽
#       -> 视频解锁守护 -> 等 QtCar/PipeWire -> AllPlay/CarPlay -> rootd 开蓝牙/热点/4G 共享
PATH=/sbin:/usr/sbin:/bin:/usr/bin
export PATH
mkdir -p /run/car /run/car/bt /run/car/tmp /home/car/bin
if grep -q ' /home .*noexec' /proc/mounts 2>/dev/null; then
    mount -o remount,exec /home 2>/dev/null || true
fi
chmod 1777 /run/car/tmp 2>/dev/null || true
# fixip/udev/SSH launches inherit the 200MB udevd cgroup; carplay-allplay is
# OOM-killed there. Move this boot tree to the 1GB apps cgroup first.
if [ -w /sys/fs/cgroup/memory/apps/cgroup.procs ]; then
    echo $$ > /sys/fs/cgroup/memory/apps/cgroup.procs 2>/dev/null || true
fi
LOG=/home/car/carplay_boot.log
exec >>"$LOG" 2>&1
log(){ echo "$(date '+%Y-%m-%d %H:%M:%S') $*"; }

if [ -f /run/car/carplay_boot.pid ]; then
    old=$(cat /run/car/carplay_boot.pid 2>/dev/null)
    if [ -n "$old" ] && kill -0 "$old" 2>/dev/null && tr '\0' ' ' < "/proc/$old/cmdline" 2>/dev/null | grep -q 'carplay_boot.sh'; then
        log "carplay_boot already running pid=$old"
        exit 0
    fi
fi
echo $$ >/run/car/carplay_boot.pid
trap 'rm -f /run/car/carplay_boot.pid' EXIT
log "=== carplay boot start pid=$$ uid=$(id -u) ==="

# Install managed Bluetooth fix before touching power/attach
if [ -x /home/car/apply_btfix.sh ]; then
    /bin/sh /home/car/apply_btfix.sh
fi

# 0. 假云端最先拉起（保持开启，避免联网后功能被回收）
if ls -l /proc/net/tcp /proc/net/tcp6 >/dev/null 2>&1 && ss -lnt 2>/dev/null | grep -q '127.0.0.1:443 '; then
    log "fakecloud already listening"
elif [ -f /home/car/fakecloud_start.sh ]; then
    log "starting fakecloud"
    /bin/sh /home/car/fakecloud_start.sh
else
    log "fakecloud_start.sh missing"
fi

EXTRA_NAMES="carplay-boot btattach wpa_sup_ap allplay_dhcpd dnsmasq_ap fakecloud_srv video-unlock-wa megaphone-unloc summon-unlock-w qtcar-guard allplay-ota-gua"

patch_runmode_helper() (
    LC_ALL=C
    filter='($2 !~ /^(allplay-rootd|carplay-supervi|carplay-view|carplay-allplay)$/)'
    for name in "$@"; do
        case "$name" in
            ''|*[!A-Za-z0-9_.+-]*)
                log "invalid whitelist name: $name"
                exit 2 ;;
        esac
        filter="$filter && \$2 != \"$name\""
    done
    extended="$filter"' && $2 != "'
    filter="$filter"' {print $1; found=1} END {exit !found}'
    helper=${ALLPLAY_RUNMODE_HELPER:-/sbin/runmode_helper}
    [ -f "$helper" ] || { log "runmode_helper missing"; return 0; }
    if grep -Fq -e "$filter" -e "$extended" "$helper"; then
        log "runmode whitelist already present"
        return 0
    fi
    tmp=$(mktemp /run/car/runmode_helper.XXXXXX) || return 0
    trap 'rm -f "$tmp"' EXIT
    awk -v filter="$filter" '
        /^orphaned_pids \(\)/ {
            print
            print "{ "
            print "    ps --ppid 1 -o pid=,comm= | grep -v runsvdir | awk \047" filter "\047"
            print "}"
            skip = 1
            next
        }
        skip && /^}/ { skip = 0; next }
        skip { next }
        { print }
    ' "$helper" > "$tmp" || return 0
    if ! grep -Fq "$filter" "$tmp"; then
        log "runmode whitelist patch verify failed"
        return 0
    fi
    chmod 755 "$tmp"
    if cat "$tmp" > "$helper" 2>/dev/null && grep -Fq "$filter" "$helper" 2>/dev/null; then
        log "runmode whitelist updated"
    elif mount --bind "$tmp" "$helper" 2>/dev/null; then
        log "runmode whitelist bind mounted"
    else
        log "runmode whitelist apply failed"
    fi
)
patch_runmode_helper allplay-usb $EXTRA_NAMES

bt_ready=0
# 1. 蓝牙芯片供电 + qca2 固件 + bluetoothd（系统默认 btattach 服务是 down）
if [ -x /home/car/bt_recover.sh ]; then
    /bin/sh /home/car/bt_recover.sh
    bt_ready=$(cat /run/car/bt/bt_recover_ready 2>/dev/null || echo 0)
    log "bt_recover ready=$bt_ready hci0=$([ -e /sys/class/bluetooth/hci0 ] && echo yes || echo no)"
else
    log "bt_recover.sh missing, fallback to btattach h4"
    /sbin/sv down btattach >/dev/null 2>&1 || true
    pkill -TERM -x btattach 2>/dev/null || true
    sleep 1
    pkill -KILL -x btattach 2>/dev/null || true
    /usr/bin/bt-power on >/dev/null 2>&1 || true
    if [ -e /dev/ttyBT ]; then
        nohup /usr/bin/btattach -B /dev/ttyBT -P qca2 -S 3000000 >/run/car/btattach_qca.log 2>&1 </dev/null &
    fi
    i=0
    while [ ! -e /sys/class/bluetooth/hci0 ] && [ "$i" -lt 20 ]; do
        sleep 1
        i=$((i + 1))
    done
    /sbin/sv up bluetoothd >/dev/null 2>&1 || true
    i=0
    while [ "$i" -lt 30 ]; do
        if timeout 3 bluetoothctl show 2>/dev/null | grep -q 'Powered: yes'; then
            bt_ready=1
            break
        fi
        timeout 4 bluetoothctl power on >/dev/null 2>&1 || true
        sleep 1
        i=$((i + 1))
    done
    log "fallback bluetoothd ready=$bt_ready hci0=$([ -e /sys/class/bluetooth/hci0 ] && echo yes || echo no)"
fi

# 2. 已配对手机去掉 BlueZ 默认屏蔽并设为信任，否则离开再回来不会自动回连
if [ "$bt_ready" = 1 ]; then
    if timeout 3 bluetoothctl show 2>/dev/null | grep -q 'Powered: no'; then
        timeout 5 bluetoothctl power on >/dev/null 2>&1 || true
    fi
    for info in /var/lib/bluetooth/*/*/info; do
        [ -f "$info" ] || continue
        grep -q '^\[LinkKey\]' "$info" || continue
        dir=${info%/*}
        mac=${dir##*/}
        if grep -q '^Blocked=true' "$info" || grep -q '^Trusted=false' "$info"; then
            mkdir -p /home/car/bt_pair_backup
            safe=$(echo "$mac" | tr ':' '_')
            cp -a "$info" "/home/car/bt_pair_backup/${safe}.info.$(date +%H%M%S)" 2>/dev/null || true
            log "fix pairing flags for $mac"
            timeout 5 bluetoothctl trust "$mac" >>"$LOG" 2>&1 || true
            timeout 5 bluetoothctl unblock "$mac" >>"$LOG" 2>&1 || true
        fi
    done
fi

# 4. 视频解锁守护（QtCar 每次起来自动重新打补丁）
if [ -f /run/car/vid_watch.pid ] && kill -0 "$(cat /run/car/vid_watch.pid 2>/dev/null)" 2>/dev/null; then
    log "video unlock watcher already running"
elif [ -f /home/car/video_unlock/watch.sh ]; then
    cp -f /home/car/video_unlock/watch.sh /home/car/bin/video-unlock-watch && chmod 755 /home/car/bin/video-unlock-watch || true
    if [ -x /home/car/bin/video-unlock-watch ]; then
        setsid /home/car/bin/video-unlock-watch >>/run/car/video_watch.out 2>&1 </dev/null &
        log "video unlock watcher launched pid=$!"
    fi
fi
# 4b. 个性喇叭/扩音器行车解锁守护（QtCar 每次起来自动重打补丁）
if [ -f /run/car/mp_watch.pid ] && kill -0 "$(cat /run/car/mp_watch.pid 2>/dev/null)" 2>/dev/null; then
    log "megaphone unlock watcher already running"
elif [ -f /home/car/megaphone_unlock/watch.sh ]; then
    cp -f /home/car/megaphone_unlock/watch.sh /home/car/bin/megaphone-unlock-watch && chmod 755 /home/car/bin/megaphone-unlock-watch || true
    if [ -x /home/car/bin/megaphone-unlock-watch ]; then
        setsid /home/car/bin/megaphone-unlock-watch >>/run/car/megaphone_watch.out 2>&1 </dev/null &
        log "megaphone unlock watcher launched pid=$!"
    fi
fi

# 4c. 智能召唤距离 1000m 守护（QtCar 每次起来自动重打补丁）
if [ -f /run/car/summon_watch.pid ] && kill -0 "$(cat /run/car/summon_watch.pid 2>/dev/null)" 2>/dev/null; then
    log "summon unlock watcher already running"
elif [ -f /home/car/summon_unlock/watch.sh ]; then
    cp -f /home/car/summon_unlock/watch.sh /home/car/bin/summon-unlock-watch && chmod 755 /home/car/bin/summon-unlock-watch || true
    if [ -x /home/car/bin/summon-unlock-watch ]; then
        setsid /home/car/bin/summon-unlock-watch >>/run/car/summon_watch.out 2>&1 </dev/null &
        log "summon unlock watcher launched pid=$!"
    fi
fi

# 4d. 哨兵实时画面 hasWebcamLocale 补丁守护（QtCar/QtCarVehicle/QtCarServer 每次起来自动重打）
if [ -f /tmp/sentry_livecam_watch.pid ] && kill -0 "$(cat /tmp/sentry_livecam_watch.pid 2>/dev/null)" 2>/dev/null; then
    log "sentry livecam watcher already running"
elif [ -f /home/car/sentry_livecam/watch.sh ]; then
    cp -f /home/car/sentry_livecam/watch.sh /home/car/bin/sentry-livecam-watch && chmod 755 /home/car/bin/sentry-livecam-watch || true
    if [ -x /home/car/bin/sentry-livecam-watch ]; then
        setsid /home/car/bin/sentry-livecam-watch >>/run/car/sentry_watch.out 2>&1 </dev/null &
        log "sentry livecam watcher launched pid=$!"
    fi
fi

# 4e. 每天北京时间 0 点清理遗留调试进程（只清孤儿调试命令和旧调试临时文件）
if [ -f /run/car/cleanup_junk_watch.pid ] && kill -0 "$(cat /run/car/cleanup_junk_watch.pid 2>/dev/null)" 2>/dev/null; then
    log "cleanup junk watcher already running"
elif [ -f /home/car/bin/cleanup-junk-watch ]; then
    setsid /bin/sh /home/car/bin/cleanup-junk-watch >>/home/car/cleanup_junk/watch.out 2>&1 </dev/null &
    log "cleanup junk watcher launched pid=$!"
fi

# 5. 等 QtCar 和 PipeWire 就绪（restart_media.sh 的前置检查依赖这两项）
PIPEWIRE_RUNTIME_DIR=/var/run/pipewire
PIPEWIRE_CONFIG_NAME=client.conf
export PIPEWIRE_RUNTIME_DIR PIPEWIRE_CONFIG_NAME
i=0
qt=0
pw=0
while [ "$i" -lt 90 ]; do
    pid=$(cat /run/service/qtcar/qtcar.pid 2>/dev/null)
    if [ -n "$pid" ] && kill -0 "$pid" 2>/dev/null; then qt=1; else qt=0; fi
    if timeout 4 /sbin/chpst -u car:car:pipewire:audio /usr/bin/pw-cli ls Node 2>/dev/null | grep -Fq 'node.name = "mediaserver"' &&
       timeout 4 /sbin/chpst -u car:car:pipewire:audio /usr/bin/audioctl stream-dump 2>/dev/null | grep -qx 'ok'; then
        pw=1
    else
        pw=0
    fi
    [ "$qt" = 1 ] && [ "$pw" = 1 ] && break
    sleep 2
    i=$((i + 1))
done
log "wait qtcar=$qt pipewire=$pw loops=$i"

allplay_ok() {
    pgrep -x allplay-rootd >/dev/null 2>&1 || return 1
    pgrep -x carplay-supervi >/dev/null 2>&1 || return 1
    pgrep -x carplay-allplay >/dev/null 2>&1 || return 1
    pgrep -x carplay-view >/dev/null 2>&1 || return 1
    ss -ltn 2>/dev/null | grep -q ':7000 ' || return 1
    [ -S /run/allplay-rootd.sock ] || return 1
    return 0
}

stop_allplay_partial() {
    for n in carplay-supervi carplay-view carplay-allplay allplay-rootd; do
        for p in $(pgrep -x "$n" 2>/dev/null); do
            kill -TERM "$p" 2>/dev/null || true
        done
    done
    sleep 1
    for n in carplay-supervi carplay-view carplay-allplay allplay-rootd; do
        for p in $(pgrep -x "$n" 2>/dev/null); do
            kill -KILL "$p" 2>/dev/null || true
        done
    done
    rm -f /run/allplay-rootd.sock
    umount -l /usr/car/UI/apps 2>/dev/null || true
}

# 6. AllPlay/CarPlay 主程序（失败自动重试）
if allplay_ok; then
    log "allplay already running"
else
    attempt=0
    while [ "$attempt" -lt 12 ]; do
        attempt=$((attempt + 1))
        allplay_ok && break
        stop_allplay_partial
        log "allplay start attempt $attempt"
        /bin/sh /home/car/allplay/start.sh
        rc=$?
        log "start.sh rc=$rc"
        sleep 2
        if allplay_ok; then
            break
        fi
        sleep 3
    done
    if allplay_ok; then
        log "allplay running"
    else
        log "allplay FAILED after retries"
    fi
fi

# 6b. QtCar 重启看门狗：自动重启 AllPlay 并重新注入 CarPlay 图标
GUARD=/home/car/bin/qtcar-guard
if [ -f /run/car/qtcar_guard.pid ] && kill -0 "$(cat /run/car/qtcar_guard.pid 2>/dev/null)" 2>/dev/null; then
    log "qtcar guard already running"
elif [ -x "$GUARD" ]; then
    setsid "$GUARD" >>/home/car/qtcar_guard.log 2>&1 </dev/null &
    log "qtcar guard launched pid=$!"
else
    log "qtcar guard missing or not executable"
fi

# 7. 让 rootd 打开蓝牙、热点、4G 共享
ROOTD=/home/car/allplay/pkg/bin/allplay-rootd
if [ ! -x "$ROOTD" ] || ! pgrep -x allplay-rootd >/dev/null 2>&1; then
    log "rootd not available, skip radio requests"
else
    i=0
    while [ ! -S /run/allplay-rootd.sock ] && [ "$i" -lt 15 ]; do
        sleep 1
        i=$((i + 1))
    done

    if [ "$bt_ready" != 1 ]; then
        timeout 3 bluetoothctl show 2>/dev/null | grep -q 'Controller' && bt_ready=1
    fi
    state_line=$(cat /run/allplay-rootd.state 2>/dev/null || true)
    bt_enabled=$(echo "$state_line" | awk '{print $2}')
    if [ "$bt_enabled" = 1 ] && timeout 3 bluetoothctl show 2>/dev/null | grep -q 'Powered: yes'; then
        log "bluetooth already enabled"
    else
        i=0
        while [ "$i" -lt 12 ]; do
            "$ROOTD" --request bluetooth on >>"$LOG" 2>&1 && break
            sleep 1
            i=$((i + 1))
        done
        sleep 2
    fi
    log "bt state: $(timeout 3 bluetoothctl show 2>/dev/null | grep -E 'Powered:|Discoverable:' | tr '\n' ' ')"

    hs_ok() {
        [ -f /run/allplay-localap/enabled ] || return 1
        iw dev ap0 info 2>/dev/null | grep -q 'type AP' || return 1
        ip addr show ap0 2>/dev/null | grep -q '192.168.66.1/' || return 1
        pgrep -x wpa_sup_ap >/dev/null 2>&1 || return 1
        pgrep -x allplay_dhcpd >/dev/null 2>&1 || return 1
        pgrep -x dnsmasq_ap >/dev/null 2>&1 || return 1
        return 0
    }

    if ip rule show 2>/dev/null | grep -q 'from 192.168.66.0/24'; then
        log "sim-share rule already present"
    else
        "$ROOTD" --request sim-share on >>"$LOG" 2>&1 || true
    fi
    if hs_ok; then
        log "hotspot already enabled"
    else
        "$ROOTD" --request hotspot on >>"$LOG" 2>&1 || true
        i=0
        while [ "$i" -lt 35 ]; do
            hs_ok && break
            sleep 1
            i=$((i + 1))
        done
        if ! hs_ok; then
            log "hotspot fallback: manual start.sh"
            /bin/sh /home/car/carplay_ap/start.sh || log "manual start.sh failed"
            sleep 2
            "$ROOTD" --request hotspot on >>"$LOG" 2>&1 || true
            i=0
            while [ "$i" -lt 25 ]; do
                hs_ok && break
                sleep 1
                i=$((i + 1))
            done
        fi
    fi

    i=0
    while [ "$i" -lt 5 ]; do
        ip rule show 2>/dev/null | grep -q 'from 192.168.66.0/24' && break
        "$ROOTD" --request sim-share on >>"$LOG" 2>&1 || true
        sleep 1
        i=$((i + 1))
    done
    sleep 1
    iw dev ap0 set power_save off 2>/dev/null || true
    log "hotspot_ok=$(hs_ok && echo yes || echo no) ap0=$(iw dev ap0 info 2>/dev/null | awk '/type/{print $2}') powersave=$(iw dev ap0 get power_save 2>/dev/null | awk -F': ' '{print $2}')"
fi

log "state: $(cat /run/allplay-rootd.state 2>/dev/null)"
log "paired_bt: $(grep -hE '^(Trusted|Blocked)=' /var/lib/bluetooth/*/*/info 2>/dev/null | tr '\n' ' ')"

# 8. 蓝牙看门狗：控制器崩溃或掉电时自动重启芯片并重连
if [ -x /home/car/bt_watchdog.sh ]; then
    if [ -f /run/car/bt/bt_watchdog.pid ] && kill -0 "$(cat /run/car/bt/bt_watchdog.pid 2>/dev/null)" 2>/dev/null; then
        log "bt watchdog already running"
    else
        setsid /bin/sh /home/car/bt_watchdog.sh >/home/car/bt_watchdog.out 2>&1 </dev/null &
        log "bt watchdog launched pid=$!"
    fi
fi
log "=== carplay boot done ==="
exit 0
