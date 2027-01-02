import SwiftUI
import AppKit
import Foundation

// MARK: - 新版 macOS 界面主题（与 Windows EXE 深色六页界面保持一致）

enum MacTheme {
    static let bg = Color(red: 7.0 / 255.0, green: 16.0 / 255.0, blue: 22.0 / 255.0)
    static let bgDeep = Color(red: 5.0 / 255.0, green: 12.0 / 255.0, blue: 17.0 / 255.0)
    static let sideBg = Color(red: 6.0 / 255.0, green: 14.0 / 255.0, blue: 19.0 / 255.0)
    static let panel = Color(red: 12.0 / 255.0, green: 24.0 / 255.0, blue: 32.0 / 255.0)
    static let panel2 = Color(red: 10.0 / 255.0, green: 20.0 / 255.0, blue: 27.0 / 255.0)
    static let panel3 = Color(red: 7.0 / 255.0, green: 18.0 / 255.0, blue: 24.0 / 255.0)
    static let line = Color(red: 28.0 / 255.0, green: 49.0 / 255.0, blue: 61.0 / 255.0)
    static let lineSoft = Color(red: 19.0 / 255.0, green: 36.0 / 255.0, blue: 46.0 / 255.0)
    static let text = Color(red: 233.0 / 255.0, green: 242.0 / 255.0, blue: 245.0 / 255.0)
    static let muted = Color(red: 145.0 / 255.0, green: 169.0 / 255.0, blue: 182.0 / 255.0)
    static let dim = Color(red: 95.0 / 255.0, green: 122.0 / 255.0, blue: 136.0 / 255.0)
    static let green = Color(red: 62.0 / 255.0, green: 224.0 / 255.0, blue: 143.0 / 255.0)
    static let greenDeep = Color(red: 23.0 / 255.0, green: 179.0 / 255.0, blue: 108.0 / 255.0)
    static let greenText = Color(red: 4.0 / 255.0, green: 25.0 / 255.0, blue: 15.0 / 255.0)
    static let yellow = Color(red: 242.0 / 255.0, green: 193.0 / 255.0, blue: 78.0 / 255.0)
    static let yellowText = Color(red: 30.0 / 255.0, green: 20.0 / 255.0, blue: 2.0 / 255.0)
    static let blue = Color(red: 91.0 / 255.0, green: 182.0 / 255.0, blue: 255.0 / 255.0)
    static let blueText = Color(red: 3.0 / 255.0, green: 18.0 / 255.0, blue: 32.0 / 255.0)
    static let red = Color(red: 255.0 / 255.0, green: 107.0 / 255.0, blue: 120.0 / 255.0)
    static let orange = Color(red: 255.0 / 255.0, green: 190.0 / 255.0, blue: 110.0 / 255.0)
    static let purple = Color(red: 180.0 / 255.0, green: 154.0 / 255.0, blue: 255.0 / 255.0)
}

struct MacCard<Content: View>: View {
    var padding: CGFloat
    let content: Content

    init(padding: CGFloat = 16, @ViewBuilder content: () -> Content) {
        self.padding = padding
        self.content = content()
    }

    var body: some View {
        content
            .padding(padding)
            .frame(maxWidth: .infinity, alignment: .leading)
            .background(MacTheme.panel)
            .clipShape(RoundedRectangle(cornerRadius: 14, style: .continuous))
            .overlay(
                RoundedRectangle(cornerRadius: 14, style: .continuous)
                    .stroke(MacTheme.line, lineWidth: 1)
            )
    }
}

struct MacGroupBoxStyle: GroupBoxStyle {
    func makeBody(configuration: Configuration) -> some View {
        VStack(alignment: .leading, spacing: 10) {
            configuration.label
                .font(.system(size: 11.5, weight: .semibold))
                .foregroundStyle(MacTheme.muted)
            configuration.content
        }
        .padding(14)
        .frame(maxWidth: .infinity, alignment: .leading)
        .background(MacTheme.panel)
        .clipShape(RoundedRectangle(cornerRadius: 12, style: .continuous))
        .overlay(
            RoundedRectangle(cornerRadius: 12, style: .continuous)
                .stroke(MacTheme.line, lineWidth: 1)
        )
    }
}

