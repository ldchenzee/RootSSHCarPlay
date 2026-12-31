#!/bin/sh
# Stop the standalone CarPlay AP, DHCP server and its firewall allow rules.
IPT=/usr/sbin/iptables
remove_rule() {
  while $IPT -C "$@" 2>/dev/null; do
    $IPT -D "$@" 2>/dev/null || break
  done
}
for d in /proc/[0-9]*; do
  [ -r "$d/comm" ] || continue
  c=$(cat "$d/comm" 2>/dev/null)
  case "$c" in
    allplay_dhcpd|wpa_sup_ap|dnsmasq_ap) kill -9 "${d##*/}" 2>/dev/null ;;
  esac
done
sleep 0.5
rm -f /run/car/carplay_ap/allplay_dhcpd.pid /run/car/carplay_ap/wpa_ap.pid /run/car/carplay_ap/allplay_dnsmasq.pid
iw dev ap0 del 2>/dev/null
remove_rule INPUT -i ap0 -s 192.168.66.0/24 -j ACCEPT
remove_rule INPUT -i ap0 -p udp --dport 67 -j ACCEPT
rm -f /run/allplay-localap/enabled /run/allplay-localap/ssid /run/allplay-localap/pwd
exit 0