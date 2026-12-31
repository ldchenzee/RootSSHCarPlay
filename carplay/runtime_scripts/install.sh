#!/bin/sh
# CarPlay 傻瓜版一键安装脚本（由 RootSSH工具.exe 上传并执行，必须 root）
# 适配：Car HW4.0 车机 200.11（实测可用）；其它车机版本可安装，但需自行调试。
set -u
PATH=/sbin:/usr/sbin:/bin:/usr/bin
export PATH
DIR=$(cd "$(dirname "$0")" && pwd)
SRC="$DIR/home/car"
LOG=/tmp/carplay_install.log
: > "$LOG" 2>/dev/null || true
say() { echo "$*"; echo "$*" >> "$LOG" 2>/dev/null || true; }
fail() { say "ERROR: $*"; exit 1; }

[ "$(id -u)" = "0" ] || fail "需要 root 权限"
ARCH=$(uname -m 2>/dev/null || echo unknown)
[ "$ARCH" = "x86_64" ] || fail "只支持 x86_64 车机（当前 $ARCH），其他架构需自行调试"
for x in tar gzip md5sum pgrep timeout ss iw bluetoothctl; do
  command -v "$x" >/dev/null 2>&1 || fail "车机缺少命令：$x"
done
for f in /usr/car/UI/lib/libQtCarGUI.so.1.0.0 /usr/car/UI/bin/QtCar /sbin/runmode_helper; do
  [ -e "$f" ] || fail "未找到 $f，当前车机可能不是支持的 x86_64 平台（需自行调试）"
done
GUI_MD5=$(md5sum /usr/car/UI/lib/libQtCarGUI.so.1.0.0 2>/dev/null | awk '{print $1}')
if [ "$GUI_MD5" = "987e27283d433572231e6212768b82eb" ]; then
  say "OK 车机校验通过：HW4.0 车机 200.11（实测可用）"
else
  say "WARN 当前不是 200.11 实测版本（libQtCarGUI md5=$GUI_MD5），继续安装；其它车机版本需自行调试"
fi

# 检查安装包完整性
for f in \
  allplay/start.sh \
  allplay/pkg/restart_media.sh \
  allplay/pkg/bin/allplay-rootd \
  allplay/pkg/bin/allplay-ota-guard \
  allplay/pkg/bin/carplay-view \
  allplay/pkg/bin/carplay-allplay \
  allplay/pkg/bin/carplay-supervisor \
  allplay/pkg/bin/allplay-usb \
  allplay/pkg/inject/allplay_sched4.so \
  allplay/pkg/inject/ptrace_call \
  allplay/pkg/apps/AllPlayView/allplay.png \
  allplay/pkg/apps/AllPlayView/app.conf \
  allplay/pkg/apps/AllPlayView/libAllPlayView.so \
  carplay_boot.sh bt_recover.sh bt_watchdog.sh \
  carplay_ap/allplay-dhcpd carplay_ap/start.sh carplay_ap/stop.sh \
  fakecloud/fakecloud fakecloud/payload.json fakecloud/root-emsign.pem \
  fakecloud_start.sh \
  video_unlock/watch.sh video_unlock/apply.sh video_unlock/switch.sh video_unlock/restore.sh video_unlock/video_patch \
  megaphone_unlock/watch.sh megaphone_unlock/megaphone_ctl.sh megaphone_unlock/switch.sh megaphone_unlock/megaphone_patch \
  bin/qtcar-guard; do
  [ -s "$SRC/$f" ] || fail "安装包缺少文件：$f"
done
say "OK 安装包完整性检查通过"

HOME_KB=$(df -Pk /home 2>/dev/null | awk 'NR==2 {print $4}')
TMP_KB=$(df -Pk /tmp 2>/dev/null | awk 'NR==2 {print $4}')
case "${HOME_KB:-0}" in ''|*[!0-9]*) HOME_KB=0 ;; esac
case "${TMP_KB:-0}" in ''|*[!0-9]*) TMP_KB=0 ;; esac
[ "$HOME_KB" -ge 81920 ] || fail "车机 /home 可用空间不足（至少需要 80MB）"
[ "$TMP_KB" -ge 102400 ] || fail "车机 /tmp 可用空间不足（至少需要 100MB）"

