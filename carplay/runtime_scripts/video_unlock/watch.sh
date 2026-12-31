#!/bin/sh
BASE=${ALLPLAY_VIDEO_DIR:-/home/car/video_unlock}
mkdir -p /run/car
PIDFILE=/run/car/vid_watch.pid
MARK=/run/car/video_unlock.applied
LOG=$BASE/watch.log

is_enabled() {
  [ ! -f "$BASE/enabled" ] || [ "$(cat "$BASE/enabled" 2>/dev/null)" != "0" ]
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
echo "=== watch start $(date) pid=$$ ===" >> "$LOG"

while true; do
  if ! is_enabled; then
    echo "$(date) disabled by settings, watcher exiting" >> "$LOG"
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
        /bin/sh "$BASE/apply.sh"
        rc=$?
        if [ $rc -ne 0 ]; then echo "$(date) apply failed rc=$rc, retry" >> "$LOG"; sleep 3; fi
      fi
    fi
  fi
  sleep 2
done
