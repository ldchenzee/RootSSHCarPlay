#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""RootSSHCarPlay 内置：300.12 LVM 触发 U 盘镜像生成器（AMD / Atom 两种，128 MiB）。

AMD（B_66030）:
  LBA 0..20   : lvm/B_66030_blob.bin（LVM PV loader，校验 SHA-256）
  LBA 131072  : lvm/ssh_agent.sh 渲染后的 root 代理（最多 8192 字节）
Atom（MCU2 / 2026.26.300.12）:
  LBA 0..     : atom_base.img.gz 解压后的 Atom 专用 loader + LVM 元数据
  LBA 131072  : lvm/atom_agent.sh 渲染后的 root 代理（严格校验主机指纹）
两种模式都把本机自动生成的 ssh/id_car.pub 和 ssh/id_rev 写进代理，
并替换电脑 IP / 端口；不携带任何写死的密钥。

用法：
  python lvm_usb.py --self-check [--runtime DIR]
  python lvm_usb.py --build --mode amd  --ips "192.168.1.50 ..." --port 2222 --runtime DIR --out image.img
  python lvm_usb.py --build --mode atom --ips "192.168.1.50 ..." --port 2222 --tunnel-port 2200 --runtime DIR --out image.img
"""
import argparse
import gzip
import hashlib
import json
import os
import pathlib
import re
import struct
import sys

HERE = pathlib.Path(__file__).resolve().parent
LVM_DIR = HERE / "lvm"
BLOB = LVM_DIR / "B_66030_blob.bin"
AGENT_TPL = LVM_DIR / "ssh_agent.sh"
ATOM_GZ = LVM_DIR / "atom_base.img.gz"
ATOM_LOADER = LVM_DIR / "atom_loader.sh"
ATOM_AGENT_TPL = LVM_DIR / "atom_agent.sh"

IMG_SIZE = 128 * 1024 * 1024          # 128 MiB（262144 x 512B）
SECTOR = 512
AGENT_LBA = 131072
AGENT_BYTES = 8192
BLOB_BYTES = 10752
BLOB_SHA256 = "2c04da1726c033708702cd8fe850fc7c1171e9297fbb23ef117185b49777122c"

ATOM_GZ_SHA256 = "1b5ebb87dbea952841149c8a1332fa67b2e70d9b358890da6ad4c8e50deaa3df"
ATOM_IMAGE_SHA256 = "cc62bfcfcf8d9939e1860886164df36717779c9efede44fdbc17476908278201"
ATOM_LOADER_SHA256 = "f5bfdf9cbfa9959100555add094b4baf6c04c9b54121833808eadfbdb95225a6"
ATOM_BLOB_SHA256 = "2e464007602a4e54a718af15bf70e0e01f6c3cd2ced640b1a1858cc4caaa8233"
ATOM_PE_NUMBERS = (433687, 268362996, 268132868, 266586921)


def load_blob():
    b = BLOB.read_bytes()
    if len(b) != BLOB_BYTES or hashlib.sha256(b).hexdigest() != BLOB_SHA256:
        raise ValueError("lvm/B_66030_blob.bin 校验失败")
    return b


def _lvm_crc(data):
    crc = 0xF597A6CF
    for b in data:
        crc ^= b
        for _ in range(8):
            crc = (crc >> 1) ^ (0xEDB88320 if (crc & 1) else 0)
    return crc & 0xFFFFFFFF


def _u64_at(buf, off):
    return struct.unpack_from("<Q", buf, off)[0]


def validate_atom_image(raw):
    if len(raw) != IMG_SIZE:
        raise ValueError("Atom 镜像大小不正确")
    loader = ATOM_LOADER.read_bytes()
    if hashlib.sha256(loader).hexdigest() != ATOM_LOADER_SHA256:
        raise ValueError("lvm/atom_loader.sh 校验失败")
    if raw[:len(loader)] != loader or any(raw[len(loader):512]):
        raise ValueError("Atom LBA0 加载器不匹配")
    header = raw[0x1000:0x1200]
    if header[4:20] != b" LVM2 x[5A%r0N*>" or _u64_at(header, 24) != 0x1000:
        raise ValueError("Atom LVM metadata header 不正确")
    if _lvm_crc(header[4:]) != struct.unpack_from("<I", header, 0)[0]:
        raise ValueError("Atom metadata header CRC 不匹配")
    off = 0x1000 + _u64_at(header, 0x28)
    size = _u64_at(header, 0x30)
    end = off + size
    if end > len(raw):
        raise ValueError("Atom metadata 越界")
    text_bytes = raw[off:end]
    if not text_bytes or text_bytes[-1] != 0 or _lvm_crc(text_bytes) != struct.unpack_from("<I", header, 0x38)[0]:
        raise ValueError("Atom metadata CRC 不匹配")
    text = text_bytes.decode("utf-8", "replace")
    for value in ATOM_PE_NUMBERS:
        if text.count(str(value)) != 1:
            raise ValueError("Atom PE 配置不匹配")
    return True


def load_atom_base():
    gz = ATOM_GZ.read_bytes()
    if hashlib.sha256(gz).hexdigest() != ATOM_GZ_SHA256:
        raise ValueError("lvm/atom_base.img.gz 压缩包校验失败")
    raw = gzip.decompress(gz)
    if len(raw) != IMG_SIZE:
        raise ValueError("Atom 基础镜像大小错误")
    if hashlib.sha256(raw).hexdigest() != ATOM_IMAGE_SHA256:
        raise ValueError("Atom 基础镜像 SHA-256 校验失败")
    if hashlib.sha256(raw[:BLOB_BYTES]).hexdigest() != ATOM_BLOB_SHA256:
        raise ValueError("Atom LBA0 引导区校验失败")
    validate_atom_image(raw)
    slot = AGENT_LBA * SECTOR
    if any(raw[slot:slot + AGENT_BYTES]):
        raise ValueError("Atom 基础镜像代理槽不为空")
    return raw


def _read_keys(runtime_dir):
    ssh = runtime_dir / "ssh"
    pub_path = ssh / "id_car.pub"
    rev_path = ssh / "id_rev"
    if not pub_path.is_file() or not rev_path.is_file():
        raise ValueError("缺少本机 SSH 密钥（%s 或 %s）" % (pub_path, rev_path))
    pub = pub_path.read_text(encoding="utf-8").strip()
    rev = rev_path.read_text(encoding="utf-8").replace("\r\n", "\n").strip()
    if not pub.startswith("ssh-ed25519 ") or "\n" in pub or len(pub) > 300:
        raise ValueError("ssh/id_car.pub 格式异常")
    if "-----BEGIN OPENSSH PRIVATE KEY-----" not in rev or "-----END OPENSSH PRIVATE KEY-----" not in rev:
        raise ValueError("ssh/id_rev 格式异常")
    if len(rev) > 1200 or any(line.strip() == "EOF" for line in rev.splitlines()):
        raise ValueError("ssh/id_rev 内容异常")
    return pub, rev


def _validate_hosts_port(hosts, port):
    hs = (hosts or "").split()
    for h in hs:
        if not re.fullmatch(r"[A-Za-z0-9.:_-]+", h):
            raise ValueError("--ips 里有非法字符：%r" % hosts)
    try:
        iport = int(port)
    except Exception:
        raise ValueError("--port 不合法：%r" % port)
    if not (1 <= iport <= 65535):
        raise ValueError("--port 不合法：%r" % port)
    return hs, iport


def render_agent(hosts, port, runtime_dir):
    """渲染 AMD root 代理；超过 8192 字节时从 hosts 尾部丢弃 IP，直到塞得下。"""
    pub, rev = _read_keys(runtime_dir)
    txt = AGENT_TPL.read_text(encoding="utf-8")
    if txt.count("__CAR_PUBKEY__") != 1 or txt.count("__REV_PRIVKEY__") != 1:
        raise ValueError("ssh_agent.sh 缺少密钥占位符")
    txt = txt.replace("__CAR_PUBKEY__", pub).replace("__REV_PRIVKEY__", rev)
    if "REV_HOSTS=\"" not in txt or "REV_PORT=\"" not in txt:
        raise ValueError("ssh_agent.sh 缺少 REV_HOSTS/REV_PORT")

    hs, iport = _validate_hosts_port(hosts, port)
    while True:
        cur = " ".join(hs)
        out = re.sub(r'(?m)^REV_HOSTS="[^"]*"$', 'REV_HOSTS="%s"' % cur, txt, count=1)
        if 'REV_HOSTS="%s"' % cur not in out:
            raise ValueError("ssh_agent.sh 里找不到 REV_HOSTS 行")
        out = re.sub(r'(?m)^REV_PORT="[^"]*"$', 'REV_PORT="%d"' % iport, out, count=1)
        if '__CAR_PUBKEY__' in out or '__REV_PRIVKEY__' in out:
            raise ValueError("ssh_agent.sh 仍含未替换占位符")
        agent = out.encode("ascii")
        if len(agent) <= AGENT_BYTES:
            return agent
        if not hs:
            raise ValueError("root 代理超过 8192 字节（%d）" % len(agent))
        hs = hs[:-1]


def render_atom_agent(hosts, port, tunnel_port, runtime_dir):
    """渲染 Atom root 代理；使用严格主机指纹校验，超长时同样从尾部丢弃 IP。"""
    pub, rev = _read_keys(runtime_dir)
    host_pub_path = runtime_dir / "ssh" / "host_rev_key.pub"
    if not host_pub_path.is_file():
        raise ValueError("缺少 ssh/host_rev_key.pub")
    host_pub_all = host_pub_path.read_text(encoding="utf-8").strip().split()
    if len(host_pub_all) < 2 or not host_pub_all[0].startswith("ssh-ed25519"):
        raise ValueError("ssh/host_rev_key.pub 格式异常")
    host_pub = host_pub_all[0] + " " + host_pub_all[1]

    tpl = ATOM_AGENT_TPL.read_text(encoding="ascii")
    for ph in ("@@HOSTS@@", "@@PORT@@", "@@TUNNEL_PORT@@", "@@OPERATOR_PUBLIC@@",
               "@@REVERSE_PRIVATE@@", "@@REVERSE_HOSTS@@"):
        if tpl.count(ph) != 1:
            raise ValueError("atom_agent.sh 占位符数量异常：%s" % ph)
    if "BEGIN OPENSSH PRIVATE KEY" in tpl:
        raise ValueError("atom_agent.sh 模板仍含写死的私钥")

    hs, iport = _validate_hosts_port(hosts, port)
    try:
        itport = int(tunnel_port)
    except Exception:
        raise ValueError("--tunnel-port 不合法：%r" % tunnel_port)
    if not (1 <= itport <= 65535):
        raise ValueError("--tunnel-port 不合法：%r" % tunnel_port)

    while True:
        cur = " ".join(hs)
        known = "\n".join("[%s]:%d %s" % (h, iport, host_pub) for h in hs)
        out = (tpl.replace("@@HOSTS@@", cur)
                  .replace("@@PORT@@", str(iport))
                  .replace("@@TUNNEL_PORT@@", str(itport))
                  .replace("@@OPERATOR_PUBLIC@@", pub)
                  .replace("@@REVERSE_PRIVATE@@", rev)
                  .replace("@@REVERSE_HOSTS@@", known))
        if "@@" in out:
            raise ValueError("atom_agent.sh 仍含未替换占位符")
        agent = out.encode("ascii")
        if len(agent) <= AGENT_BYTES:
            return agent
        if not hs:
            raise ValueError("Atom root 代理超过 8192 字节（%d）" % len(agent))
        hs = hs[:-1]


def build_image(hosts, port, runtime_dir):
    blob = load_blob()
    agent = render_agent(hosts, port, runtime_dir)
    raw = bytearray(IMG_SIZE)
    raw[:BLOB_BYTES] = blob
    off = AGENT_LBA * SECTOR
    raw[off:off + len(agent)] = agent
    return bytes(raw), agent


def build_atom_image(hosts, port, tunnel_port, runtime_dir):
    raw = bytearray(load_atom_base())
    agent = render_atom_agent(hosts, port, tunnel_port, runtime_dir)
    off = AGENT_LBA * SECTOR
    raw[off:off + AGENT_BYTES] = b"\x00" * AGENT_BYTES
    raw[off:off + len(agent)] = agent
    return bytes(raw), agent


def _json(o):
    print(json.dumps(o, ensure_ascii=True, separators=(",", ":")))


def cmd_selfcheck(runtime_dir):
    load_blob()
    load_atom_base()
    pub, rev = _read_keys(runtime_dir)
    tpl = AGENT_TPL.read_text(encoding="utf-8")
    if tpl.count("__CAR_PUBKEY__") != 1 or tpl.count("__REV_PRIVKEY__") != 1:
        raise ValueError("ssh_agent.sh 占位符数量异常")
    if "BEGIN OPENSSH PRIVATE KEY" in tpl:
        raise ValueError("ssh_agent.sh 模板仍含写死的私钥")
    amd_agent = render_agent("192.168.137.1", 2222, runtime_dir)
    atom_agent = render_atom_agent("192.168.137.1", 2222, 2200, runtime_dir)
    if b"StrictHostKeyChecking=yes" not in atom_agent:
        raise ValueError("Atom 代理缺少严格主机指纹校验")
    _json({"ok": True, "blob_sha256": BLOB_SHA256, "amd_agent_bytes": len(amd_agent),
           "atom_base_sha256": ATOM_IMAGE_SHA256, "atom_blob_sha256": ATOM_BLOB_SHA256,
           "atom_agent_bytes": len(atom_agent), "atom_known_hosts": True,
           "pub_prefix": pub.split()[0], "rev_ok": True})
    return 0


def cmd_build(ips, port, runtime_dir, out, mode, tunnel_port):
    hosts = " ".join(ips or [])
    mode = (mode or "amd").lower()
    if mode == "atom":
        raw, agent = build_atom_image(hosts, port, tunnel_port, runtime_dir)
        p = out or str(runtime_dir / "lvm_atom_usb.img")
        extra = {"mode": "atom", "base_blob_sha256": ATOM_BLOB_SHA256, "tunnel_port": int(tunnel_port)}
    else:
        raw, agent = build_image(hosts, port, runtime_dir)
        p = out or str(runtime_dir / "lvm_B_66030_usb.img")
        extra = {"mode": "amd", "base_blob_sha256": BLOB_SHA256}
    os.makedirs(os.path.dirname(os.path.abspath(p)), exist_ok=True)
    tmp = p + ".tmp"
    with open(tmp, "wb") as f:
        f.write(raw)
        f.flush()
        os.fsync(f.fileno())
    os.replace(tmp, p)
    info = {"ok": True, "path": p, "size": len(raw), "sha256": hashlib.sha256(raw).hexdigest(),
            "hosts": hosts, "port": int(port), "agent_bytes": len(agent),
            "agent_sha256": hashlib.sha256(agent).hexdigest()}
    info.update(extra)
    _json(info)
    return 0


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--self-check", action="store_true")
    ap.add_argument("--build", action="store_true")
    ap.add_argument("--mode", choices=("amd", "atom"), default="amd")
    ap.add_argument("--ips", default="")
    ap.add_argument("--port", type=int, default=2222)
    ap.add_argument("--tunnel-port", type=int, default=2200)
    ap.add_argument("--runtime", default="")
    ap.add_argument("--out", default="")
    a = ap.parse_args()
    runtime_dir = pathlib.Path(a.runtime).resolve() if a.runtime else HERE
    try:
        if a.self_check:
            return cmd_selfcheck(runtime_dir)
        if a.build:
            return cmd_build(a.ips.split(), a.port, runtime_dir, a.out, a.mode, a.tunnel_port)
        _json({"ok": False, "error": "需要 --build 或 --self-check"})
        return 1
    except Exception as e:
        _json({"ok": False, "error": str(e)})
        return 1


if __name__ == "__main__":
    sys.exit(main())
