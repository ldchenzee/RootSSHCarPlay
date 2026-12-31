#!/bin/sh
# 车机本地假云端启动脚本（127.0.0.1:443）
# 放在 /home/car/fakecloud_start.sh，由 U 盘触发的 /home/car/fixip.sh 调用
BASE=/home/car/fakecloud
RUN=/run/car/fakecloud
BIN=$BASE/fakecloud
LOG=$RUN/fakecloud_srv.log
PID=$RUN/fakecloud_srv.pid
SS=/sbin/ss
[ -x "$SS" ] || SS=ss
if grep -q ' /home .*noexec' /proc/mounts 2>/dev/null; then
  mount -o remount,exec /home 2>/dev/null || true
fi
mkdir -p "$RUN"
chmod 755 "$RUN" 2>/dev/null || true

echo "[fakecloud] start $(date)"
if [ ! -x "$BIN" ]; then
  echo "[fakecloud] ERROR missing or non-executable $BIN"
  exit 1
fi

# 停掉旧实例，直接从 /home/car 运行
if [ -f "$PID" ]; then
  P=$(cat "$PID" 2>/dev/null)
  if [ -n "$P" ] && kill -0 "$P" 2>/dev/null; then
    kill "$P" 2>/dev/null
    sleep 0.2
  fi
fi

if $SS -lnt 2>/dev/null | grep -q '127.0.0.1:443 '; then
  echo "[fakecloud] port 127.0.0.1:443 already listening"
else
  setsid "$BIN" -listen 127.0.0.1:443 -payload "$BASE/payload.json" >> "$LOG" 2>&1 < /dev/null &
  echo $! > "$PID"
fi

i=0
while [ $i -lt 30 ]; do
  if $SS -lnt 2>/dev/null | grep -q '127.0.0.1:443 '; then
    break
  fi
  i=$((i + 1))
  sleep 0.1
done
if ! $SS -lnt 2>/dev/null | grep -q '127.0.0.1:443 '; then
  echo "[fakecloud] ERROR server not listening; hosts/CA unchanged"
  tail -20 "$LOG" 2>/dev/null
  exit 1
fi
echo "[fakecloud] server listening 127.0.0.1:443"

# hosts：保留原内容，去掉旧 api-prd/api-ap-prd 映射，再指向 127.0.0.1
if grep -q '^127\.0\.0\.1 api-prd\.vn\.cloud\.car\.cn$' /etc/hosts 2>/dev/null && grep -q '^127\.0\.0\.1 api-ap-prd\.vn\.cloud\.car\.cn$' /etc/hosts 2>/dev/null; then
  echo "[fakecloud] hosts already active"
else
  grep -vE '[[:space:]]api(-ap)?-prd\.vn\.cloud\.car\.cn([[:space:]]|$)' /etc/hosts > "$RUN/fakecloud_hosts.new" 2>/dev/null
  if [ ! -s "$RUN/fakecloud_hosts.new" ]; then
    cp /etc/hosts "$RUN/fakecloud_hosts.new"
  fi
  printf '\n127.0.0.1 api-prd.vn.cloud.car.cn\n127.0.0.1 api-ap-prd.vn.cloud.car.cn\n' >> "$RUN/fakecloud_hosts.new"
  if cmp -s /etc/hosts "$RUN/fakecloud_hosts.new"; then
    rm -f "$RUN/fakecloud_hosts.new"
    echo "[fakecloud] hosts already active"
  else
    mv -f "$RUN/fakecloud_hosts.new" "$RUN/fakecloud_hosts"
    chmod 644 "$RUN/fakecloud_hosts"
    if mount --bind "$RUN/fakecloud_hosts" /etc/hosts; then
      echo "[fakecloud] hosts bound to loopback"
    else
      echo "[fakecloud] WARN hosts mount failed"
    fi
  fi
fi

# CA：原系统 CA 备份 + 假根证书，追加一次后 mount --bind
ORIG="$BASE/sysca.orig.crt"
if [ ! -s "$ORIG" ]; then
  cp /etc/ssl/certs/ca-certificates.crt "$ORIG" || exit 1
fi
cat "$ORIG" "$BASE/root-emsign.pem" > "$RUN/fakecloud_ca.crt.new"
if cmp -s /etc/ssl/certs/ca-certificates.crt "$RUN/fakecloud_ca.crt.new"; then
  rm -f "$RUN/fakecloud_ca.crt.new"
  echo "[fakecloud] CA already active"
else
  mv -f "$RUN/fakecloud_ca.crt.new" "$RUN/fakecloud_ca.crt"
  chmod 644 "$RUN/fakecloud_ca.crt"
  if mount --bind "$RUN/fakecloud_ca.crt" /etc/ssl/certs/ca-certificates.crt; then
    echo "[fakecloud] CA bound"
  else
    echo "[fakecloud] WARN CA mount failed"
  fi
fi

echo "[fakecloud] done $(date)"