# 1) 备份旧版本（保留配对状态 phone-state，不备份日志/旧备份）
TS=$(date +%Y%m%d-%H%M%S 2>/dev/null || date +%s)
BK=/home/car/carplay_backup_$TS
mkdir -p "$BK" || fail "无法创建备份目录"
for f in carplay_boot.sh bt_recover.sh bt_watchdog.sh carplay_ap fakecloud fakecloud_start.sh video_unlock megaphone_unlock allplay; do
  if [ -e "/home/car/$f" ]; then
    cp -a "/home/car/$f" "$BK/" 2>/dev/null || true
  fi
done
rm -rf "$BK/allplay/phone-state" 2>/dev/null || true
rm -f "$BK/video_unlock/"*.log "$BK/megaphone_unlock/"*.log 2>/dev/null || true
rm -rf "$BK/allplay/pkg/bin"/backup_before_* 2>/dev/null || true
rm -f "$BK/allplay/pkg/bin/"*.bak* "$BK/allplay/pkg/"restart_media.sh.bak* 2>/dev/null || true
if [ -f /home/car/bin/qtcar-guard ]; then
  mkdir -p "$BK/bin" 2>/dev/null || true
  cp -a /home/car/bin/qtcar-guard "$BK/bin/" 2>/dev/null || true
fi
say "OK 已备份旧版本到 $BK"

# 2) 停掉旧 CarPlay 相关进程（假云端保持运行，重新安装不影响它）
stop_pidfile() {
  pf="$1"
  [ -f "$pf" ] || return 0
  p=$(cat "$pf" 2>/dev/null)
  case "$p" in ''|*[!0-9]*) return 0 ;; esac
  kill -TERM -"$p" 2>/dev/null || kill -TERM "$p" 2>/dev/null || true
}
for pf in /tmp/video_unlock_watch.pid /tmp/megaphone_unlock_watch.pid /tmp/bt_watchdog.pid \
          /run/car/vid_watch.pid /run/car/mp_watch.pid /run/car/bt/bt_watchdog.pid \
          /run/car/carplay_boot.pid /run/car/qtcar_guard.pid; do
  stop_pidfile "$pf"
done
if [ -f /tmp/carplay_boot.pid ]; then
  p=$(cat /tmp/carplay_boot.pid 2>/dev/null)
  case "$p" in ''|*[!0-9]*) ;; *) kill -TERM "$p" 2>/dev/null || true ;; esac
fi
for n in carplay-supervi carplay-view carplay-allplay allplay-rootd allplay-ota-gua allplay-usb qtcar-guard carplay-boot; do
  for p in $(pgrep -x "$n" 2>/dev/null); do kill -TERM "$p" 2>/dev/null || true; done
done
pkill -TERM -f '/home/car/carplay_boot.sh' 2>/dev/null || true
pkill -TERM -f '/home/car/bin/qtcar-guard' 2>/dev/null || true
sleep 1
for n in carplay-supervi carplay-view carplay-allplay allplay-rootd allplay-ota-gua allplay-usb qtcar-guard carplay-boot; do
  for p in $(pgrep -x "$n" 2>/dev/null); do kill -KILL "$p" 2>/dev/null || true; done
done
pkill -KILL -f '/home/car/carplay_boot.sh' 2>/dev/null || true
pkill -KILL -f '/home/car/bin/qtcar-guard' 2>/dev/null || true
rm -f /tmp/video_unlock_watch.pid /tmp/megaphone_unlock_watch.pid /tmp/bt_watchdog.pid /tmp/carplay_boot.pid /tmp/carplay_boot.launch.pid /run/allplay-rootd.sock \
      /run/car/vid_watch.pid /run/car/mp_watch.pid /run/car/carplay_boot.pid /run/car/qtcar_guard.pid 2>/dev/null || true
