#!/bin/sh
# 车机开机自动拉起：独立 sshd(2222) + 反向 SSH 隧道守护
# 持久文件放 /home/car，运行时 pid/日志放 /run/car
mkdir -p /run/car /run/car/bt /run/car/tmp /home/car/bin
if grep -q ' /home .*noexec' /proc/mounts 2>/dev/null; then
  mount -o remount,exec /home 2>/dev/null || true
fi
chmod 1777 /run/car/tmp 2>/dev/null || true
mkdir -p /home/car/ap
if [ -d /home/car/allplay/pkg ]; then
  grep -q ' /home/car/ap ' /proc/mounts 2>/dev/null || mount --bind /home/car/allplay/pkg /home/car/ap 2>/dev/null || true
fi
STATE=/home/car/allplay/phone-state
if [ -d /home/car/allplay ]; then
  mkdir -p "$STATE" /home/car/phone-state
  grep -q ' /home/car/phone-state ' /proc/mounts 2>/dev/null || mount --bind "$STATE" /home/car/phone-state 2>/dev/null || true
  if [ -d /home/car/allplay/pkg ]; then
    mkdir -p /home/car/allplay/pkg/phone-state
    grep -q ' /home/car/allplay/pkg/phone-state ' /proc/mounts 2>/dev/null || mount --bind "$STATE" /home/car/allplay/pkg/phone-state 2>/dev/null || true
  fi
fi
RES=/run/car/rev_res.txt
: > "$RES"
log(){ echo "$@" >> "$RES"; }
log "=== fixip setup $(date) ==="
log "uid=$(id)"

mkdir -p /home/car/.ssh /root/.ssh /var/run/sshd
chmod 755 /var/run/sshd 2>/dev/null

cat > /home/car/.ssh/authorized_keys <<'EOF'
__CAR_PUBKEY__
EOF
cp /home/car/.ssh/authorized_keys /root/.ssh/authorized_keys
chmod 700 /home/car/.ssh /root/.ssh
chmod 600 /home/car/.ssh/authorized_keys /root/.ssh/authorized_keys

cat > /home/car/.ssh/id_rev <<'EOF'
__REV_PRIVKEY__
EOF
chmod 600 /home/car/.ssh/id_rev

cat > /home/car/.ssh/sshd_car.conf <<'EOF'
Port 2222
ListenAddress 0.0.0.0
HostKey /var/etc/ssh/ssh_host_ed25519_key
HostKey /var/etc/ssh/ssh_host_ecdsa_key
PermitRootLogin yes
PubkeyAuthentication yes
PasswordAuthentication no
KbdInteractiveAuthentication no
AuthorizedKeysFile /home/car/.ssh/authorized_keys
StrictModes no
PidFile /run/car/sshd_car.pid
Subsystem sftp internal-sftp
EOF
chmod 600 /home/car/.ssh/sshd_car.conf
chown -R car:car /home/car/.ssh

cat > /home/car/revwatch.sh.new <<'EOF'
#!/bin/sh
PIDFILE=/run/car/revwatch.pid
if [ -f "$PIDFILE" ]; then
  P=$(cat "$PIDFILE" 2>/dev/null)
  if [ -n "$P" ] && kill -0 "$P" 2>/dev/null; then exit 0; fi
fi
echo $$ > "$PIDFILE"
trap 'rm -f "$PIDFILE"' EXIT
LOG=/home/car/revwatch.log
SSH=/usr/bin/ssh
KEY=/home/car/.ssh/id_rev
CONF=/home/car/.ssh/sshd_car.conf
echo "=== revwatch start $(date) ===" >> "$LOG"
while true; do
  mkdir -p /var/run/sshd
  chmod 755 /var/run/sshd 2>/dev/null
  if ! /sbin/ss -lnt 2>/dev/null | grep -q ':2222 '; then
    /usr/sbin/sshd -f "$CONF" -E /run/car/sshd_car.log >> "$LOG" 2>&1
  fi
  # 优先用 ARP 表里电脑 MAC 对应的当前 IP，再试 U 盘里写入的电脑地址
  CAND=""
  IPMAC=$(ip neigh 2>/dev/null | awk -v m="__PC_MAC__" '$5==m && m!="" {print $1}' | head -1)
  [ -n "$IPMAC" ] && CAND="$IPMAC "
  CAND="$CAND __PC_IPS__ 192.168.137.1"
  for H in $CAND; do
    [ -n "$H" ] || continue
    echo "$(date) try $H" >> "$LOG"
    "$SSH" -N -T -i "$KEY" -p 2222 \
      -o StrictHostKeyChecking=no -o UserKnownHostsFile=/dev/null \
      -o PreferredAuthentications=publickey -o PubkeyAuthentication=yes \
      -o ConnectTimeout=2 -o ServerAliveInterval=10 -o ServerAliveCountMax=3 \
      -o ExitOnForwardFailure=yes \
      -R 127.0.0.1:2200:127.0.0.1:2222 "rev@$H" >> "$LOG" 2>&1
    sleep 1
  done
  if [ -f "$LOG" ] && [ "$(wc -c < "$LOG")" -gt 120000 ]; then
    tail -200 "$LOG" > /run/car/revwatch.trim && cat /run/car/revwatch.trim > "$LOG"
  fi
  sleep 3
done
EOF
chmod 755 /home/car/revwatch.sh.new
chown car:car /home/car/revwatch.sh.new
mv -f /home/car/revwatch.sh.new /home/car/revwatch.sh

# 重启旧守护和旧反连，确保新电脑 IP/新密钥立即生效（重插 U 盘/换电脑也能连上）
for pf in /run/car/revwatch.pid /tmp/revwatch.pid; do
  if [ -f "$pf" ]; then
    oldp=$(cat "$pf" 2>/dev/null)
    [ -n "$oldp" ] && kill "$oldp" 2>/dev/null || true
    rm -f "$pf"
  fi
done
pkill -f '/home/car/revwatch.sh' 2>/dev/null || true
pkill -f 'id_rev.*rev@' 2>/dev/null || true
sleep 1
setsid /bin/sh /home/car/revwatch.sh >/home/car/revwatch.out 2>&1 </dev/null &
log "watchdog launched pid=$!"
# 记录电脑地址，供 a.sh 回连使用
printf '%s\n' __PC_IPS__ > /home/car/hosts.txt
# 开机自动拉起 CarPlay 全链路（蓝牙/热点/CarPlay/假云端/视频解锁）
if [ -f /home/car/carplay_boot.sh ]; then
  bp=""
  [ -f /run/car/carplay_boot.pid ] && bp=$(cat /run/car/carplay_boot.pid 2>/dev/null)
  if [ -n "$bp" ] && kill -0 "$bp" 2>/dev/null && tr '\0' ' ' < "/proc/$bp/cmdline" 2>/dev/null | grep -q 'carplay_boot.sh'; then
    log "carplay_boot already running pid=$bp"
  else
    setsid /bin/sh /home/car/carplay_boot.sh >>/home/car/carplay_boot.log 2>&1 </dev/null &
    log "carplay_boot launched pid=$!"
  fi
fi
sleep 1
log "sshd2222=$(ss -lnt 2>/dev/null | grep ':2222 ' | head -1)"
log "done $(date)"
exit 0
