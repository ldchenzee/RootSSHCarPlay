#!/bin/sh
PATH=/sbin:/usr/sbin:/bin:/usr/bin
export PATH
LOG=/home/car/bt_recover.log
RUN=/run/car/bt
mkdir -p "$RUN"
exec >>"$LOG" 2>&1

exec 9>$RUN/bt_recover.lock
flock -n 9 || exit 0

now() { date '+%Y-%m-%d %H:%M:%S'; }
START=$(date +%s)
echo "=== $(now) bt_recover start ==="

# 先压住车机自带蓝牙栈，避免它中途切电打断固件下载
timeout 3 /sbin/sv down qtcar-bluetooth >/dev/null 2>&1 || true
timeout 3 /sbin/sv down btd >/dev/null 2>&1 || true
timeout 3 /sbin/sv down btd-rear >/dev/null 2>&1 || true
pkill -TERM -x QtCarBluetooth 2>/dev/null || true
pkill -TERM -x btd 2>/dev/null || true

if [ -x /home/car/apply_btfix.sh ]; then
    /bin/sh /home/car/apply_btfix.sh >/dev/null 2>&1 || true
fi
echo 0 >$RUN/bt_recover_ready

healthy() {
    [ -e /sys/class/bluetooth/hci0 ] &&
    pgrep -x btattach >/dev/null 2>&1 &&
    timeout 2 /sbin/sv status btattach 2>/dev/null | grep -q '^run:' &&
    timeout 3 bluetoothctl show 2>/dev/null | grep -q 'Powered: yes'
}

if healthy; then
    echo 1 >$RUN/bt_recover_ready
    echo "=== $(now) bt_recover done ready=1 already=yes power=$(timeout 2 /usr/bin/bt-power state 2>/dev/null) ==="
    exit 0
fi

# 先发停服请求但不阻塞等待；无响应的 btattach 直接 TERM/KILL，避免 sv down 卡住几十秒
( timeout 2 /sbin/sv down btattach >/dev/null 2>&1 || true ) &
sleep 1
pkill -TERM -x btattach 2>/dev/null || true
sleep 1
pkill -KILL -x btattach 2>/dev/null || true
timeout 3 /sbin/sv down bluetoothd >/dev/null 2>&1 || true

run_power() {
    action="$1"
    timeout 8 /usr/bin/bt-power "$action" >$RUN/bt_power_last.log 2>&1
    rc=$?
    if [ "$rc" -eq 75 ]; then
        sleep 2
        timeout 8 /usr/bin/bt-power "$action" >$RUN/bt_power_last.log 2>&1
        rc=$?
    fi
    if [ "$rc" -ne 0 ]; then
        echo "bt-power $action failed rc=$rc: $(tail -1 $RUN/bt_power_last.log 2>/dev/null)"
    fi
    return "$rc"
}

# 断电 2 秒再上电；新版 bt-power-mcu 对 sv stop 加了超时，不会再长时间占住电源锁
run_power cycle
sleep 2

if ! pgrep -x btattach >/dev/null 2>&1 && [ -x /etc/sv/btattach/run ]; then
    timeout 4 /sbin/sv start btattach >/dev/null 2>&1 || true
fi
timeout 3 /sbin/sv up bluetoothd >/dev/null 2>&1 || true

i=0
ready=0
while [ "$i" -lt 25 ]; do
    if [ -e /sys/class/bluetooth/hci0 ]; then
        if timeout 2 bluetoothctl show 2>/dev/null | grep -q 'Powered: yes'; then
            ready=1
            break
        fi
        if timeout 2 bluetoothctl show 2>/dev/null | grep -q 'Controller'; then
            timeout 3 bluetoothctl power on >/dev/null 2>&1 || true
        fi
    else
        if ! pgrep -x btattach >/dev/null 2>&1 && [ -x /etc/sv/btattach/run ]; then
            timeout 3 /sbin/sv start btattach >/dev/null 2>&1 || true
        fi
        timeout 2 /sbin/sv up bluetoothd >/dev/null 2>&1 || true
    fi
    sleep 1
    i=$((i + 1))
done

if [ "$ready" = 1 ]; then
    for info in /var/lib/bluetooth/*/*/info; do
        [ -f "$info" ] || continue
        grep -q '^\[LinkKey\]' "$info" || continue
        dir=${info%/*}
        mac=${dir##*/}
        if grep -q '^Blocked=true' "$info" || grep -q '^Trusted=false' "$info"; then
            mkdir -p /home/car/bt_pair_backup
            safe=$(echo "$mac" | tr ':' '_')
            cp -a "$info" "/home/car/bt_pair_backup/${safe}.info.$(date +%H%M%S)" 2>/dev/null || true
            echo "fix pairing flags for $mac"
            timeout 5 bluetoothctl trust "$mac" >/dev/null 2>&1 || true
            timeout 5 bluetoothctl unblock "$mac" >/dev/null 2>&1 || true
        fi
    done
fi

elapsed=$(( $(date +%s) - START ))
echo "$ready" >$RUN/bt_recover_ready
echo "=== $(now) bt_recover done ready=$ready elapsed=${elapsed}s power=$(timeout 2 /usr/bin/bt-power state 2>/dev/null) hci0=$([ -e /sys/class/bluetooth/hci0 ] && echo yes || echo no) ==="
[ "$ready" = 1 ]