umount -l /usr/car/UI/apps /run/car/allplay-ui-apps /home/car/ap /home/car/phone-state /home/car/allplay/pkg/phone-state /home/car/allplay/pkg/allplay-appbox.xpin 2>/dev/null || true
rm -rf /tmp/allplay-car /run/car/allplay-ui-apps 2>/dev/null || true
say "OK 已停止旧 CarPlay 进程"

# 3) 记录用户现有开关状态（更新时保留；全新安装默认两项都开）
VIDEO_FLAG=""
[ -f /home/car/video_unlock/enabled ] && VIDEO_FLAG=$(cat /home/car/video_unlock/enabled 2>/dev/null)
MEGA_FLAG=""
[ -f /home/car/megaphone_unlock/enabled ] && MEGA_FLAG=$(cat /home/car/megaphone_unlock/enabled 2>/dev/null)

mkdir -p /home/car/allplay /home/car/carplay_ap /home/car/fakecloud /home/car/video_unlock /home/car/megaphone_unlock /home/car/bin || fail "创建目录失败"

# 3a) AllPlay / CarPlay 主程序：只替换 pkg 和 start.sh，保留 phone-state 配对状态
rm -rf /home/car/allplay/pkg || fail "清理旧 pkg 失败"
cp -a "$SRC/allplay/pkg" /home/car/allplay/pkg || fail "复制 allplay/pkg 失败"
cp -f "$SRC/allplay/start.sh" /home/car/allplay/start.sh || fail "复制 allplay/start.sh 失败"
chmod 755 /home/car/allplay/start.sh /home/car/allplay/pkg/restart_media.sh
find /home/car/allplay/pkg/bin -type f -exec chmod 755 {} \; 2>/dev/null || true
find /home/car/allplay/pkg/inject -type f -exec chmod 755 {} \; 2>/dev/null || true
chmod 644 /home/car/allplay/pkg/apps/AllPlayView/app.conf /home/car/allplay/pkg/apps/AllPlayView/allplay.png 2>/dev/null || true
chmod 755 /home/car/allplay/pkg/apps/AllPlayView/libAllPlayView.so 2>/dev/null || true
chown -R root:root /home/car/allplay/pkg /home/car/allplay/start.sh 2>/dev/null || true
mkdir -p /home/car/allplay/phone-state
chown -R car:car /home/car/allplay/phone-state 2>/dev/null || true
chmod 700 /home/car/allplay/phone-state

# 3b) 顶层脚本
for f in carplay_boot.sh bt_recover.sh bt_watchdog.sh fakecloud_start.sh; do
  cp -f "$SRC/$f" "/home/car/$f" || fail "复制 $f 失败"
  chmod 755 "/home/car/$f"
  chown root:root "/home/car/$f" 2>/dev/null || true
done
cp -f "$SRC/bin/qtcar-guard" /home/car/bin/qtcar-guard || fail "复制 bin/qtcar-guard 失败"
chmod 755 /home/car/bin/qtcar-guard
chown root:root /home/car/bin/qtcar-guard 2>/dev/null || true

# 3c) 热点 AP 组件
for f in allplay-dhcpd start.sh stop.sh; do
  cp -f "$SRC/carplay_ap/$f" "/home/car/carplay_ap/$f" || fail "复制 carplay_ap/$f 失败"
done
chmod 755 /home/car/carplay_ap/allplay-dhcpd /home/car/carplay_ap/start.sh /home/car/carplay_ap/stop.sh
chown -R root:root /home/car/carplay_ap 2>/dev/null || true

# 3d) 假云端（保留原车已有 sysca.orig.crt；全新车首次启动时自动从系统 CA 备份生成）
for f in fakecloud payload.json root-emsign.pem; do
  cp -f "$SRC/fakecloud/$f" "/home/car/fakecloud/$f" || fail "复制 fakecloud/$f 失败"
done
chmod 755 /home/car/fakecloud/fakecloud
chmod 644 /home/car/fakecloud/payload.json /home/car/fakecloud/root-emsign.pem
[ -f /home/car/fakecloud/sysca.orig.crt ] && chmod 644 /home/car/fakecloud/sysca.orig.crt
chown -R root:root /home/car/fakecloud 2>/dev/null || true