struct MacPrimaryButtonStyle: ButtonStyle {
    var color: Color = MacTheme.green
    var textColor: Color = MacTheme.greenText
    var height: CGFloat = 34
    var fullWidth: Bool = false

    func makeBody(configuration: Configuration) -> some View {
        configuration.label
            .font(.system(size: 12, weight: .bold))
            .foregroundStyle(textColor.opacity(configuration.isPressed ? 0.75 : 1.0))
            .padding(.horizontal, 14)
            .frame(maxWidth: fullWidth ? CGFloat.infinity : nil, minHeight: height)
            .background(color.opacity(configuration.isPressed ? 0.8 : 1.0))
            .clipShape(RoundedRectangle(cornerRadius: 9, style: .continuous))
    }
}

struct MacGhostButtonStyle: ButtonStyle {
    var height: CGFloat = 32
    var tint: Color = MacTheme.muted
    var fullWidth: Bool = false

    func makeBody(configuration: Configuration) -> some View {
        configuration.label
            .font(.system(size: 11, weight: .semibold))
            .foregroundStyle(tint.opacity(configuration.isPressed ? 0.7 : 1.0))
            .padding(.horizontal, 12)
            .frame(maxWidth: fullWidth ? CGFloat.infinity : nil, minHeight: height)
            .background(MacTheme.panel2.opacity(configuration.isPressed ? 0.7 : 1.0))
            .clipShape(RoundedRectangle(cornerRadius: 9, style: .continuous))
            .overlay(
                RoundedRectangle(cornerRadius: 9, style: .continuous)
                    .stroke(MacTheme.line, lineWidth: 1)
            )
    }
}

// MARK: - 六个步骤

enum MacPage: String, CaseIterable, Identifiable {
    case home, config, cmd, files, ai, carplay

    var id: String { rawValue }

    var num: String {
        switch self {
        case .home: return "01"
        case .config: return "02"
        case .cmd: return "03"
        case .files: return "04"
        case .ai: return "05"
        case .carplay: return "06"
        }
    }

    var title: String {
        switch self {
        case .home: return "做 U 盘 / 连车机"
        case .config: return "改车机设置"
        case .cmd: return "高级命令"
        case .files: return "传文件"
        case .ai: return "AI 帮改"
        case .carplay: return "安装 CarPlay"
        }
    }

    var subtitle: String {
        switch self {
        case .home: return "先按车机版本做 U 盘，插到车上就连上"
        case .config: return "按一下想改的功能，改完点保存，会自动检查有没有改成功"
        case .cmd: return "给懂的人用；不懂别在这里乱输，去「AI 帮改」直接说中文更安全"
        case .files: return "把文件传到车机，或从车机下载；改动前会自动备份，不怕改坏"
        case .ai: return "用中文告诉它你想改什么，它先给建议，你点确认后才会真的改"
        case .carplay: return "点一个大按钮就能安装或更新，装完会自动检查蓝牙和热点"
        }
    }

    var icon: String {
        switch self {
        case .home: return "externaldrive"
        case .config: return "slider.horizontal.3"
        case .cmd: return "terminal"
        case .files: return "folder"
        case .ai: return "sparkles"
        case .carplay: return "play.rectangle"
        }
    }
}

struct MacNavButton: View {
    let page: MacPage
    let selected: Bool
    let action: () -> Void

    var body: some View {
        Button(action: action) {
            HStack(spacing: 10) {
                Image(systemName: page.icon)
                    .font(.system(size: 12.5, weight: .medium))
                    .foregroundStyle(selected ? MacTheme.green : MacTheme.muted)
                    .frame(width: 27, height: 27)
                    .background(selected ? MacTheme.green.opacity(0.14) : MacTheme.panel2)
                    .clipShape(RoundedRectangle(cornerRadius: 7, style: .continuous))
                Text(page.title)
                    .font(.system(size: 12.5, weight: .semibold))
                    .foregroundStyle(selected ? MacTheme.text : MacTheme.muted)
                    .lineLimit(1)
                Spacer(minLength: 4)
                Text(page.num)
                    .font(.system(size: 9, weight: .regular, design: .monospaced))
                    .foregroundStyle(selected ? MacTheme.green : MacTheme.dim)
            }
            .padding(.horizontal, 9)
            .frame(height: 40)
            .background(selected ? MacTheme.green.opacity(0.12) : Color.clear)
            .clipShape(RoundedRectangle(cornerRadius: 10, style: .continuous))
            .overlay(
                RoundedRectangle(cornerRadius: 10, style: .continuous)
                    .stroke(selected ? MacTheme.green.opacity(0.42) : Color.clear, lineWidth: 1)
            )
            .overlay(alignment: .leading) {
                if selected {
                    RoundedRectangle(cornerRadius: 1.5)
                        .fill(MacTheme.green)
                        .frame(width: 3, height: 20)
                }
            }
            .contentShape(Rectangle())
        }
        .buttonStyle(.plain)
    }
}

