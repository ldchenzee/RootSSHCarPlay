#!/bin/sh
# 视频解锁运行时补丁：libQtCarGUI 12 处剧场/视频/全屏补丁点由 video_patch 写入
# 由设置页“行驶中观看剧场”开关与 watch.sh 共同驱动；enabled=0 时不打补丁。
BASE=${ALLPLAY_VIDEO_DIR:-/home/car/video_unlock}
BIN=/tmp/video_patch
LOG=$BASE/apply.log
MARK=/tmp/video_unlock.applied
exec >>"$LOG" 2>&1
echo "=== apply $(date) ==="

if [ -f "$BASE/enabled" ] && [ "$(cat "$BASE/enabled" 2>/dev/null)" = "0" ]; then
  echo "disabled by settings"
  exit 0
fi

if command -v flock >/dev/null 2>&1; then
  exec 9>/tmp/video_unlock_apply.lock
  flock -n 9 || { echo "another apply is running"; exit 0; }
fi

cp -f "$BASE/video_patch" "$BIN" || { echo "copy failed"; exit 1; }
chmod 755 "$BIN" || exit 1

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

st=$(awk '{print $22}' /proc/$pid/stat 2>/dev/null)
cur="$pid $st"
if [ "$(cat "$MARK" 2>/dev/null)" = "$cur" ]; then
  echo "already applied $cur"
  exit 0
fi

printf 'profile /usr/car/UI/bin/QtCar flags=(complain) {\n}\n' > /tmp/QtCar.complain.profile
/sbin/apparmor_parser -r -T -K /tmp/QtCar.complain.profile
lab=$(cat /proc/$pid/attr/current 2>/dev/null)
echo "aa_before=$lab"
case "$lab" in
  *complain*) ;;
  *) echo "ERROR: AppArmor not complain"; exit 1;;
esac

"$BIN" "$pid"
rc=$?
/sbin/apparmor_parser -B -r /etc/apparmor.compiled/usr.car.UI.bin.QtCar
sleep 1
echo "aa_after=$(cat /proc/$pid/attr/current 2>/dev/null)"
if [ $rc -eq 0 ] && kill -0 "$pid" 2>/dev/null; then
  st=$(awk '{print $22}' /proc/$pid/stat 2>/dev/null)
  echo "$pid $st" > "$MARK"
  echo "OK pid=$pid start=$st"
  exit 0
fi
echo "FAIL rc=$rc"
exit 1
