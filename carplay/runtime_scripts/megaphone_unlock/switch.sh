#!/bin/sh
# 设置页“行驶中可用扩音”开关的统一入口。
BASE=${ALLPLAY_MEGAPHONE_DIR:-/home/car/megaphone_unlock}
mkdir -p /run/car
PIDFILE=/run/car/mp_watch.pid
MODE=$1
LOG=$BASE/switch.log
exec >>"$LOG" 2>&1
echo "=== switch $MODE $(date) ==="

write_flag() {
  umask 022
  printf '%s\n' "$1" > "$BASE/.enabled.$$" || return 1
  chmod 644 "$BASE/.enabled.$$" || return 1
  mv -f "$BASE/.enabled.$$" "$BASE/enabled" || return 1
}

case "$MODE" in
on)
  write_flag 1 || { echo "write flag failed"; exit 1; }
  /bin/sh "$BASE/megaphone_ctl.sh" apply
  rc=$?
  if [ $rc -ne 0 ]; then
    echo "apply failed rc=$rc"
    exit $rc
  fi
  if [ -f "$PIDFILE" ]; then
    oldpid=$(cat "$PIDFILE" 2>/dev/null)
    if [ -n "$oldpid" ] && kill -0 "$oldpid" 2>/dev/null; then
      echo "watcher already running pid=$oldpid"
      exit 0
    fi
  fi
  setsid /bin/sh "$BASE/watch.sh" >>"$BASE/watch.log" 2>&1 </dev/null &
  echo "watcher started"
  exit 0
  ;;
off)
  write_flag 0 || { echo "write flag failed"; exit 1; }
  if [ -f "$PIDFILE" ]; then
    oldpid=$(cat "$PIDFILE" 2>/dev/null)
    if [ -n "$oldpid" ] && kill -0 "$oldpid" 2>/dev/null; then
      i=0
      while [ $i -lt 50 ] && kill -0 "$oldpid" 2>/dev/null; do
        sleep 0.1
        i=$((i+1))
      done
      if kill -0 "$oldpid" 2>/dev/null; then
        kill -TERM -"$oldpid" 2>/dev/null || kill -TERM "$oldpid" 2>/dev/null
        sleep 0.5
        kill -KILL -"$oldpid" 2>/dev/null || kill -KILL "$oldpid" 2>/dev/null
      fi
    fi
    rm -f "$PIDFILE"
  fi
  /bin/sh "$BASE/megaphone_ctl.sh" restore
  rc=$?
  exit $rc
  ;;
*)
  echo "usage: switch.sh on|off"
  exit 2
  ;;
esac