// MARK: - 主窗口

struct MacShellView: View {
    @StateObject private var backend = Backend()
    @State private var page: MacPage = {
        if let raw = ProcessInfo.processInfo.environment["ROOTSSH_PAGE"],
           let p = MacPage(rawValue: raw) {
            return p
        }
        return .home
    }()
    @State private var timer: Timer?

    private var stepIndex: Int {
        (MacPage.allCases.firstIndex(of: page) ?? 0) + 1
    }

    var body: some View {
        HStack(spacing: 0) {
            sidebar
            VStack(spacing: 0) {
                topBar
                Rectangle().fill(MacTheme.line).frame(height: 1)
                pageContent
                    .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .topLeading)
            }
            .background(MacTheme.bg)
        }
        .frame(minWidth: 1180, minHeight: 760)
        .background(MacTheme.bg)
        .preferredColorScheme(.dark)
        .tint(MacTheme.green)
        .groupBoxStyle(MacGroupBoxStyle())
        .onAppear {
            backend.refreshStatus()
            backend.refreshLogs()
            Task {
                await backend.refreshNics()
                await backend.refreshDisks()
            }
            timer = Timer.scheduledTimer(withTimeInterval: 2.0, repeats: true) { _ in
                Task { @MainActor in
                    backend.refreshStatus()
                }
            }
        }
        .onDisappear {
            timer?.invalidate()
            timer = nil
        }
    }

    private var sidebar: some View {
        VStack(alignment: .leading, spacing: 0) {
            HStack(spacing: 10) {
                ZStack {
                    RoundedRectangle(cornerRadius: 9, style: .continuous)
                        .fill(
                            LinearGradient(
                                colors: [MacTheme.green, MacTheme.greenDeep],
                                startPoint: .topLeading,
                                endPoint: .bottomTrailing
                            )
                        )
                    Image(systemName: "bolt.fill")
                        .font(.system(size: 16, weight: .bold))
                        .foregroundStyle(MacTheme.greenText)
                }
                .frame(width: 36, height: 36)

                VStack(alignment: .leading, spacing: 2) {
                    Text("RootSSHCarPlay")
                        .font(.system(size: 15, weight: .bold))
                        .foregroundStyle(MacTheme.text)
                    Text("车机工具台 · 苹果版")
                        .font(.system(size: 10))
                        .foregroundStyle(MacTheme.muted)
                }
            }
            .padding(.horizontal, 16)
            .padding(.top, 22)
            .padding(.bottom, 22)

            Text("按顺序做")
                .font(.system(size: 9.5, weight: .semibold))
                .foregroundStyle(MacTheme.dim)
                .padding(.horizontal, 18)
                .padding(.bottom, 8)

            VStack(spacing: 4) {
                ForEach(MacPage.allCases) { p in
                    MacNavButton(page: p, selected: page == p) {
                        page = p
                    }
                }
            }
            .padding(.horizontal, 10)

            Spacer(minLength: 12)

            VStack(alignment: .leading, spacing: 6) {
                HStack(spacing: 7) {
                    Image(systemName: "checkmark.shield.fill")
                        .font(.system(size: 12))
                        .foregroundStyle(MacTheme.green)
                    Text("本机密钥已就绪")
                        .font(.system(size: 11, weight: .semibold))
                        .foregroundStyle(MacTheme.text)
                }
                Text("首次启动会自动生成这台电脑自己的 SSH 密钥，不内置任何私钥。")
                    .font(.system(size: 9.5))
                    .foregroundStyle(MacTheme.muted)
                    .fixedSize(horizontal: false, vertical: true)
                HStack {
                    Text("v1.0.0")
                        .font(.system(size: 9, design: .monospaced))
                        .foregroundStyle(MacTheme.dim)
                    Spacer()
                    Text("macOS")
                        .font(.system(size: 9))
                        .foregroundStyle(MacTheme.dim)
                }
            }
            .padding(12)
            .background(MacTheme.panel)
            .clipShape(RoundedRectangle(cornerRadius: 12, style: .continuous))
            .overlay(
                RoundedRectangle(cornerRadius: 12, style: .continuous)
                    .stroke(MacTheme.line, lineWidth: 1)
            )
            .padding(.horizontal, 12)
            .padding(.bottom, 12)

            HStack(spacing: 7) {
                Circle()
                    .fill(backend.tunnelUp ? MacTheme.green : MacTheme.dim)
                    .frame(width: 7, height: 7)
                Text(backend.tunnelUp ? "车机通道 已连通" : "车机通道 未连接")
                    .font(.system(size: 9.5))
                    .foregroundStyle(MacTheme.muted)
                Spacer()
                Text("v1.0.0")
                    .font(.system(size: 9, design: .monospaced))
                    .foregroundStyle(MacTheme.dim)
            }
            .padding(.horizontal, 16)
            .padding(.bottom, 14)
        }
        .frame(width: 218)
        .background(MacTheme.sideBg)
        .overlay(alignment: .trailing) {
            Rectangle().fill(MacTheme.lineSoft).frame(width: 1)
        }
    }

    private var topBar: some View {
        HStack(alignment: .center, spacing: 12) {
            VStack(alignment: .leading, spacing: 4) {
                Text("第 \(stepIndex) 步 / 共 6 步")
                    .font(.system(size: 9.5, weight: .semibold))
                    .foregroundStyle(MacTheme.green)
                Text(page.title)
                    .font(.system(size: 22, weight: .bold))
                    .foregroundStyle(MacTheme.text)
                Text(page.subtitle)
                    .font(.system(size: 10.5))
                    .foregroundStyle(MacTheme.muted)
                    .lineLimit(1)
            }
            Spacer(minLength: 12)
            HStack(spacing: 9) {
                Circle()
                    .fill(backend.tunnelUp ? MacTheme.green : MacTheme.red)
                    .frame(width: 8, height: 8)
                VStack(alignment: .leading, spacing: 1) {
                    Text(backend.tunnelUp ? "车机在线" : "车机离线")
                        .font(.system(size: 12, weight: .semibold))
                        .foregroundStyle(MacTheme.text)
                    Text(backend.tunnelUp ? "已连上，可以操作" : "等待 U 盘 / 通道")
                        .font(.system(size: 9.5))
                        .foregroundStyle(MacTheme.muted)
                }
            }
            .padding(.horizontal, 14)
            .padding(.vertical, 8)
            .background(MacTheme.panel)
            .clipShape(RoundedRectangle(cornerRadius: 10, style: .continuous))
            .overlay(
                RoundedRectangle(cornerRadius: 10, style: .continuous)
                    .stroke(backend.tunnelUp ? MacTheme.green.opacity(0.35) : MacTheme.line, lineWidth: 1)
            )

            Button {
                backend.refreshStatus()
                Task {
                    await backend.refreshNics()
                    await backend.refreshDisks()
                }
            } label: {
                Image(systemName: "arrow.clockwise")
                    .font(.system(size: 13, weight: .semibold))
                    .foregroundStyle(MacTheme.muted)
                    .frame(width: 38, height: 38)
                    .background(MacTheme.panel)
                    .clipShape(RoundedRectangle(cornerRadius: 10, style: .continuous))
                    .overlay(
                        RoundedRectangle(cornerRadius: 10, style: .continuous)
                            .stroke(MacTheme.line, lineWidth: 1)
                    )
            }
            .buttonStyle(.plain)
        }
        .padding(.horizontal, 24)
        .padding(.top, 18)
        .padding(.bottom, 14)
    }

    @ViewBuilder
    private var pageContent: some View {
        switch page {
        case .home:
            MacHomePage(backend: backend)
        case .config:
            MacSettingsPage(backend: backend)
        case .cmd:
            CmdView(backend: backend)
        case .files:
            FilesView(backend: backend)
        case .ai:
            AIView(backend: backend)
        case .carplay:
            CarPlayView()
        }
    }
}

