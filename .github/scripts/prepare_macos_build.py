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
import re
import shutil
import sys

HERE = pathlib.Path(__file__).resolve().parent
MACOS_SRC = HERE.parent / "macos"
PAYLOAD_SHA256 = "2929c1d33f1b2035426fc5bb47701e779e29ed46878812c45a5daecd06096c31"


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


def replace_between(path, start, end, new, label=""):
    txt = read_text(path)
    i = txt.find(start)
    if i < 0:
        raise SystemExit("找不到起始内容：%s\n%s" % (path, label or start[:120]))
    j = txt.find(end, i)
    if j < 0:
        raise SystemExit("找不到结束内容：%s\n%s" % (path, label or end[:120]))
    write_text(path, txt[:i] + new + txt[j:])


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

    # 放入支持 AMD / Atom 双模式的 lvm_usb.py 与 Atom 资源
    lvm_py = MACOS_SRC / "lvm_usb.py"
    if not lvm_py.is_file():
        raise SystemExit("找不到 macOS lvm_usb.py：%s" % lvm_py)
    shutil.copy2(lvm_py, mac / "lvm_usb.py")
    os.chmod(mac / "lvm_usb.py", 0o755)
    atom_dir = mac / "lvm"
    atom_dir.mkdir(parents=True, exist_ok=True)
    for name in ("atom_base.img.gz", "atom_loader.sh", "atom_agent.sh"):
        src = MACOS_SRC / "atom" / name
        if not src.is_file():
            raise SystemExit("找不到 Atom 资源：%s" % src)
        shutil.copy2(src, atom_dir / name)
    print("[prepare] lvm_usb.py + Atom resources ok")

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

    # ---------- 4b. 300.12 AMD / Atom 双模式 ----------
    replace_between(
        main_swift,
        "    // MARK: 300.12（LVM 触发链，整盘 128 MiB，会清空 U 盘）\n",
        "    func inspectLVM() async {",
        '''    // MARK: 300.12（AMD / Atom 双模式触发链，整盘 128 MiB，会清空 U 盘）
    /// ① 用当前选中的网卡 IP 生成 128 MiB 对应模式镜像（lvm_usb.py --build --mode amd|atom）
    /// ② 以 App 自身身份 osascript 提权整盘写入并逐字节回读校验。
    func createLVMUSB(mode: String) async {
        let mode = mode.lowercased()
        let label = mode == "atom" ? "300.12 Atom" : "300.12 AMD"
        guard !selectedDisk.isEmpty else { lvmMsg = "⚠️ 先选择 U 盘（点“刷新 U 盘”）"; return }
        let ip = selectedNic.isEmpty ? (nics.first?.ip ?? "") : selectedNic
        guard !ip.isEmpty else { lvmMsg = "⚠️ 未探测到电脑 IP，请检查网络"; return }
        lvmBusy = true
        lvmMsg = "① 准备后台服务（HTTP 8000 / 反向 SSH 2222）…"
        await startServices(silent: true)
        lvmMsg = "② 生成 128 MiB \\(label) 镜像（REV_HOSTS=\\(ip)）…"
        var ipArgs = [ip]
        for n in nics where !n.ip.isEmpty && !ipArgs.contains(n.ip) { ipArgs.append(n.ip) }
        var args = ["--build", "--mode", mode, "--ips", ipArgs.joined(separator: " ")]
        if mode == "atom" { args += ["--tunnel-port", "2200"] }
        let (brc, bo) = await pyScript("lvm_usb.py", args)
        guard brc == 0, let bd = bo.data(using: .utf8),
              let bj = try? JSONSerialization.jsonObject(with: bd) as? [String: Any],
              let img = bj["path"] as? String else {
            lvmBusy = false
            lvmMsg = "❌ 生成 \\(label) 镜像失败：\\n\\(bo)"
            return
        }
        lvmMsg = "③ 整盘写入 128 MiB \\(label) 到 \\(selectedDisk)（会清空该 U 盘），请输入系统密码…"
        let exe = Bundle.main.executablePath ?? Paths.scriptsDir + "/../MacOS/RootSSH"
        let inner = "\\(Backend.q(exe)) --write-lvm \\(Backend.q(selectedDisk)) \\(Backend.q(img))"
        let osa = "do shell script \\(Backend.osaq(inner)) with administrator privileges"
        let (rc, o) = Backend.run("osascript -e \\(Backend.q(osa))")
        lvmBusy = false
        if o.contains("-128") { lvmMsg = "已取消写入。"; return }
        if rc == 0 && o.contains("\\"ok\\": true") {
            lvmMsg = "✅ \\(label) 触发盘制作成功：整盘 128 MiB 并逐字节回读校验通过，会清空 U 盘原有数据。"
                  + "\\n插到车机 USB 口，等 5~10 秒再拔掉。"
        } else {
            lvmMsg = "❌ \\(label) 写盘失败：\\n\\(Backend.friendly(o))"
        }
    }

''',
        "createLVMUSB 支持 AMD/Atom",
    )

    replace_between(
        main_swift,
        "    func inspectLVM() async {",
        "\n    // MARK: Root SSH",
        '''    func inspectLVM() async {
        guard !selectedDisk.isEmpty else { lvmMsg = "⚠️ 先选择 U 盘"; return }
        let (_, o) = await pyScript("lvm_usb.py", ["--inspect", selectedDisk])
        if let d = o.data(using: .utf8),
           let j = try? JSONSerialization.jsonObject(with: d) as? [String: Any] {
            let mode = (j["mode"] as? String) ?? "unknown"
            let boot = (j["is_lvm_boot"] as? Bool) ?? false
            let agent = (j["has_agent"] as? Bool) ?? false
            let strict = (j["strict_host_key"] as? Bool) ?? false
            let hosts = (j["hosts"] as? String) ?? ""
            let modeName = mode == "atom" ? "Atom" : (mode == "amd" ? "AMD" : "未知")
            let bootText = boot ? "是" : "否"
            let agentText = agent ? "是" : "否"
            let strictText = strict ? "是" : "否"
            let hostsText = hosts.isEmpty ? "（空）" : hosts
            lvmMsg = "300.12 盘检查：模式=\\(modeName)，触发盘=\\(bootText)，SSH 代理=\\(agentText)"
                + (mode == "atom" ? "，严格主机指纹=\\(strictText)" : "")
                + "，写入 IP=\\(hostsText)"
        } else {
            lvmMsg = "300.12 盘检查结果：\\n" + o
        }
    }
''',
        "inspectLVM 解析 AMD/Atom",
    )

    replace_once(
        main_swift,
        '                    Text("一键制作 U 盘触发盘、启动 HTTP + 反向 SSH；SSH 连通后自动读取车机配置表并生成可改开关。")',
        '                    Text("一键制作 U 盘触发盘（300.12 以下 / AMD / Atom）、启动 HTTP + 反向 SSH；SSH 连通后自动读取车机配置表并生成可改开关。")',
        "首页副标题更新",
    )
    replace_once(
        main_swift,
        '                } label: { Label("2. 专用 U 盘（只写末尾 N-2 扇区，不会清空现有文件）", systemImage: "sdcard") }',
        '                } label: { Label("2. 专用 U 盘（300.12 以下系统：只写末尾 N-2 扇区，不会清空现有文件）", systemImage: "sdcard") }',
        "第 2 区标题更新",
    )
    replace_between(
        main_swift,
        "                GroupBox {\n                    VStack(alignment: .leading, spacing: 8) {\n                        Text(\"2026.26.300.12 车机走 LVM 触发链",
        '                } label: { Label("2b. 300.12 车机：LVM 触发盘（整盘 128 MiB，会清空 U 盘）", systemImage: "internaldrive") }',
        '''                GroupBox {
                    VStack(alignment: .leading, spacing: 8) {
                        Text("300.12 以下系统只写 U 盘末尾扇区；300.12 系统整盘写入 128 MiB，会清空该 U 盘原有文件（专用 U 盘，≥ 128 MiB）。")
                            .font(.caption).foregroundStyle(.secondary)
                        Text("300.12 分 AMD / Atom 两种触发镜像，制作时用当前选中的网卡 IP 自动生成；换 Wi-Fi 要重做。")
                            .font(.caption).foregroundStyle(.secondary)
                        HStack(spacing: 10) {
                            Button {
                                Task { await backend.createUSB() }
                            } label: { Label("300.12 以下系统", systemImage: "bolt.fill").frame(minWidth: 150) }
                            .buttonStyle(.borderedProminent).tint(.green).controlSize(.large)
                            .disabled(backend.busy || backend.lvmBusy || backend.selectedDisk.isEmpty)

                            Button {
                                Task { await backend.createLVMUSB(mode: "amd") }
                            } label: { Label("300.12 AMD", systemImage: "externaldrive.badge.plus").frame(minWidth: 150) }
                            .buttonStyle(.borderedProminent).tint(.orange).controlSize(.large)
                            .disabled(backend.lvmBusy || backend.busy || backend.selectedDisk.isEmpty)

                            Button {
                                Task { await backend.createLVMUSB(mode: "atom") }
                            } label: { Label("300.12 Atom", systemImage: "externaldrive.badge.plus").frame(minWidth: 150) }
                            .buttonStyle(.borderedProminent).tint(.blue).controlSize(.large)
                            .disabled(backend.lvmBusy || backend.busy || backend.selectedDisk.isEmpty)

                            Button("300.12 盘检查") { Task { await backend.inspectLVM() } }
                                .controlSize(.large)
                                .disabled(backend.busy || backend.lvmBusy || backend.selectedDisk.isEmpty)
                            if backend.busy || backend.lvmBusy { ProgressView().controlSize(.small) }
                        }
                        if !backend.usbMsg.isEmpty {
                            Text(backend.usbMsg).font(.callout).foregroundStyle(.secondary)
                                .textSelection(.enabled).frame(maxWidth: .infinity, alignment: .leading)
                        }
                        if !backend.lvmMsg.isEmpty {
                            Text(backend.lvmMsg).font(.callout).foregroundStyle(.secondary)
                                .textSelection(.enabled).frame(maxWidth: .infinity, alignment: .leading)
                        }
                    }.padding(4)
''',
        "2b 区三按钮同排",
    )
    replace_once(
        main_swift,
        '                } label: { Label("2b. 300.12 车机：LVM 触发盘（整盘 128 MiB，会清空 U 盘）", systemImage: "internaldrive") }',
        '                } label: { Label("2b. U 盘一键制作（300.12 以下 / AMD / Atom）", systemImage: "internaldrive") }',
        "2b 区标题更新",
    )
    replace_once(
        main_swift,
        '''                        HStack(spacing: 10) {
                            Button {
                                Task { await backend.createUSB() }
                            } label: { Label("一键制作 U 盘并启动 SSH", systemImage: "bolt.fill").frame(minWidth: 180) }
                            .buttonStyle(.borderedProminent).controlSize(.large)
                            .disabled(backend.busy || backend.selectedDisk.isEmpty)

                            Button("只启动 SSH 通道") { Task { await backend.startServices() } }''',
        '''                        HStack(spacing: 10) {
                            Button("只启动 SSH 通道") { Task { await backend.startServices() } }''',
        "移除第 3 区重复制作按钮",
    )
    replace_once(
        main_swift,
        '                } label: { Label("3. 一键操作", systemImage: "gearshape.2") }',
        '                } label: { Label("3. SSH 通道与后台服务", systemImage: "gearshape.2") }',
        "第 3 区标题更新",
    )
    replace_once(
        main_swift,
        '''                Text("用法：插好专用 U 盘 → 点「一键制作」→ 把 U 盘插到车机等 3~5 秒再拔掉 → 通道连通后自动读取配置。电脑和车机必须在同一个可互通的 Wi-Fi；换 Wi-Fi 后要重新制作一次 U 盘。"
                     + "300.12 车机：点 2b 区「制作 300.12 LVM 触发盘（整盘写）」（会清空 U 盘），插车机等 5~10 秒再拔。")''',
        '''                Text("用法：插好专用 U 盘 → 在 2b 区按车机版本点对应按钮：绿色「300.12 以下系统」（只写末扇区），黄色「300.12 AMD」或蓝色「300.12 Atom」（整盘写 128 MiB，会清空 U 盘）→ 插到车机等 5~10 秒再拔掉 → 通道连通后自动读取配置。电脑和车机必须在同一个可互通的 Wi-Fi；换 Wi-Fi 后要重新制作一次 U 盘。")''',
        "底部用法文案更新",
    )

    # 300.12 整盘写后做 128 MiB 逐字节回读校验（AMD / Atom 通用）
    disk_swift = mac / "app" / "RootSSH" / "DiskWriter.swift"
    replace_once(
        disk_swift,
        '''        // 关句柄重新打开回读校验（只验车机真正读的两块：LBA 0..20 与 LBA 131072 起 8 KB）
        let rfd = open(path, O_RDONLY)
        if rfd < 0 { msg = "回读打开失败：\\(String(cString: strerror(errno)))"; return done() }
        defer { close(rfd) }
        var blk = [UInt8](repeating: 0, count: lvmBlobBytes + lvmAgentBytes)
        let n1 = pread(rfd, &blk, lvmBlobBytes, 0)
        let n2 = pread(rfd, &blk[lvmBlobBytes], lvmAgentBytes, off_t(lvmAgentLBA * 512))
        let exp = [UInt8](data)
        if n1 != lvmBlobBytes || n2 != lvmAgentBytes {
            msg = "回读失败（blob \\(n1)/\\(lvmBlobBytes)，agent \\(n2)/\\(lvmAgentBytes)）"; return done()
        }
        if let bad = (0..<lvmBlobBytes).first(where: { blk[$0] != exp[$0] }) {
            msg = "回读校验失败：LBA 0 区第 \\(bad) 字节不一致（读 0x\\(String(format: "%02x", blk[bad]))"
                + "，应 0x\\(String(format: "%02x", exp[bad]))），换一个 U 盘重试"
            return done()
        }
        let abase = lvmAgentLBA * 512
        if let bad = (0..<lvmAgentBytes).first(where: { blk[lvmBlobBytes + $0] != exp[abase + $0] }) {
            msg = "回读校验失败：LBA \\(lvmAgentLBA) 代理第 \\(bad) 字节不一致（读 0x\\(String(format: "%02x", blk[lvmBlobBytes + bad]))"
                + "，应 0x\\(String(format: "%02x", exp[abase + bad]))），换一个 U 盘重试"
            return done()
        }
        ok = true
        msg = "已整盘写入 128 MiB LVM 镜像（LBA 0 blob + LBA \\(lvmAgentLBA) 代理），会清空该 U 盘原有数据"''',
        '''        // 关句柄重新打开回读，128 MiB 整盘逐字节校验（AMD / Atom 通用）
        let rfd = open(path, O_RDONLY)
        if rfd < 0 { msg = "回读打开失败：\\(String(cString: strerror(errno)))"; return done() }
        defer { close(rfd) }
        let chunk = 4 * 1024 * 1024
        var buf = [UInt8](repeating: 0, count: chunk)
        var pos = 0
        while pos < data.count {
            let want = min(chunk, data.count - pos)
            let got = pread(rfd, &buf, want, off_t(pos))
            if got != want {
                msg = "回读失败于偏移 \\(pos)：\\(got)/\\(want) 字节"; return done()
            }
            let bad = data.withUnsafeBytes { (raw: UnsafeRawBufferPointer) -> Int in
                let p = raw.baseAddress!.assumingMemoryBound(to: UInt8.self)
                for i in 0..<want {
                    if buf[i] != p[pos + i] { return i }
                }
                return -1
            }
            if bad >= 0 {
                msg = "回读校验失败：偏移 \\(pos + bad) 字节不一致（读 0x\\(String(format: "%02x", buf[bad]))"
                    + "，应 0x\\(String(format: "%02x", data[pos + bad]))），换一个 U 盘重试"
                return done()
            }
            pos += want
        }
        ok = true
        msg = "已整盘写入 128 MiB 并逐字节回读校验通过（LBA 0 + LBA \\(lvmAgentLBA) 代理），会清空该 U 盘原有数据"''',
        "300.12 整盘逐字节回读校验",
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

    # ---------- 8. lvm_usb.py 已在第 2 步替换为 AMD/Atom 双模式版本 ----------
    if not (mac / "lvm_usb.py").is_file():
        raise SystemExit("lvm_usb.py 未复制到 mac 目录")
    print("[prepare] lvm_usb.py AMD/Atom ready")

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
        if "AAAAC3NzaC1lZDI1NTE5AAAAIItNlI1m" in t:
            bad.append(str(p.relative_to(mac)))
            continue
        if re.search(r"-----BEGIN OPENSSH PRIVATE KEY-----[\"']?[ \t]*\n[A-Za-z0-9+/=]{40,}", t):
            bad.append(str(p.relative_to(mac)))
    if bad:
        raise SystemExit("自检失败，以下文件仍包含真实密钥：%s" % ", ".join(bad))
    print("[prepare] done: RootSSHCarPlay macOS source ready")


if __name__ == "__main__":
    main()
