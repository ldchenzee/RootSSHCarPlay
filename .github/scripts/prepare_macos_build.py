#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""把上游 tesla-rootssh 1.1.6 的 macOS 源码整理成 RootSSHCarPlay macOS 构建目录。

处理内容：
  - 接入 CarPlay 部署页（SwiftUI 页面 + carplay.py + 内嵌安装包）
  - 首次启动生成每台电脑自己的 SSH 密钥，模板中不再带任何作者私钥
  - 改名 RootSSHCarPlay、替换图标 / plist、修正插盘等待文案
"""
import hashlib
import os
import pathlib
import shutil
import sys

HERE = pathlib.Path(__file__).resolve().parent
MACOS_SRC = HERE.parent / "macos"
PAYLOAD_SHA256 = "98440dd414238cf776fcf8dea7b099af0fd170a21ac901423799284a2edcbfc0"


def read_text(p):
    with open(p, "r", encoding="utf-8", newline="") as f:
        return f.read()


def write_text(p, s):
    with open(p, "w", encoding="utf-8", newline="\n") as f:
        f.write(s)


def replace_once(path, old, new, label=""):
    txt = read_text(path)
    if old not in txt:
        raise SystemExit("找不到要替换的内容：%s\n%s" % (path, label or old[:120]))
    if txt.count(old) != 1:
        raise SystemExit("要替换的内容出现多次：%s (%d)\n%s" % (path, txt.count(old), label or old[:120]))
    write_text(path, txt.replace(old, new, 1))


def main():
    if len(sys.argv) < 3:
        raise SystemExit("用法: prepare_macos_build.py <上游解压目录> <carplay_payload.tar.gz>")
    root = pathlib.Path(sys.argv[1]).resolve()
    payload = pathlib.Path(sys.argv[2]).resolve()
    mac = root / "mac"
    if not (mac / "app" / "RootSSH" / "main.swift").exists():
        raise SystemExit("找不到上游 mac 源码：%s" % mac)

    # ---------- 1. 校验并复制 CarPlay 安装包 ----------
    h = hashlib.sha256(payload.read_bytes()).hexdigest()
    if h != PAYLOAD_SHA256:
        raise SystemExit("CarPlay 安装包 sha256 不匹配：%s != %s" % (h, PAYLOAD_SHA256))
    shutil.copy2(payload, mac / "carplay_payload.tar.gz")
    print("[prepare] payload ok:", PAYLOAD_SHA256[:16])

    # ---------- 2. 放入 CarPlay SwiftUI 页面 / Python 后端 ----------
    shutil.copy2(MACOS_SRC / "CarPlayView.swift", mac / "app" / "RootSSH" / "CarPlayView.swift")
    shutil.copy2(MACOS_SRC / "carplay.py", mac / "carplay.py")
    os.chmod(mac / "carplay.py", 0o755)

    # ---------- 3. 图标 + Info.plist ----------
    icon_src = root / "assets" / "mac-AppIcon.icns"
    if not icon_src.exists():
        raise SystemExit("找不到图标：%s" % icon_src)
    shutil.copy2(icon_src, mac / "AppIcon.icns")
    plist = mac / "app" / "RootSSH" / "Info.plist"
    txt = read_text(plist)
    txt = txt.replace("<string>com.yg.teslarootssh</string>", "<string>com.ldchenzee.rootsshcarplay</string>")
    txt = txt.replace("<string>Tesla Root SSH</string>", "<string>RootSSHCarPlay</string>")
    txt = txt.replace("<string>1.0</string>", "<string>1.0.0</string>", 1)
    txt = txt.replace(
        "<string>Tesla Root SSH (macOS port) - for authorized research only</string>",
        "<string>RootSSHCarPlay (macOS)</string>",
    )
    write_text(plist, txt)

    # ---------- 4. 修改 main.swift ----------
    main_swift = mac / "app" / "RootSSH" / "main.swift"
    txt = read_text(main_swift)
    txt = txt.replace('Text("Tesla 一键 Root + SSH 通道")', 'Text("RootSSHCarPlay")')
    txt = txt.replace('Text("macOS 移植版 · 无卡密")', 'Text("macOS 版 · 无需卡密")')
    txt = txt.replace("插到车机 USB 口，等 3~5 秒再拔掉。", "插到车机 USB 口，等 5~10 秒再拔掉。")
    write_text(main_swift, txt)

    replace_once(
        main_swift,
        '        stopServices(quiet: true)\n        _ = await pyScript("make_fixip.py", ["--nics", selectedNic])',
        '        stopServices(quiet: true)\n        ensureLocalKeys()\n        _ = await pyScript("make_fixip.py", ["--nics", selectedNic])',
        "startServices 调用 ensureLocalKeys",
    )
    replace_once(
        main_swift,
        '    func openRootSSH() {\n        let inner =',
        '    func openRootSSH() {\n        ensureLocalKeys()\n        let inner =',
        "openRootSSH 调用 ensureLocalKeys",
    )
    replace_once(
        main_swift,
        '''enum Page: String, CaseIterable, Identifiable {
    case home, config, cmd, files, ai, mcu
    var id: String { rawValue }
    var title: String {
        switch self {
        case .home:   return "U 盘 / SSH 通道"
        case .config: return "车机配置开关"
        case .cmd:    return "自定义命令"
        case .files:  return "文件管理"
        case .ai:     return "AI 帮改"
        case .mcu:    return "车机补丁"
        }
    }
    var num: String {
        switch self {
        case .home: return "①"; case .config: return "②"; case .cmd: return "③"
        case .files: return "④"; case .ai: return "⑤"; case .mcu: return "⑥"
        }
    }
    var icon: String {
        switch self {
        case .home:   return "externaldrive.connected.to.line.below"
        case .config: return "switch.2"
        case .cmd:    return "terminal"
        case .files:  return "folder"
        case .ai:     return "sparkles"
        case .mcu:    return "video.badge.checkmark"
        }
    }
}''',
        '''enum Page: String, CaseIterable, Identifiable {
    case home, carplay, config, cmd, files, ai, mcu
    var id: String { rawValue }
    var title: String {
        switch self {
        case .home:    return "U 盘 / SSH 通道"
        case .carplay: return "CarPlay 部署"
        case .config:  return "车机配置开关"
        case .cmd:     return "自定义命令"
        case .files:   return "文件管理"
        case .ai:      return "AI 帮改"
        case .mcu:     return "车机补丁"
        }
    }
    var num: String {
        switch self {
        case .home: return "①"; case .carplay: return "②"; case .config: return "③"
        case .cmd: return "④"; case .files: return "⑤"; case .ai: return "⑥"; case .mcu: return "⑦"
        }
    }
    var icon: String {
        switch self {
        case .home:    return "externaldrive.connected.to.line.below"
        case .carplay: return "play.rectangle"
        case .config:  return "switch.2"
        case .cmd:     return "terminal"
        case .files:   return "folder"
        case .ai:      return "sparkles"
        case .mcu:     return "video.badge.checkmark"
        }
    }
}''',
        "Page 枚举增加 CarPlay",
    )
    replace_once(
        main_swift,
        '                switch page ?? .home {\n                case .home:   HomeView(backend: backend)\n                case .config: ConfigView(backend: backend)',
        '                switch page ?? .home {\n                case .home:    HomeView(backend: backend)\n                case .carplay: CarPlayView()\n                case .config:  ConfigView(backend: backend)',
        "ContentView 增加 CarPlayView",
    )

    disk_swift = mac / "app" / "RootSSH" / "DiskWriter.swift"
    d = read_text(disk_swift)
    if "勾选 RootSSH.app 后彻底退出重开" not in d:
        raise SystemExit("DiskWriter.swift 中找不到 RootSSH.app 提示")
    write_text(disk_swift, d.replace("勾选 RootSSH.app 后彻底退出重开", "勾选 RootSSHCarPlay.app 后彻底退出重开"))

    # ---------- 5. build.sh：加新 Swift 文件 / carplay.py ----------
    build = mac / "build.sh"
    replace_once(
        build,
        'BIN="app/RootSSH/main.swift app/RootSSH/DiskWriter.swift"',
        'BIN="app/RootSSH/main.swift app/RootSSH/DiskWriter.swift app/RootSSH/CarPlayView.swift"',
        "build.sh BIN",
    )
    replace_once(
        build,
        '   lvm_usb.py "$SCRIPTS/"',
        '   lvm_usb.py carplay.py "$SCRIPTS/"\ncp carplay_payload.tar.gz "$SCRIPTS/"',
        "build.sh 复制 carplay.py / payload",
    )
    replace_once(
        build,
        '.venv/bin/pip install -q --target "$SCRIPTS/_vendor" asyncssh',
        '.venv/bin/pip install -q --target "$SCRIPTS/_vendor" asyncssh==2.23.0 cryptography==44.0.0',
        "build.sh 固定跨架构 Python 依赖版本",
    )
    replace_once(
        build,
        'cp app/Info.plist "$APP/Contents/Info.plist"',
        'cp app/RootSSH/Info.plist "$APP/Contents/Info.plist"',
        "build.sh 修正 Info.plist 路径",
    )

    # ---------- 6. 去掉模板里的作者密钥，改为占位符 + 运行时每机生成 ----------
    ssh_dir = mac / "ssh"
    old_pub = read_text(ssh_dir / "id_tesla.pub").strip()
    old_priv = read_text(ssh_dir / "id_rev").strip()
    for tmpl in [mac / "fixip.template.sh", mac / "lvm" / "ssh_agent.sh"]:
        t = read_text(tmpl)
        if old_pub not in t or old_priv not in t:
            raise SystemExit("模板里找不到旧密钥：%s" % tmpl)
        t = t.replace(old_pub, "__ID_TESLA_PUB__").replace(old_priv, "__ID_REV_PRIV__")
        write_text(tmpl, t)

    # 删除 ssh/ 下所有作者密钥文件（保留空目录，运行时由 App 自己的 ssh-keygen 生成）
    for p in ssh_dir.iterdir():
        if p.is_file():
            p.unlink()
    print("[prepare] ssh keys cleaned; runtime will generate per-machine keys")

    # 清掉 lvm/ 里可能残留的密钥文件（没有也跳过），B_66030_blob.bin 保留
    for name in os.listdir(ssh_dir):
        raise SystemExit("ssh 目录未清空：%s" % name)

    # ---------- 7. make_fixip.py 注入本机公钥/私钥 ----------
    make_fixip = mac / "make_fixip.py"
    replace_once(
        make_fixip,
        "    tpl = open(tpl_path, encoding='utf-8').read()\n    out = tpl.replace('__PC_IPS__', ' '.join(ips)).replace('__PC_MAC__', mac)",
        "    tpl = open(tpl_path, encoding='utf-8').read()\n"
        "    pub_path = os.path.join(HERE, 'ssh', 'id_tesla.pub')\n"
        "    priv_path = os.path.join(HERE, 'ssh', 'id_rev')\n"
        "    if not os.path.exists(pub_path) or not os.path.exists(priv_path):\n"
        "        sys.exit('[!] 缺少本机 SSH 密钥，请先启动一次服务生成密钥')\n"
        "    pub = ' '.join(open(pub_path, encoding='utf-8').read().split()[:2])\n"
        "    priv = open(priv_path, encoding='utf-8').read().strip()\n"
        "    out = tpl.replace('__PC_IPS__', ' '.join(ips)).replace('__PC_MAC__', mac)\n"
        "    out = out.replace('__ID_TESLA_PUB__', pub).replace('__ID_REV_PRIV__', priv)",
        "make_fixip.py 注入本机密钥",
    )

    # ---------- 8. lvm_usb.py 注入本机公钥/私钥 ----------
    lvm_usb = mac / "lvm_usb.py"
    replace_once(
        lvm_usb,
        'def render_agent(hosts, port):\n    """把 ssh_agent.sh 模板里的 REV_HOSTS / REV_PORT 换成实际值（与 kit build_ssh_variant 同款）。\n    加载器只读 16 个扇区（8192 字节）：代理超长时从 REV_HOSTS 尾部丢 IP，直到塞得下。"""\n    txt = AGENT_TPL.read_text(encoding="utf-8")',
        'def _local_key_material():\n'
        '    pub_path = HERE / "ssh" / "id_tesla.pub"\n'
        '    priv_path = HERE / "ssh" / "id_rev"\n'
        '    if not pub_path.exists() or not priv_path.exists():\n'
        '        raise ValueError("缺少本机 SSH 密钥，请先启动一次服务生成密钥")\n'
        '    return " ".join(pub_path.read_text(encoding="utf-8").split()[:2]), priv_path.read_text(encoding="utf-8").strip()\n\n\n'
        'def render_agent(hosts, port):\n'
        '    """把 ssh_agent.sh 模板里的 REV_HOSTS / REV_PORT 换成实际值（与 kit build_ssh_variant 同款）。\n'
        '    加载器只读 16 个扇区（8192 字节）：代理超长时从 REV_HOSTS 尾部丢 IP，直到塞得下。"""\n'
        '    txt = AGENT_TPL.read_text(encoding="utf-8")\n'
        '    pub, priv = _local_key_material()\n'
        '    txt = txt.replace("__ID_TESLA_PUB__", pub).replace("__ID_REV_PRIV__", priv)',
        "lvm_usb.py 注入本机密钥",
    )

    # ---------- 9. 自检：mac 目录不再含作者私钥 ----------
    bad = []
    for p in mac.rglob("*"):
        if not p.is_file():
            continue
        if p.suffix.lower() in (".icns", ".bin", ".gz", ".png", ".jpg"):
            continue
        try:
            t = read_text(p)
        except Exception:
            continue
        if "BEGIN OPENSSH PRIVATE KEY" in t or "AAAAC3NzaC1lZDI1NTE5AAAAIItNlI1m" in t:
            # 模板里的占位符不会命中，这里如果命中说明还有残留的真实密钥
            bad.append(str(p.relative_to(mac)))
    if bad:
        raise SystemExit("自检失败，以下文件仍包含真实密钥：%s" % ", ".join(bad))
    print("[prepare] done: RootSSHCarPlay macOS source ready")


if __name__ == "__main__":
    main()