// MARK: - 01 做 U 盘 / 连车机

struct MacHomePage: View {
    @ObservedObject var backend: Backend
    @State private var timer: Timer?

    private var curNic: NicInfo? {
        backend.nics.first { $0.ip == backend.selectedNic }
    }
    private var curDisk: DiskInfo? {
        backend.disks.first { $0.device == backend.selectedDisk }
    }

    var body: some View {
        ScrollView {
            VStack(alignment: .leading, spacing: 14) {
                deviceStrip

                HStack(alignment: .top, spacing: 14) {
                    VStack(alignment: .leading, spacing: 14) {
                        makeCard
                        maintenanceCard
                    }
                    VStack(alignment: .leading, spacing: 14) {
                        statusCard
                        stepsCard
                    }
                    .frame(width: 288)
                }

                logCard
            }
            .padding(.horizontal, 24)
            .padding(.bottom, 24)
        }
        .onAppear {
            backend.refreshLogs()
            timer = Timer.scheduledTimer(withTimeInterval: 1.8, repeats: true) { _ in
                Task { @MainActor in backend.refreshLogs() }
            }
        }
        .onDisappear {
            timer?.invalidate()
            timer = nil
        }
    }

    private var deviceStrip: some View {
        MacCard(padding: 12) {
            HStack(spacing: 14) {
                HStack(spacing: 8) {
                    Image(systemName: "wifi")
                        .font(.system(size: 13, weight: .semibold))
                        .foregroundStyle(MacTheme.blue)
                    VStack(alignment: .leading, spacing: 2) {
                        Text("电脑网络")
                            .font(.system(size: 9.5))
                            .foregroundStyle(MacTheme.muted)
                        Picker("", selection: $backend.selectedNic) {
                            if backend.nics.isEmpty {
                                Text("未检测到网卡").tag("")
                            }
                            ForEach(backend.nics) { n in
                                Text(n.label).tag(n.ip)
                            }
                        }
                        .labelsHidden()
                        .pickerStyle(.menu)
                        .frame(width: 220, alignment: .leading)
                    }
                }

                Rectangle().fill(MacTheme.line).frame(width: 1, height: 30)

                HStack(spacing: 8) {
                    Image(systemName: "externaldrive")
                        .font(.system(size: 13, weight: .semibold))
                        .foregroundStyle(MacTheme.green)
                    VStack(alignment: .leading, spacing: 2) {
                        Text("目标 U 盘")
                            .font(.system(size: 9.5))
                            .foregroundStyle(MacTheme.muted)
                        Picker("", selection: $backend.selectedDisk) {
                            if backend.disks.isEmpty {
                                Text("未检测到外接盘").tag("")
                            }
                            ForEach(backend.disks) { d in
                                Text(d.label).tag(d.device)
                            }
                        }
                        .labelsHidden()
                        .pickerStyle(.menu)
                        .frame(width: 250, alignment: .leading)
                    }
                }

                Spacer(minLength: 8)

                HStack(spacing: 7) {
                    Circle()
                        .fill(backend.httpUp && backend.sshUp ? MacTheme.green : MacTheme.dim)
                        .frame(width: 7, height: 7)
                    VStack(alignment: .leading, spacing: 1) {
                        Text("本机服务")
                            .font(.system(size: 9.5))
                            .foregroundStyle(MacTheme.muted)
                        Text(backend.httpUp && backend.sshUp ? "正常" : "未启动")
                            .font(.system(size: 11, weight: .semibold))
                            .foregroundStyle(backend.httpUp && backend.sshUp ? MacTheme.green : MacTheme.muted)
                    }
                }

                Button {
                    Task {
                        await backend.refreshNics()
                        await backend.refreshDisks()
                    }
                } label: {
                    Label("刷新设备", systemImage: "arrow.clockwise")
                }
                .buttonStyle(MacGhostButtonStyle(height: 32))
            }
        }
    }

