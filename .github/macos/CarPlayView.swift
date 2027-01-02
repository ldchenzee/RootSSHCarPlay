import SwiftUI
import Foundation

/// 首次启动时为本机生成独立 SSH 密钥（不再把作者私钥打进公开安装包）。
func ensureLocalKeys() {
    let dir = Paths.scriptsDir + "/ssh"
    try? FileManager.default.createDirectory(atPath: dir, withIntermediateDirectories: true)
    for name in ["id_tesla", "id_rev", "host_rev_key"] {
        let priv = dir + "/" + name
        let pub = priv + ".pub"
        if !FileManager.default.fileExists(atPath: priv) {
            _ = Backend.run("ssh-keygen -q -t ed25519 -N '' -C rootsshcarplay -f \(Backend.q(priv)) >/dev/null 2>&1; chmod 600 \(Backend.q(priv)) 2>/dev/null; chmod 644 \(Backend.q(pub)) 2>/dev/null")
        }
        if !FileManager.default.fileExists(atPath: pub) {
            _ = Backend.run("ssh-keygen -y -f \(Backend.q(priv)) > \(Backend.q(pub)) 2>/dev/null; chmod 644 \(Backend.q(pub)) 2>/dev/null")
        }
    }
}

@MainActor
final class CarPlayModel: ObservableObject {
    @Published var busy = false
    @Published var status = "点击「检查车机状态」查看 CarPlay 当前运行情况。"
    @Published var log = "（暂无日志）"
    @Published var healthText = ""
    @Published var installed = false
    @Published var coreReady = false
    @Published var btReady = false
    @Published var apReady = false

    private func runCarPlay(_ args: [String]) async -> (Int32, String) {
        let a = args.map(Backend.q).joined(separator: " ")
        let cmd = "cd \(Backend.q(Paths.scriptsDir)) && \(Paths.python) \(Backend.q("carplay.py")) \(a)"
        return await Backend.runAsync(cmd, env: ["PYTHONPATH": Paths.vendor])
    }

    private func parseJSON(_ o: String) -> [String: Any]? {
        guard let s = o.range(of: "{"),
              let d = String(o[s.lowerBound...]).data(using: .utf8) else { return nil }
        return (try? JSONSerialization.jsonObject(with: d)) as? [String: Any]
    }

    private func flag(_ b: Bool) -> String { b ? "是" : "否" }

    private func bn(_ h: [String: Any], _ key: String) -> Bool {
        if let b = h[key] as? Bool { return b }
        if let n = h[key] as? NSNumber { return n.boolValue }
        if let s = h[key] as? String { return s == "1" || s.lowercased() == "true" }
        return false
    }

    @discardableResult
    private func applyHealth(_ j: [String: Any], updateStatus: Bool = true) -> Bool {
        guard let h = j["health"] as? [String: Any] else { return false }
        let rootd = bn(h, "ROOTD")
        let sup = bn(h, "SUP")
        let rx = bn(h, "RX")
        let view = bn(h, "VIEW")
        let port = bn(h, "PORT")
        let sock = bn(h, "SOCK")
        let core = rootd && sup && rx && view && port && sock
        let bt = bn(h, "BT")
        let apType = bn(h, "APTYPE")
        let apIp = bn(h, "APIP")
        let wpa = bn(h, "WPA")
        let dhcp = bn(h, "DHCP")
        let ap = apType && apIp && wpa && dhcp
        let boot = bn(h, "BOOT")
        let bootDone = bn(h, "BOOTDONE")
        let inst = bn(h, "INSTALLED")
        coreReady = core
        btReady = bt
        apReady = ap
        installed = inst
        healthText = "核心服务：\(core ? "正常" : "未就绪")（rootd \(flag(rootd)) / 守护 \(flag(sup)) / 接收 \(flag(rx)) / 画面 \(flag(view)) / 7000端口 \(flag(port)) / socket \(flag(sock))）\n"
            + "蓝牙：\(bt ? "已开启" : "未就绪")\n"
            + "热点：\(ap ? "正常" : "未就绪")（AP模式 \(flag(apType)) / 192.168.66.1 \(flag(apIp)) / wpa \(flag(wpa)) / DHCP \(flag(dhcp))）\n"
            + "开机自启：\(boot ? "运行中" : "未运行")，完成标记：\(bootDone ? "已完成" : "未完成")\n"
            + "安装记录：\(inst ? "已安装" : "未找到安装记录")"
        if updateStatus {
            if core && bt && ap {
                status = "✅ 状态正常：核心服务、蓝牙、热点已全部就绪。"
            } else if core {
                status = "⚠️ CarPlay 核心已启动，蓝牙或热点仍在恢复。"
            } else if inst {
                status = "已安装 CarPlay，但核心服务当前未运行。"
            } else {
                status = "未检测到 CarPlay 安装或服务运行，点「一键安装 / 更新 CarPlay」开始部署。"
            }
        }
        return core && bt && ap
    }

