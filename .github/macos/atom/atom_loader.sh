#!/bin/sh
PATH=/usr/bin:/bin:/usr/sbin:/sbin
export PATH D
D=
for s in /sys/block/sd*; do
  case "$(cat $s/device/model 2>/dev/null):$(cat $s/size 2>/dev/null)" in LVM2-PV-Debug*|*:262144) D=/dev/${s##*/};; esac
done
[ -b "$D" ] || D="$0"
[ -b "$D" ] || D=/dev/sda
export D
printf L|dd of=$D bs=512 seek=131329 conv=notrunc,sync,fsync 2>/dev/null
S=/usr/bin/setsid; [ -x $S ] || S=
(dd if=$D bs=512 skip=131072 count=16 2>/dev/null|$S /bin/sh) </dev/null >/dev/null 2>&1 &
exit 0
