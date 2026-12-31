#!/bin/sh
set -u
# Keep the whole AllPlay/CarPlay tree in the 1GB apps cgroup. An SSH or udev
# trigger inherits the 200MB udevd cgroup, where carplay-allplay is OOM-killed.
if [ -w /sys/fs/cgroup/memory/apps/cgroup.procs ]; then
    echo $$ > /sys/fs/cgroup/memory/apps/cgroup.procs 2>/dev/null || true
fi
if grep -q ' /home .*noexec' /proc/mounts 2>/dev/null; then
    mount -o remount,exec /home 2>/dev/null || true
fi
ROOT=/home/car/allplay
BASE=$ROOT/pkg
LOG=$ROOT/start.log
mkdir -p "$ROOT/phone-state" /run/car /run/car/tmp /home/car/ap
chmod 1777 /run/car/tmp 2>/dev/null || true
STATE=$ROOT/phone-state
for D in /home/car/phone-state "$BASE/phone-state"; do
    [ -L "$D" ] && rm -f "$D"
    mkdir -p "$D"
done
if ! grep -q ' /home/car/phone-state ' /proc/mounts 2>/dev/null; then
    mount --bind "$STATE" /home/car/phone-state 2>/dev/null || true
fi
if ! grep -q " $BASE/phone-state " /proc/mounts 2>/dev/null; then
    mount --bind "$STATE" "$BASE/phone-state" 2>/dev/null || true
fi
if ! grep -q ' /home/car/ap ' /proc/mounts 2>/dev/null; then
    mount --bind "$BASE" /home/car/ap 2>/dev/null || true
fi
# rootd 内核输入桥接要求 AllPlayView 所在目录必须是 tmpfs；放到 /run/car，避免使用 /tmp。
UI_RUN=/run/car/allplay-ui-apps
mkdir -p "$UI_RUN/AllPlayView" /run/car/allplay
[ -f /run/car/allplay/allplay-appbox.xpin ] || : > /run/car/allplay/allplay-appbox.xpin
[ -e "$BASE/allplay-appbox.xpin" ] || : > "$BASE/allplay-appbox.xpin"
if ! grep -q " $BASE/allplay-appbox.xpin " /proc/mounts 2>/dev/null; then
    mount --bind /run/car/allplay/allplay-appbox.xpin "$BASE/allplay-appbox.xpin" 2>/dev/null || true
fi
umount -l /usr/car/UI/apps 2>/dev/null || true
if ! grep -q " $UI_RUN tmpfs " /proc/mounts 2>/dev/null; then
    mount -t tmpfs -o rw,exec,suid,dev,mode=755,size=128m tmpfs "$UI_RUN" 2>/dev/null || true
fi
if [ ! -f "$UI_RUN/AllPlayView/app.conf" ]; then
    cp -a /usr/car/UI/apps/. "$UI_RUN/" 2>/dev/null || true
    cp -a "$BASE/apps/AllPlayView/." "$UI_RUN/AllPlayView/" 2>/dev/null || true
fi
chmod 755 "$UI_RUN/AllPlayView/libAllPlayView.so" "$UI_RUN/AllPlayView/allplay_sched4.so" 2>/dev/null || true
if ! grep -q ' /usr/car/UI/apps ' /proc/mounts 2>/dev/null; then
    mount --bind "$UI_RUN" /usr/car/UI/apps 2>/dev/null || true
fi
exec >>"$LOG" 2>&1
echo "=== AllPlay start $(date) ==="
start_guard() {
    GUARD=/home/car/bin/qtcar-guard
    [ -x "$GUARD" ] || return 0
    if [ -f /run/car/qtcar_guard.pid ] && kill -0 "$(cat /run/car/qtcar_guard.pid 2>/dev/null)" 2>/dev/null; then
        echo "qtcar guard already running pid=$(cat /run/car/qtcar_guard.pid 2>/dev/null)"
        return 0
    fi
    setsid "$GUARD" >>/home/car/qtcar_guard.log 2>&1 </dev/null &
    echo "qtcar guard launched pid=$!"
}
if pgrep -x allplay-rootd >/dev/null 2>&1; then
    pid=$(pgrep -x allplay-rootd | head -1)
    exe=$(readlink "/proc/$pid/exe" 2>/dev/null || true)
    if [ "$exe" = "$BASE/bin/allplay-rootd" ]; then
        echo "AllPlay already running pid=$pid"
        start_guard
        exit 0
    fi
fi
# Wait briefly for QtCar to publish its pid file after boot.
i=0
while [ ! -s /run/service/qtcar/qtcar.pid ] && [ "$i" -lt 30 ]; do
    sleep 1
    i=$((i+1))
done
cd "$BASE" || exit 1
./restart_media.sh carplay-boot btattach wpa_sup_ap allplay_dhcpd dnsmasq_ap fakecloud_srv video-unlock-wa qtcar-guard
rc=$?
echo "restart_media rc=$rc"
if [ "$rc" -eq 0 ]; then
    start_guard
fi
exit "$rc"
