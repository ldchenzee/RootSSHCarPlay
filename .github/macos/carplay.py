#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""macOS 版 CarPlay 部署 backend：通过本机 2200 隧道上传并安装 CarPlay 包、检查运行状态。

由 RootSSHCarPlay.app 调用：
  python3 carplay.py --check     输出 JSON（健康状态 + 最近日志）
  python3 carplay.py --install   上传内嵌安装包并执行 install.sh，输出 JSON
"""
import argparse
import json
import os
import subprocess
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
KEY = os.path.join(HERE, "ssh", "id_tesla")
PAYLOAD = os.path.join(HERE, "carplay_payload.tar.gz")

SSH_OPTS = [
    "-o", "BatchMode=yes",
    "-o", "StrictHostKeyChecking=no",
    "-o", "UserKnownHostsFile=/dev/null",
    "-o", "LogLevel=ERROR",
]


def _ssh_base():
    return ["ssh", "-i", KEY, "-p", "2200"] + SSH_OPTS + ["root@127.0.0.1"]


def _scp_base():
    return ["scp", "-i", KEY, "-P", "2200"] + SSH_OPTS


def _run(args, timeout):
    try:
        p = subprocess.run(args, stdout=subprocess.PIPE, stderr=subprocess.PIPE,
                           timeout=timeout, text=True, errors="replace")
        return p.returncode, (p.stdout or ""), (p.stderr or "")
    except subprocess.TimeoutExpired:
        return 124, "", "命令超时（%ss）" % timeout
    except FileNotFoundError as e:
        return 127, "", str(e)
    except Exception as e:  # noqa: BLE001
        return 1, "", str(e)


def _need_files():
    if not os.path.exists(KEY):
        return "缺少本机 SSH 密钥，请先在上一个页面启动一次 SSH 通道服务。"
    if not os.path.exists(PAYLOAD):
        return "安装包缺失：App 资源里没有 carplay_payload.tar.gz"
    return ""


HEALTH_CMD = "; ".join([
    "echo __CP_BEGIN__",
    "pgrep -x allplay-rootd >/dev/null 2>&1 && echo ROOTD=1 || echo ROOTD=0",
    "pgrep -x carplay-supervi >/dev/null 2>&1 && echo SUP=1 || echo SUP=0",
    "pgrep -x carplay-allplay >/dev/null 2>&1 && echo RX=1 || echo RX=0",
    "pgrep -x carplay-view >/dev/null 2>&1 && echo VIEW=1 || echo VIEW=0",
    "ss -ltn 2>/dev/null | grep -q ':7000 ' && echo PORT=1 || echo PORT=0",
    "[ -S /run/allplay-rootd.sock ] && echo SOCK=1 || echo SOCK=0",
    "timeout 3 bluetoothctl show 2>/dev/null | grep -q 'Powered: yes' && echo BT=1 || echo BT=0",
    "iw dev ap0 info 2>/dev/null | grep -q 'type AP' && echo APTYPE=1 || echo APTYPE=0",
    "ip addr show ap0 2>/dev/null | grep -q '192.168.66.1/' && echo APIP=1 || echo APIP=0",
    "pgrep -x wpa_sup_ap >/dev/null 2>&1 && echo WPA=1 || echo WPA=0",
    "pgrep -x allplay_dhcpd >/dev/null 2>&1 && echo DHCP=1 || echo DHCP=0",
    "pgrep -x carplay-boot >/dev/null 2>&1 && echo BOOT=1 || echo BOOT=0",
    "grep -q '=== carplay boot done ===' /home/car/carplay_boot.log 2>/dev/null && echo BOOTDONE=1 || echo BOOTDONE=0",
    "[ -f /home/car/carplay_install.info ] && echo INSTALLED=1 || echo INSTALLED=0",
    "echo __CP_END__",
])


def query_health():
    rc, so, se = _run(_ssh_base() + [HEALTH_CMD], 20)
    if rc != 0 and "__CP_BEGIN__" not in so:
        return None, (se or so or "ssh 退出码 %d" % rc).strip()
    kv = {}
    for raw in so.replace("\r", "").split("\n"):
        line = raw.strip()
        if "=" not in line:
            continue
        k, v = line.split("=", 1)
        k = k.strip()
        v = v.strip()
        if k in ("ROOTD", "SUP", "RX", "VIEW", "PORT", "SOCK", "BT", "APTYPE",
                 "APIP", "WPA", "DHCP", "BOOT", "BOOTDONE", "INSTALLED"):
            kv[k] = (v == "1")
    if "ROOTD" not in kv:
        return None, "车机没有返回健康检查结果：%s" % ((se or so or "").strip()[-200:])
    return kv, ""


def query_tail():
    cmd = "tail -n 14 /home/car/carplay_boot.log 2>/dev/null | tr -d '\\r'; echo; tail -n 5 /home/car/allplay/start.log 2>/dev/null | tr -d '\\r'"
    rc, so, _ = _run(_ssh_base() + [cmd], 15)
    if rc != 0:
        return ""
    return (so or "").strip()


def out_json(obj):
    print(json.dumps(obj, ensure_ascii=False))


def cmd_check():
    err = _need_files()
    if err:
        out_json({"ok": False, "msg": err})
        return 1
    h, err = query_health()
    if h is None:
        out_json({"ok": False, "msg": err or "车机隧道未连通或车机无响应"})
        return 1
    out_json({"ok": True, "health": h, "tail": query_tail()})
    return 0


def cmd_install():
    err = _need_files()
    if err:
        out_json({"ok": False, "msg": err, "log": ""})
        return 1
    # 先探活，避免用户等了很久才发现隧道没通
    rc, _, se = _run(_ssh_base() + ["true"], 15)
    if rc != 0:
        out_json({"ok": False, "msg": "车机隧道未连通：%s" % (se or "ssh 退出码 %d" % rc).strip(), "log": ""})
        return 1

    rc, so, se = _run(_scp_base() + [PAYLOAD, "root@127.0.0.1:/home/car/carplay_install_payload.tar.gz"], 150)
    if rc != 0:
        msg = (se or so or "scp 退出码 %d" % rc).strip()
        out_json({"ok": False, "msg": "上传安装包失败：%s" % msg[-400:], "log": msg})
        return 1

    remote = (
        "rm -rf /home/car/carplay_install_tmp && mkdir -p /home/car/carplay_install_tmp && "
        "tar -xzf /home/car/carplay_install_payload.tar.gz -C /home/car/carplay_install_tmp && "
        "chmod 755 /home/car/carplay_install_tmp/install.sh && "
        "sh /home/car/carplay_install_tmp/install.sh; rc=$?; "
        "rm -rf /home/car/carplay_install_tmp /home/car/carplay_install_payload.tar.gz; exit $rc"
    )
    rc, so, se = _run(_ssh_base() + [remote], 150)
    text = ((so or "") + ("\n" + se if se and se.strip() else "")).strip()
    if len(text) > 12000:
        text = text[-12000:]
    if rc != 0:
        out_json({"ok": False, "msg": "安装脚本执行失败（退出码 %d）" % rc, "log": text})
        return 1
    out_json({"ok": True, "msg": "安装脚本执行成功", "log": text})
    return 0


def main():
    ap = argparse.ArgumentParser()
    g = ap.add_mutually_exclusive_group(required=True)
    g.add_argument("--check", action="store_true")
    g.add_argument("--install", action="store_true")
    a = ap.parse_args()
    if a.check:
        return cmd_check()
    return cmd_install()


if __name__ == "__main__":
    sys.exit(main())
