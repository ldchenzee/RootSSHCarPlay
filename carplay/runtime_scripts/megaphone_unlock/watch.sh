#!/bin/sh
# QtCar 重启后自动重新打上个性喇叭/扩音器行车解锁补丁。
BASE=${MEGAPHONE_DIR:-/home/car/megaphone_unlock}
mkdir -p /run/car
PIDFILE=/run/car/mp_watch.pid
MARK=/run/car/megaphone_unlock.applied
LOG=$BASE/watch.log

if [ -w /sys/fs/cgroup/memory/apps/cgroup.procs ]; then
  echo $$ > /sys/fs/cgroup/memory/apps/cgroup.procs 2>/dev/null || true
fi

is_enabled() {
  [ -f "$BASE/enabled" ] && [ "$(cat "$BASE/enabled" 2>/dev/null)" = "1" ]
}

if [ -f "$PIDFILE" ]; then
  oldpid=$(cat "$PIDFILE" 2>/dev/null)
  if [ -n "$oldpid" ] && kill -0 "$oldpid" 2>/dev/null; then exit 0; fi
fi
echo $$ > "$PIDFILE"
cleanup() {
  if [ "$(cat "$PIDFILE" 2>/dev/null)" = "$$" ]; then rm -f "$PIDFILE"; fi
  exit 0
}
trap cleanup TERM INT HUP
echo "=== megaphone watch start $(date) pid=$$ ===" >> "$LOG"

while true; do
  if ! is_enabled; then
    echo "$(date) disabled, watcher exiting" >> "$LOG"
    cleanup
  fi
  pid=$(cat /run/service/qtcar/qtcar.pid 2>/dev/null)
  if [ -z "$pid" ] || ! kill -0 "$pid" 2>/dev/null; then
    pid=""
    for d in /proc/[0-9]*; do
      [ "$(cat $d/comm 2>/dev/null)" = "QtCar" ] || continue
      p=${d#/proc/}
      if kill -0 "$p" 2>/dev/null; then pid=$p; break; fi
    done
  fi
  if [ -n "$pid" ] && kill -0 "$pid" 2>/dev/null; then
    if grep -q '/usr/car/UI/lib/libQtCarGUI.so.1.0.0' /proc/$pid/maps 2>/dev/null; then
      st=$(awk '{print $22}' /proc/$pid/stat 2>/dev/null)
      cur="$pid $st"
      old=$(cat "$MARK" 2>/dev/null)
      if [ "$old" != "$cur" ]; then
        echo "$(date) new QtCar $cur, applying" >> "$LOG"
        sleep 2
        is_enabled || continue
        /bin/sh "$BASE/megaphone_ctl.sh" apply
        rc=$?
        if [ $rc -ne 0 ]; then echo "$(date) apply failed rc=$rc, retry" >> "$LOG"; sleep 3; fi
      fi
    fi
  fi
  sleep 2
done