# 3e) 行驶中观看剧场 / 行驶中可用扩音：保留已有开关值，全新安装默认开启
for d in video_unlock megaphone_unlock; do
  for f in "$SRC/$d/"*; do
    [ -f "$f" ] || continue
    bn=$(basename "$f")
    [ "$bn" = "enabled" ] && continue
    cp -f "$f" "/home/car/$d/$bn" || fail "复制 $d/$bn 失败"
  done
done
chmod 755 /home/car/video_unlock/*.sh /home/car/video_unlock/video_patch 2>/dev/null || true
chmod 755 /home/car/megaphone_unlock/*.sh /home/car/megaphone_unlock/megaphone_patch 2>/dev/null || true
if [ -n "$VIDEO_FLAG" ]; then
  printf '%s\n' "$VIDEO_FLAG" > /home/car/video_unlock/enabled
else
  cp -f "$SRC/video_unlock/enabled" /home/car/video_unlock/enabled || printf '1\n' > /home/car/video_unlock/enabled
fi
if [ -n "$MEGA_FLAG" ]; then
  printf '%s\n' "$MEGA_FLAG" > /home/car/megaphone_unlock/enabled
else
  cp -f "$SRC/megaphone_unlock/enabled" /home/car/megaphone_unlock/enabled || printf '1\n' > /home/car/megaphone_unlock/enabled
fi
chmod 644 /home/car/video_unlock/enabled /home/car/megaphone_unlock/enabled
chown -R root:root /home/car/video_unlock /home/car/megaphone_unlock 2>/dev/null || true

# 3f) 给现有 fixip.sh 补上 CarPlay 开机自启钩子（新 U 盘下载的模板已自带，这里双保险）
if [ -f /home/car/fixip.sh ] && ! grep -q "开机自动拉起 CarPlay 全链路" /home/car/fixip.sh 2>/dev/null; then
  cat >> /home/car/fixip.sh <<'EOF'
# 开机自动拉起 CarPlay 全链路（由一键部署写入）
if [ -f /home/car/carplay_boot.sh ]; then
  mkdir -p /run/car
  bp=""
  [ -f /run/car/carplay_boot.pid ] && bp=$(cat /run/car/carplay_boot.pid 2>/dev/null)
  if [ -n "$bp" ] && kill -0 "$bp" 2>/dev/null; then
    log "carplay_boot already running pid=$bp"
  else
    setsid /bin/sh /home/car/carplay_boot.sh >>/home/car/carplay_boot.log 2>&1 </dev/null &
    log "carplay_boot launched pid=$!"
  fi
fi
EOF
  chmod 755 /home/car/fixip.sh
  say "OK 已补充 fixip.sh 的 CarPlay 开机自启钩子"
fi

printf 'version=20261229_ota_guard\ncompat=200.11 实测可用；其它车机版本需自行调试\ninstalled=%s\n' "$(date '+%Y-%m-%d %H:%M:%S' 2>/dev/null || date)" > /home/car/carplay_install.info
say "OK 文件安装完成"

# 只保留最近 3 份自动备份
i=0
for d in $(ls -dt /home/car/carplay_backup_* 2>/dev/null); do
  i=$((i + 1))
  [ "$i" -gt 3 ] && rm -rf "$d" 2>/dev/null || true
done

# 4) 后台启动 CarPlay 全链路（蓝牙 -> 热点 -> CarPlay -> 假云端 -> 解锁守护）
rm -f /tmp/carplay_boot.pid /tmp/carplay_boot.launch.pid /run/car/carplay_boot.pid
: > /home/car/carplay_boot.log 2>/dev/null || true
mkdir -p /run/car
setsid /bin/sh /home/car/carplay_boot.sh >>/home/car/carplay_boot.log 2>&1 </dev/null &
LPID=$!
echo "$LPID" > /tmp/carplay_boot.launch.pid
say "OK 已启动 CarPlay 全链路（pid=$LPID），后台继续初始化"
exit 0