    func checkState() async {
        if busy { return }
        busy = true
        status = "正在检查车机 CarPlay 状态…"
        let (rc, o) = await runCarPlay(["--check"])
        busy = false
        guard rc == 0, let j = parseJSON(o) else {
            status = "❌ 检查失败：无法执行检查脚本。"
            log = o
            return
        }
        if !((j["ok"] as? Bool) ?? false) {
            let msg = (j["msg"] as? String) ?? "车机隧道未连通或车机无响应"
            status = "❌ 检查失败：\(msg)"
            log = o
            return
        }
        _ = applyHealth(j)
        if let tail = j["tail"] as? String, !tail.isEmpty {
            healthText += "\n\n最近车机日志：\n" + tail
        }
    }

    func install() async {
        if busy { return }
        busy = true
        log = "开始部署 CarPlay…\n"
        status = "正在上传并安装 CarPlay（约 1～3 分钟）…"
        let (rc, o) = await runCarPlay(["--install"])
        guard rc == 0, let j = parseJSON(o), ((j["ok"] as? Bool) ?? false) else {
            busy = false
            log += o + "\n"
            status = "❌ 安装脚本执行失败，请查看下方日志。"
            return
        }
        if let lg = j["log"] as? String, !lg.isEmpty { log += lg + "\n" }
        log += "[5/6] 安装脚本已完成，等待 CarPlay 服务启动（最长约 165 秒）…\n"
        status = "安装脚本已完成，正在等待 CarPlay 启动…"

        var allReady = false
        var coreSeen = false
        var failedEarly = false
        var lastPhase = -1

        for i in 0..<66 {
            if i > 0 { try? await Task.sleep(nanoseconds: 2_500_000_000) }
            let (crc, co) = await runCarPlay(["--check"])
            guard crc == 0, let cj = parseJSON(co), let h = cj["health"] as? [String: Any] else { continue }
            _ = applyHealth(cj, updateStatus: false)
            let core = coreReady
            let bt = btReady
            let ap = apReady
            if core && !coreSeen {
                coreSeen = true
                log += "      CarPlay 核心进程已启动，继续等待蓝牙/热点…\n"
            }
            if core && bt && ap { allReady = true; break }
            if bn(h, "BOOTDONE") && !core { failedEarly = true; break }
            let phase = (core ? 4 : 0) + (bt ? 1 : 0) + (ap ? 2 : 0)
            if phase != lastPhase {
                lastPhase = phase
                log += "      启动进度：核心=\(core ? "正常" : "等待") 蓝牙=\(bt ? "正常" : "等待") 热点=\(ap ? "正常" : "等待")\n"
            }
            let waited = Int(Double(i + 1) * 2.5)
            status = "正在启动 CarPlay… 已等待 \(waited) 秒（核心:\(core ? "正常" : "等待") 蓝牙:\(bt ? "正常" : "等待") 热点:\(ap ? "正常" : "等待")）"
        }

        busy = false
        if allReady {
            log += "[6/6] 部署完成：CarPlay 核心、蓝牙、热点全部就绪。以后每次车机重启，只需重新插一次同一个 U 盘，CarPlay、蓝牙、热点会自动启动。\n"
            status = "✅ 安装完成：CarPlay 已启动（蓝牙、热点正常）。"
        } else if coreReady {
            log += "[5/6] CarPlay 核心已启动，但蓝牙或热点仍在恢复（后台会继续自动处理）。\n"
            status = "⚠️ CarPlay 核心已启动，蓝牙/热点仍在恢复；请等 30 秒后点「检查车机状态」。"
        } else {
            let why = failedEarly ? "CarPlay 启动失败（文件已安装，但服务没有起来）" : "等待 CarPlay 启动超时（已等待约 165 秒）"
            log += "失败：\(why)\n"
            let (trc, to) = await runCarPlay(["--check"])
            if trc == 0, let tj = parseJSON(to), let tail = tj["tail"] as? String, !tail.isEmpty {
                log += "最近车机启动日志：\n" + tail + "\n"
            }
            status = "❌ 启动未完成，请查看下方日志。"
        }
    }
}