    private var makeCard: some View {
        MacCard {
            VStack(alignment: .leading, spacing: 14) {
                HStack(alignment: .top, spacing: 12) {
                    VStack(alignment: .leading, spacing: 4) {
                        Text("选择车机版本，点一下制作 U 盘")
                            .font(.system(size: 16, weight: .bold))
                            .foregroundStyle(MacTheme.text)
                        Text("2026.26.300.12 选 AMD 或 Atom；不确定就按车机版本选。制作前请先确认 U 盘，选错也能重做。")
                            .font(.system(size: 10.5))
                            .foregroundStyle(MacTheme.muted)
                            .fixedSize(horizontal: false, vertical: true)
                    }
                    Spacer(minLength: 8)
                    Text(backend.tunnelUp ? "已连上" : "等通道")
                        .font(.system(size: 9.5, weight: .semibold))
                        .foregroundStyle(backend.tunnelUp ? MacTheme.green : MacTheme.muted)
                        .padding(.horizontal, 9)
                        .padding(.vertical, 4)
                        .background((backend.tunnelUp ? MacTheme.green : MacTheme.muted).opacity(0.12))
                        .clipShape(Capsule())
                        .overlay(
                            Capsule().stroke((backend.tunnelUp ? MacTheme.green : MacTheme.line).opacity(0.4), lineWidth: 1)
                        )
                }

                HStack(alignment: .top, spacing: 12) {
                    modeCard(
                        title: "300.12 以下（老系统）",
                        actionTitle: "一键制作 U 盘",
                        desc: "保留 U 盘原有文件，只写末扇区。",
                        tint: MacTheme.green,
                        textColor: MacTheme.greenText,
                        busy: backend.busy
                    ) {
                        Task { await backend.createUSB() }
                    }
                    modeCard(
                        title: "300.12 AMD",
                        actionTitle: "制作 AMD 触发盘",
                        desc: "整盘写入，U 盘原有文件会被清空。",
                        tint: MacTheme.yellow,
                        textColor: MacTheme.yellowText,
                        busy: backend.lvmBusy
                    ) {
                        Task { await backend.createLVMUSB(mode: "amd") }
                    }
                    modeCard(
                        title: "300.12 Atom",
                        actionTitle: "制作 Atom 触发盘",
                        desc: "整盘写入，U 盘原有文件会被清空。",
                        tint: MacTheme.blue,
                        textColor: MacTheme.blueText,
                        busy: backend.lvmBusy
                    ) {
                        Task { await backend.createLVMUSB(mode: "atom") }
                    }
                }

                HStack(spacing: 10) {
                    Button {
                        Task { await backend.startServices() }
                    } label: {
                        Label("只连接车机", systemImage: "link")
                    }
                    .buttonStyle(MacGhostButtonStyle(height: 32, tint: MacTheme.green))
                    .disabled(backend.busy || backend.lvmBusy)
                    .opacity((backend.busy || backend.lvmBusy) ? 0.5 : 1.0)

                    if backend.busy || backend.lvmBusy {
                        ProgressView().controlSize(.small)
                    }

                    Spacer()

                    Button {
                        backend.stopServices()
                    } label: {
                        Label("停止后台", systemImage: "stop.fill")
                    }
                    .buttonStyle(MacGhostButtonStyle(height: 32, tint: MacTheme.red))
                    .disabled(!backend.servicesRunning)
                    .opacity(backend.servicesRunning ? 1.0 : 0.5)
                }

                if !backend.usbMsg.isEmpty || !backend.lvmMsg.isEmpty {
                    Text([backend.lvmMsg, backend.usbMsg].filter { !$0.isEmpty }.joined(separator: "\n"))
                        .font(.system(size: 10.5))
                        .foregroundStyle(MacTheme.muted)
                        .textSelection(.enabled)
                        .fixedSize(horizontal: false, vertical: true)
                }
            }
        }
    }

