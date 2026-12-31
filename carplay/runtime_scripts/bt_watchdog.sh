#!/bin/sh
PATH=/sbin:/usr/sbin:/bin:/usr/bin
export PATH
LOG=/home/car/bt_watchdog.log
RUN=/run/car/bt
mkdir -p "$RUN"
exec 9>"$RUN/bt_watchdog.lock"
flock -n 9 || exit 0
echo $$ >$RUN/bt_watchdog.pid
trap 'rm -f $RUN/bt_watchdog.pid' EXIT
log() { echo "$(date '+%Y-%m-%d %H:%M:%S') $*" >> "$LOG"; }
log "bt_watchdog start pid=$$"

fails=0
while true; do
    # 车机自带蓝牙栈被唤醒会频繁切电，必须压住
    if timeout 3 /sbin/sv status qtcar-bluetooth 2>/dev/null | grep -q '^run:' || \
       timeout 3 /sbin/sv status btd 2>/dev/null | grep -q '^run:'; then
        log "car bt stack detected, stopping"
        timeout 3 /sbin/sv down qtcar-bluetooth >/dev/null 2>&1 || true
        timeout 3 /sbin/sv down btd >/dev/null 2>&1 || true
        timeout 3 /sbin/sv down btd-rear >/dev/null 2>&1 || true
    fi

    ok=1
    if [ ! -e /sys/class/bluetooth/hci0 ] || ! pgrep -x btattach >/dev/null 2>&1; then
        ok=0
    fi
    if [ "$ok" = 1 ] && ! timeout 3 /usr/bin/bt-power state 2>/dev/null | grep -q 'on'; then
        ok=0
    fi
    if [ "$ok" = 1 ] && ! timeout 4 bluetoothctl show 2>/dev/null | grep -q 'Powered: yes'; then
        ok=0
    fi

    if [ "$ok" = 1 ]; then
        if [ "$fails" -gt 0 ]; then
            log "bt healthy after $fails recovery attempt(s)"
            fails=0
        fi
        if ! timeout 4 bluetoothctl devices Connected 2>/dev/null | grep -q '^Device '; then
            for mac in $(timeout 4 bluetoothctl devices Paired 2>/dev/null | awk '{print $2}'); do
                timeout 6 bluetoothctl connect "$mac" >/dev/null 2>&1 || true
            done
        fi
        sleep 20
        continue
    fi

    fails=$((fails + 1))
    log "bt unhealthy, recovering (attempt $fails)"
    timeout 60 /bin/sh /home/car/bt_recover.sh >/dev/null 2>&1 || true
    if [ "$(cat $RUN/bt_recover_ready 2>/dev/null || echo 0)" = "1" ]; then
        log "bt recovery succeeded"
        fails=0
        sleep 10
        continue
    fi
    if [ "$fails" -le 1 ]; then
        delay=20
    elif [ "$fails" -eq 2 ]; then
        delay=30
    elif [ "$fails" -eq 3 ]; then
        delay=45
    else
        delay=60
    fi
    log "bt recovery failed, retry in ${delay}s"
    sleep "$delay"
done