struct CarPlayView: View {
    @StateObject private var model = CarPlayModel()

    private var progress: Double {
        if model.busy { return 0.55 }
        if model.coreReady && model.btReady && model.apReady { return 1.0 }
        if model.coreReady { return 0.75 }
        if model.installed { return 0.35 }
        return 0.0
    }

    private var allReady: Bool { model.coreReady && model.btReady && model.apReady }

    var body: some View {
        ScrollView {
            VStack(alignment: .leading, spacing: 14) {
                HStack(alignment: .top, spacing: 14) {
                    heroCard
                    VStack(alignment: .leading, spacing: 14) {
                        healthCard
                        featureCard
                    }
                    .frame(width: 292)
                }

                if !model.healthText.isEmpty {
                    MacCard(padding: 14) {
                        VStack(alignment: .leading, spacing: 8) {
                            Text("详细检查结果")
                                .font(.system(size: 11.5, weight: .semibold))
                                .foregroundStyle(MacTheme.muted)
                            Text(model.healthText)
                                .font(.system(size: 9.5, design: .monospaced))
                                .foregroundStyle(MacTheme.muted)
                                .textSelection(.enabled)
                                .fixedSize(horizontal: false, vertical: true)
                        }
                    }
                }

                logCard
                tipsCard
            }
            .padding(.horizontal, 24)
            .padding(.bottom, 24)
        }
        .onAppear {
            Task { await model.checkState() }
        }
    }

