#!/bin/sh
# 取消行驶中观看剧场：把当前 QtCar 的 4 个视频函数写回原始指令。
BASE=${ALLPLAY_VIDEO_DIR:-/home/car/video_unlock}
mkdir -p /run/car
MARK=/run/car/video_unlock.applied
LOG=$BASE/apply.log
exec >>"$LOG" 2>&1
echo "=== restore $(date) ==="

ROOTD=${ALLPLAY_ROOTD_BIN:-/home/car/allplay/pkg/bin/allplay-rootd}
if [ ! -x "$ROOTD" ]; then
  ROOTD=/home/car/allplay/pkg/bin/allplay-rootd
fi
if [ ! -x "$ROOTD" ]; then
  echo "rootd binary not found; cannot restore"
  exit 1
fi

"$ROOTD" --video-restore
rc=$?
if [ $rc -eq 0 ]; then
  rm -f "$MARK"
  echo "restore OK"
else
  echo "restore FAIL rc=$rc"
fi
exit $rc