    @ViewBuilder
    private func modeCard(
        title: String,
        actionTitle: String,
        desc: String,
        tint: Color,
        textColor: Color,
        busy: Bool,
        action: @escaping () -> Void
    ) -> some View {
        VStack(alignment: .leading, spacing: 8) {
            HStack(spacing: 6) {
                Circle().fill(tint).frame(width: 6, height: 6)
                Text(title)
                    .font(.system(size: 10.5, weight: .semibold))
                    .foregroundStyle(tint)
            }
            Text(actionTitle)
                .font(.system(size: 14, weight: .bold))
                .foregroundStyle(MacTheme.text)
            Text(desc)
                .font(.system(size: 9.5))
                .foregroundStyle(MacTheme.muted)
                .fixedSize(horizontal: false, vertical: true)
            Spacer(minLength: 2)
            Button(action: action) {
                HStack {
                    Spacer()
                    Text("点这里制作 →")
                    Spacer()
                }
            }
            .buttonStyle(MacPrimaryButtonStyle(color: tint, textColor: textColor, height: 32, fullWidth: true))
            .disabled(busy)
            .opacity(busy ? 0.5 : 1.0)
        }
        .padding(13)
        .frame(maxWidth: .infinity, minHeight: 158, alignment: .topLeading)
        .background(MacTheme.panel2)
        .clipShape(RoundedRectangle(cornerRadius: 11, style: .continuous))
        .overlay(
            RoundedRectangle(cornerRadius: 11, style: .continuous)
                .stroke(tint.opacity(0.35), lineWidth: 1)
        )
    }