    private var heroCard: some View {
        MacCard {
            VStack(alignment: .leading, spacing: 14) {
                HStack(alignment: .top, spacing: 12) {
                    ZStack {
                        RoundedRectangle(cornerRadius: 12, style: .continuous)
                            .fill(MacTheme.green.opacity(0.14))
                            .frame(width: 44, height: 44)
                        Image(systemName: "play.rectangle.fill")
                            .font(.system(size: 19, weight: .semibold))
                            .foregroundStyle(MacTheme.green)
                    }
                    VStack(alignment: .leading, spacing: 4) {
                        Text("CarPlay 一键安装 / 更新")
                            .font(.system(size: 17, weight: .bold))
                            .foregroundStyle(MacTheme.text)
                        Text("车机连上后，点下面的大按钮就行。安装过程中不要拔 U 盘，也不要关闭窗口。安装包已内置，不用额外下载。")
                            .font(.system(size: 10.5))
                            .foregroundStyle(MacTheme.muted)
                            .fixedSize(horizontal: false, vertical: true)
                    }
                    Spacer(minLength: 8)
                    Text(model.busy ? "进行中" : (allReady ? "全部正常" : (model.installed ? "已安装" : "未安装")))
                        .font(.system(size: 9.5, weight: .semibold))
                        .foregroundStyle(allReady ? MacTheme.green : MacTheme.muted)
                        .padding(.horizontal, 9)
                        .padding(.vertical, 4)
                        .background((allReady ? MacTheme.green : MacTheme.muted).opacity(0.12))
                        .clipShape(Capsule())
                        .overlay(
                            Capsule().stroke((allReady ? MacTheme.green : MacTheme.line).opacity(0.4), lineWidth: 1)
                        )
                }

                VStack(alignment: .leading, spacing: 7) {
                    HStack(alignment: .top, spacing: 6) {
                        Text("现在状态：")
                            .font(.system(size: 10))
                            .foregroundStyle(MacTheme.muted)
                        Text(model.status)
                            .font(.system(size: 11, weight: .semibold))
                            .foregroundStyle(MacTheme.text)
                            .fixedSize(horizontal: false, vertical: true)
                    }
                    ProgressView(value: progress)
                        .progressViewStyle(.linear)
                        .tint(MacTheme.green)
                }

                HStack(spacing: 10) {
                    Button {
                        Task { await model.install() }
                    } label: {
                        Label("一键安装 / 更新 CarPlay", systemImage: "bolt.fill")
                    }
                    .buttonStyle(MacPrimaryButtonStyle(height: 40))
                    .disabled(model.busy)
                    .opacity(model.busy ? 0.55 : 1.0)

                    Button {
                        Task { await model.checkState() }
                    } label: {
                        Label("检查是否正常", systemImage: "checkmark.circle")
                    }
                    .buttonStyle(MacGhostButtonStyle(height: 40))
                    .disabled(model.busy)
                    .opacity(model.busy ? 0.55 : 1.0)

                    if model.busy {
                        ProgressView().controlSize(.small)
                    }
                    Spacer(minLength: 0)
                }

                HStack(spacing: 8) {
                    stepPill("1", "连上车机", model.installed || model.coreReady)
                    Image(systemName: "chevron.right")
                        .font(.system(size: 8, weight: .semibold))
                        .foregroundStyle(MacTheme.dim)
                    stepPill("2", "安装 CarPlay", model.installed)
                    Image(systemName: "chevron.right")
                        .font(.system(size: 8, weight: .semibold))
                        .foregroundStyle(MacTheme.dim)
                    stepPill("3", "重启服务", allReady)
                    Spacer(minLength: 0)
                }
            }
        }
    }

    private func stepPill(_ num: String, _ title: String, _ done: Bool) -> some View {
        HStack(spacing: 6) {
            Text(num)
                .font(.system(size: 9, weight: .bold, design: .monospaced))
                .foregroundStyle(done ? MacTheme.greenText : MacTheme.muted)
                .frame(width: 18, height: 18)
                .background(done ? MacTheme.green : MacTheme.panel2)
                .clipShape(Circle())
            Text(title)
                .font(.system(size: 10, weight: .semibold))
                .foregroundStyle(done ? MacTheme.text : MacTheme.muted)
        }
        .padding(.horizontal, 9)
        .padding(.vertical, 6)
        .background(MacTheme.panel2)
        .clipShape(Capsule())
        .overlay(Capsule().stroke(done ? MacTheme.green.opacity(0.35) : MacTheme.line, lineWidth: 1))
    }

    private var healthCard: some View {
        MacCard {
            VStack(alignment: .leading, spacing: 10) {
                HStack {
                    Text("现在好不好用？")
                        .font(.system(size: 12.5, weight: .bold))
                        .foregroundStyle(MacTheme.text)
                    Spacer()
                    Text(allReady ? "全部正常" : "待检查")
                        .font(.system(size: 9.5, weight: .semibold))
                        .foregroundStyle(allReady ? MacTheme.green : MacTheme.muted)
                        .padding(.horizontal, 8)
                        .padding(.vertical, 3)
                        .background((allReady ? MacTheme.green : MacTheme.muted).opacity(0.12))
                        .clipShape(Capsule())
                }
                healthRow("CarPlay 已安装", model.installed ? "已安装" : "未安装", model.installed)
                healthRow("核心服务", model.coreReady ? "运行中" : "未就绪", model.coreReady)
                healthRow("蓝牙", model.btReady ? "已连上" : "未连上", model.btReady)
                healthRow("Wi-Fi 热点", model.apReady ? "已打开" : "未打开", model.apReady)
            }
        }
    }

