#!/bin/sh
# 个性喇叭/扩音器行车解锁：独立运行时补丁，不修改 CarPlay 文件。
BASE=${MEGAPHONE_DIR:-/home/car/megaphone_unlock}
mkdir -p /run/car
BIN=$BASE/megaphone_patch
MARK=/run/car/megaphone_unlock.applied
LOG=$BASE/apply.log
ACT=${1:-status}
exec >>"$LOG" 2>&1
echo "=== megaphone $ACT $(date) ==="

if command -v flock >/dev/null 2>&1; then
  exec 9>/run/car/video_unlock_apply.lock
  flock -n 9 || { echo "busy: another QtCar patch is running"; exit 1; }
fi

pid=""
i=0
while [ $i -lt 20 ]; do
  p=$(cat /run/service/qtcar/qtcar.pid 2>/dev/null)
  if [ -n "$p" ] && kill -0 "$p" 2>/dev/null && grep -q '/usr/car/UI/lib/libQtCarGUI.so.1.0.0' /proc/$p/maps 2>/dev/null; then
    pid=$p; break
  fi
  for d in /proc/[0-9]*; do
    [ "$(cat $d/comm 2>/dev/null)" = "QtCar" ] || continue
    p=${d#/proc/}
    if kill -0 "$p" 2>/dev/null && grep -q '/usr/car/UI/lib/libQtCarGUI.so.1.0.0' /proc/$p/maps 2>/dev/null; then
      pid=$p; break
    fi
  done
  [ -n "$pid" ] && break
  i=$((i+1))
  sleep 1
done
if [ -z "$pid" ]; then echo "QtCar not ready"; exit 1; fi
echo "QtCar pid=$pid"

aa_before=$(cat /proc/$pid/attr/current 2>/dev/null)
case "$aa_before" in
  *complain*|*unconfined*) aa_was_relaxed=1 ;;
  *) aa_was_relaxed=0 ;;
esac

aa_restore() {
  if [ "$aa_was_relaxed" = "0" ]; then
    /sbin/apparmor_parser -B -r /etc/apparmor.compiled/usr.car.UI.bin.QtCar
    sleep 0.3
    echo "aa_after=$(cat /proc/$pid/attr/current 2>/dev/null)"
  fi
}
trap 'aa_restore' EXIT HUP INT TERM

if [ "$aa_was_relaxed" = "0" ]; then
  printf 'profile /usr/car/UI/bin/QtCar flags=(complain) {\n}\n' > /run/car/QtCar-megaphone-complain.profile
  /sbin/apparmor_parser -r -T -K /run/car/QtCar-megaphone-complain.profile || { echo "apparmor relax failed"; exit 1; }
  sleep 0.1
  lab=$(cat /proc/$pid/attr/current 2>/dev/null)
  case "$lab" in
    *complain*) echo "aa_relaxed=$lab" ;;
    *) echo "ERROR: AppArmor not complain: $lab"; exit 1 ;;
  esac
fi

"$BIN" "$ACT" "$pid"
rc=$?
if [ $rc -eq 0 ]; then
  st=$(awk '{print $22}' /proc/$pid/stat 2>/dev/null)
  case "$ACT" in
    apply) echo "$pid $st" > "$MARK" ;;
    restore) rm -f "$MARK" ;;
  esac
fi
echo "result=$ACT rc=$rc"
exit $rc