    private var maintenanceCard: some View {
        MacCard {
            VStack(alignment: .leading, spacing: 10) {
                HStack {
                    VStack(alignment: .leading, spacing: 2) {
                        Text("U 盘维护")
                            .font(.system(size: 13.5, weight: .bold))
                            .foregroundStyle(MacTheme.text)
                        Text("检查 U 盘，或把触发盘还原成普通 U 盘")
                            .font(.system(size: 10))
                            .foregroundStyle(MacTheme.muted)
                    }
                    Spacer()
                    Text("按需操作")
                        .font(.system(size: 9.5))
                        .foregroundStyle(MacTheme.muted)
                        .padding(.horizontal, 8)
                        .padding(.vertical, 3)
                        .background(MacTheme.panel2)
                        .clipShape(Capsule())
                        .overlay(Capsule().stroke(MacTheme.line, lineWidth: 1))
                }

                HStack(spacing: 9) {
                    Button {
                        Task { await backend.inspectDisk() }
                    } label: {
                        Label("扇区检查", systemImage: "checkmark.seal")
                    }
                    .buttonStyle(MacGhostButtonStyle(height: 30, tint: MacTheme.green))
                    .disabled(backend.selectedDisk.isEmpty)

                    Button {
                        Task { await backend.restoreDisk() }
                    } label: {
                        Label("恢复 U 盘原扇区", systemImage: "arrow.counterclockwise")
                    }
                    .buttonStyle(MacGhostButtonStyle(height: 30, tint: MacTheme.muted))
                    .disabled(backend.selectedDisk.isEmpty)

                    Button {
                        Task { await backend.inspectLVM() }
                    } label: {
                        Label("300.12 盘检查", systemImage: "externaldrive")
                    }
                    .buttonStyle(MacGhostButtonStyle(height: 30, tint: MacTheme.blue))
                    .disabled(backend.selectedDisk.isEmpty)

                    Spacer(minLength: 6)
                    Text(curDisk == nil ? "未选择 U 盘" : "目标：\(curDisk?.label ?? "")")
                        .font(.system(size: 9.5))
                        .foregroundStyle(MacTheme.dim)
                        .lineLimit(1)
                }

                if !backend.lvmMsg.isEmpty {
                    Text(backend.lvmMsg)
                        .font(.system(size: 10))
                        .foregroundStyle(MacTheme.muted)
                        .textSelection(.enabled)
                        .fixedSize(horizontal: false, vertical: true)
                }
            }
        }
    }

    private var statusCard: some View {
        MacCard {
            VStack(alignment: .leading, spacing: 10) {
                HStack(spacing: 11) {
                    ZStack {
                        Circle()
                            .fill((backend.tunnelUp ? MacTheme.green : MacTheme.muted).opacity(0.14))
                            .frame(width: 36, height: 36)
                        Image(systemName: backend.tunnelUp ? "checkmark" : "hourglass")
                            .font(.system(size: 14, weight: .bold))
                            .foregroundStyle(backend.tunnelUp ? MacTheme.green : MacTheme.muted)
                    }
                    VStack(alignment: .leading, spacing: 3) {
                        Text(backend.tunnelUp ? "一切正常，可以开始" : "等待车机连接")
                            .font(.system(size: 12.5, weight: .bold))
                            .foregroundStyle(MacTheme.text)
                        Text(backend.tunnelUp ? "车机隧道 2200 已连通" : "先制作 U 盘并插车等待通道")
                            .font(.system(size: 9.5))
                            .foregroundStyle(MacTheme.muted)
                    }
                }

                Rectangle().fill(MacTheme.line).frame(height: 1)

                statusRow("本机服务", backend.httpUp && backend.sshUp ? "正常" : "未启动", backend.httpUp && backend.sshUp)
                statusRow("HTTP 8000", backend.httpUp ? "运行中" : "未启动", backend.httpUp)
                statusRow("反向 SSH 2222", backend.sshUp ? "运行中" : "未启动", backend.sshUp)
                statusRow("车机隧道 2200", backend.tunnelUp ? "已连通" : "未连接", backend.tunnelUp)
            }
        }
    }