    private func healthRow(_ title: String, _ value: String, _ ok: Bool) -> some View {
        HStack(spacing: 8) {
            Circle()
                .fill(ok ? MacTheme.green : MacTheme.dim)
                .frame(width: 6, height: 6)
            Text(title)
                .font(.system(size: 10))
                .foregroundStyle(MacTheme.muted)
            Spacer()
            Text(value)
                .font(.system(size: 10, weight: .semibold))
                .foregroundStyle(ok ? MacTheme.green : MacTheme.muted)
        }
    }

    private var featureCard: some View {
        MacCard {
            VStack(alignment: .leading, spacing: 10) {
                Text("这一版已经包含")
                    .font(.system(size: 12.5, weight: .bold))
                    .foregroundStyle(MacTheme.text)
                LazyVGrid(columns: [GridItem(.adaptive(minimum: 76), spacing: 6, alignment: .leading)], alignment: .leading, spacing: 6) {
                    featureChip("剧场全屏")
                    featureChip("QtCar 防重启")
                    featureChip("新设置页")
                    featureChip("蓝牙自动恢复")
                    featureChip("热点自动恢复")
                    featureChip("一键修复")
                }
                Text("以后车机重启后，只要再插一次同一个 U 盘，CarPlay 就会自己启动。")
                    .font(.system(size: 9.5))
                    .foregroundStyle(MacTheme.muted)
                    .fixedSize(horizontal: false, vertical: true)
            }
        }
    }

    private func featureChip(_ title: String) -> some View {
        Text(title)
            .font(.system(size: 9.5, weight: .semibold))
            .foregroundStyle(MacTheme.muted)
            .padding(.horizontal, 8)
            .padding(.vertical, 5)
            .background(MacTheme.panel2)
            .clipShape(Capsule())
            .overlay(Capsule().stroke(MacTheme.line, lineWidth: 1))
    }

    private var logCard: some View {
        MacCard(padding: 14) {
            VStack(alignment: .leading, spacing: 8) {
                HStack {
                    Text("部署日志")
                        .font(.system(size: 11.5, weight: .semibold))
                        .foregroundStyle(MacTheme.muted)
                    Spacer()
                    if model.busy {
                        Text("正在处理，请稍等…")
                            .font(.system(size: 9.5))
                            .foregroundStyle(MacTheme.muted)
                    }
                }
                ScrollView {
                    Text(model.log)
                        .font(.system(size: 9.5, design: .monospaced))
                        .foregroundStyle(MacTheme.muted)
                        .frame(maxWidth: .infinity, alignment: .leading)
                        .textSelection(.enabled)
                }
                .frame(minHeight: 140, maxHeight: 180)
            }
        }
    }

    private var tipsCard: some View {
        MacCard(padding: 14) {
            VStack(alignment: .leading, spacing: 8) {
                Text("使用说明")
                    .font(.system(size: 11.5, weight: .semibold))
                    .foregroundStyle(MacTheme.muted)
                tipRow("先在第 01 步制作 U 盘并确认顶部显示「车机在线」。")
                tipRow("安装完成后，在车机上打开 CarPlay；以后车机重启只需重新插一次同一个 U 盘。")
                tipRow("安装包内置在 App 里，离线也能安装，不需要额外下载。")
            }
        }
    }

    private func tipRow(_ text: String) -> some View {
        HStack(alignment: .top, spacing: 7) {
            Circle().fill(MacTheme.green).frame(width: 5, height: 5).padding(.top, 5)
            Text(text)
                .font(.system(size: 10))
                .foregroundStyle(MacTheme.muted)
                .fixedSize(horizontal: false, vertical: true)
        }
    }
}
