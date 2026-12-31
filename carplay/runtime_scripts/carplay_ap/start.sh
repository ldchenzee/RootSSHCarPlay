#!/bin/sh
# Standalone CarPlay Wi-Fi AP fallback for Car kernel without 802.1d bridge support.
# Runs an AP interface on the QCA Wi-Fi while leaving wlan0 station untouched.
set -u
if grep -q ' /home .*noexec' /proc/mounts 2>/dev/null; then
  mount -o remount,exec /home 2>/dev/null || true
fi
DIR=/run/allplay-localap
IF=ap0
NET=192.168.66.0/24
SSID="Car-CarPlay"
PWD="12345678"
IPT=/usr/sbin/iptables
BINDIR=/home/car/carplay_ap/bin
RUN=/run/car/carplay_ap
mkdir -p "$DIR" "$RUN/wpa_ap_ctrl" "$BINDIR"
chmod 1777 "$RUN" 2>/dev/null || true

[ -x "$BINDIR/wpa_sup_ap" ] || { cp /usr/sbin/wpa_supplicant "$BINDIR/wpa_sup_ap" && chmod 755 "$BINDIR/wpa_sup_ap"; } || exit 1
[ -x "$BINDIR/allplay_dhcpd" ] || { cp /home/car/carplay_ap/allplay-dhcpd "$BINDIR/allplay_dhcpd" && chmod 755 "$BINDIR/allplay_dhcpd"; } || exit 1
[ -x "$BINDIR/dnsmasq_ap" ] || { cp /usr/sbin/dnsmasq "$BINDIR/dnsmasq_ap" && chmod 755 "$BINDIR/dnsmasq_ap"; } || exit 1

kill_procs() {
  for d in /proc/[0-9]*; do
    [ -r "$d/comm" ] || continue
    c=$(cat "$d/comm" 2>/dev/null)
    case "$c" in
      allplay_dhcpd|wpa_sup_ap|dnsmasq_ap) kill -9 "${d##*/}" 2>/dev/null ;;
    esac
  done
}
kill_procs
sleep 0.5
rm -f "$RUN/allplay_dhcpd.pid" "$RUN/wpa_ap.pid" "$RUN/allplay_dnsmasq.pid"
if iw dev "$IF" info >/dev/null 2>&1; then
  iw dev "$IF" del 2>/dev/null || true
  sleep 1
fi

if ! iw dev "$IF" info >/dev/null 2>&1; then
  n=0
  while ! iw dev wlan0 interface add "$IF" type __ap 2>/dev/null; do
    n=$((n + 1))
    [ "$n" -ge 10 ] && exit 1
    sleep 0.5
  done
fi
ip link set "$IF" up 2>/dev/null
ip addr replace 192.168.66.1/24 dev "$IF" || exit 1

cat > "$RUN/wpa_ap.conf" <<EOF
ctrl_interface=$RUN/wpa_ap_ctrl
ap_scan=2
network={
 ssid="$SSID"
 psk="$PWD"
 key_mgmt=WPA-PSK
 mode=2
 frequency=5745
 proto=RSN
 pairwise=CCMP
 group=CCMP
}
EOF
"$BINDIR/wpa_sup_ap" -B -i "$IF" -c "$RUN/wpa_ap.conf" -Dnl80211 -f "$RUN/wpa_ap.log" -P "$RUN/wpa_ap.pid" || exit 1

i=0
while [ "$i" -lt 25 ]; do
  iw dev "$IF" info 2>/dev/null | grep -q 'type AP' && break
  sleep 0.2
  i=$((i + 1))
done
sleep 1

nohup "$BINDIR/allplay_dhcpd" ap0 192.168.66.1 192.168.66.10 192.168.66.50 \
  >>"$RUN/allplay_dhcpd.log" 2>&1 </dev/null &
echo $! > "$RUN/allplay_dhcpd.pid"
sleep 1
kill -0 "$(cat "$RUN/allplay_dhcpd.pid")" 2>/dev/null || exit 1

# Firmware INPUT default-drops; allow DHCP discovery plus the isolated AP subnet.
$IPT -C INPUT -i "$IF" -p udp --dport 67 -j ACCEPT 2>/dev/null || \
  $IPT -I INPUT 1 -i "$IF" -p udp --dport 67 -j ACCEPT || exit 1
$IPT -C INPUT -i "$IF" -s "$NET" -j ACCEPT 2>/dev/null || \
  $IPT -I INPUT 1 -i "$IF" -s "$NET" -j ACCEPT || exit 1

# Local DNS relay for hotspot clients (DHCP hands out 192.168.66.1 as DNS).
# Upstreams are Car's cellular DNS resolvers (routed via eth0.2 / 4G).
cat > "$RUN/allplay_dnsmasq.conf" <<EOF
port=53
listen-address=192.168.66.1
bind-interfaces
no-resolv
no-hosts
cache-size=1000
server=116.116.116.116
server=221.5.88.88
pid-file=$RUN/allplay_dnsmasq.pid
log-facility=$RUN/allplay_dnsmasq.log
EOF
"$BINDIR/dnsmasq_ap" --conf-file="$RUN/allplay_dnsmasq.conf" || exit 1
sleep 0.5
kill -0 "$(cat "$RUN/allplay_dnsmasq.pid")" 2>/dev/null || exit 1

iw dev "$IF" info 2>/dev/null | grep -q 'type AP' || exit 1
iw dev "$IF" set power_save off 2>/dev/null || true
ip addr show "$IF" 2>/dev/null | grep -q '192.168.66.1/' || exit 1
printf '%s\n' "$SSID" > "$DIR/ssid"
printf '%s\n' "$PWD" > "$DIR/pwd"
touch "$DIR/enabled"
echo "local AP started: $SSID"
exit 0