    private func statusRow(_ title: String, _ value: String, _ ok: Bool) -> some View {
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

    private var stepsCard: some View {
        MacCard {
            VStack(alignment: .leading, spacing: 10) {
                Text("怎么操作（3 步）")
                    .font(.system(size: 12.5, weight: .bold))
                    .foregroundStyle(MacTheme.text)

                stepRow("1", "选版本，点制作", "写盘前会再确认 U 盘，选错也能重做。")
                stepRow("2", "插车机，等 5～10 秒拔下", "只插这一块 U 盘；300.12 需 P 档、屏幕点亮。")
                stepRow("3", "顶部显示「车机在线」", "然后去 CarPlay 或设置，按提示点下一步。")

                Text("⚠️ 300.12 插车须 P 档、车辆静止、屏幕点亮并完全唤醒；拔掉记录仪 U 盘，只插这一块 U 盘。")
                    .font(.system(size: 9))
                    .foregroundStyle(MacTheme.orange)
                    .fixedSize(horizontal: false, vertical: true)
            }
        }
    }

    private func stepRow(_ num: String, _ title: String, _ desc: String) -> some View {
        HStack(alignment: .top, spacing: 9) {
            Text(num)
                .font(.system(size: 9.5, weight: .bold, design: .monospaced))
                .foregroundStyle(MacTheme.green)
                .frame(width: 20, height: 20)
                .background(MacTheme.green.opacity(0.13))
                .clipShape(Circle())
            VStack(alignment: .leading, spacing: 2) {
                Text(title)
                    .font(.system(size: 11, weight: .semibold))
                    .foregroundStyle(MacTheme.text)
                Text(desc)
                    .font(.system(size: 9.5))
                    .foregroundStyle(MacTheme.muted)
                    .fixedSize(horizontal: false, vertical: true)
            }
        }
    }

    private var logCard: some View {
        MacCard(padding: 14) {
            VStack(alignment: .leading, spacing: 6) {
                HStack {
                    Text("本机日志")
                        .font(.system(size: 11, weight: .semibold))
                        .foregroundStyle(MacTheme.muted)
                    Spacer()
                    Button("刷新") {
                        backend.refreshLogs()
                    }
                    .buttonStyle(.plain)
                    .font(.system(size: 10, weight: .semibold))
                    .foregroundStyle(MacTheme.green)
                }
                ScrollView {
                    Text(backend.logs)
                        .font(.system(size: 9.5, design: .monospaced))
                        .foregroundStyle(MacTheme.muted)
                        .frame(maxWidth: .infinity, alignment: .leading)
                        .textSelection(.enabled)
                }
                .frame(maxHeight: 96)
            }
        }
    }
}

// MARK: - 02 改车机设置（配置开关 + 车机补丁）

struct MacSettingsPage: View {
    @ObservedObject var backend: Backend
    @State private var tab = 0

    var body: some View {
        VStack(spacing: 0) {
            HStack(spacing: 8) {
                tabButton("配置开关", 0)
                tabButton("车机补丁", 1)
                Spacer()
            }
            .padding(.horizontal, 24)
            .padding(.bottom, 8)

            if tab == 0 {
                ConfigView(backend: backend)
            } else {
                MCUView(backend: backend)
            }
        }
    }

    private func tabButton(_ title: String, _ idx: Int) -> some View {
        Button {
            tab = idx
        } label: {
            Text(title)
                .font(.system(size: 11, weight: .semibold))
                .foregroundStyle(tab == idx ? MacTheme.green : MacTheme.muted)
                .padding(.horizontal, 12)
                .padding(.vertical, 6)
                .background(tab == idx ? MacTheme.green.opacity(0.14) : MacTheme.panel2)
                .clipShape(Capsule())
                .overlay(
                    Capsule().stroke(tab == idx ? MacTheme.green.opacity(0.42) : MacTheme.line, lineWidth: 1)
                )
        }
        .buttonStyle(.plain)
    }
}
