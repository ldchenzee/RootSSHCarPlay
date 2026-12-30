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

    var body: some View {
        ScrollView {
            VStack(alignment: .leading, spacing: 14) {
                Text("CarPlay 一键部署").font(.largeTitle).bold()
                Text("先在上一个页面连通车机 SSH 隧道，再点下面按钮。安装包已内置，自动上传、校验、备份旧版本并启动 CarPlay。")
                    .font(.subheadline).foregroundStyle(.secondary)

                GroupBox {
                    VStack(alignment: .leading, spacing: 10) {
                        HStack(spacing: 12) {
                            Button {
                                Task { await model.install() }
                            } label: {
                                Label("一键安装 / 更新 CarPlay", systemImage: "arrow.down.circle")
                            }
                            .buttonStyle(.borderedProminent)
                            .controlSize(.large)
                            .disabled(model.busy)

                            Button {
                                Task { await model.checkState() }
                            } label: {
                                Label("检查车机状态", systemImage: "checkmark.circle")
                            }
                            .controlSize(.large)
                            .disabled(model.busy)

                            if model.busy { ProgressView().controlSize(.small) }
                        }
                        Text(model.status).font(.callout).fixedSize(horizontal: false, vertical: true)
                        if !model.healthText.isEmpty {
                            Text(model.healthText)
                                .font(.system(.caption, design: .monospaced))
                                .foregroundStyle(.secondary)
                                .textSelection(.enabled)
                                .fixedSize(horizontal: false, vertical: true)
                        }
                    }.padding(4)
                } label: {
                    Label("CarPlay 部署", systemImage: "play.rectangle")
                }

                GroupBox {
                    TextEditor(text: $model.log)
                        .font(.system(.caption, design: .monospaced))
                        .frame(minHeight: 260)
                } label: {
                    Label("部署日志", systemImage: "doc.text")
                }

                GroupBox {
                    VStack(alignment: .leading, spacing: 6) {
                        Text("• 首次使用需先在上一个页面制作 U 盘并确认「车机隧道 2200：已连通」。")
                        Text("• 安装完成后，在车机上打开 CarPlay；以后车机重启只需重新插一次同一个 U 盘。")
                        Text("• 安装包内置在 App 里，离线也能安装，不需要额外下载。")
                    }.font(.callout).foregroundStyle(.secondary)
                } label: {
                    Label("使用说明", systemImage: "info.circle")
                }
            }
            .padding(22)
        }
    }
}
