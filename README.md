<div align="center">

<img src="docs/images/logo.png" width="128" alt="RootSSHCarPlay 车机一键 Root · SSH 隧道 · CarPlay 一键部署工具 Logo">

# RootSSHCarPlay

**RootSSHCarPlay — 车机一键 Root · SSH 隧道 · CarPlay 一键部署工具**

面向 Windows 10 / 11 与 macOS 13+ 的车机工具：用 U 盘一键制作车机触发盘，自动建立 SSH 隧道，一键安装或更新无线 CarPlay；同时支持屏蔽 OTA 更新、查看车机 CPU / 内存 / 磁盘状态与一键优化加速。macOS 版为 Apple 芯片 / Intel 通用安装包。

把 Root、SSH 通道和 CarPlay 安装合成一条流程：**做一次 U 盘 → 插拔一下 → 点一个按钮**。

<img src="https://img.shields.io/badge/Windows-10%20%2F%2011-0078D6?style=for-the-badge&logo=windows&logoColor=white" alt="Windows 10/11">
<img src="https://img.shields.io/badge/macOS-13%2B-000000?style=for-the-badge&logo=apple&logoColor=white" alt="macOS 13+">
<img src="https://img.shields.io/badge/%E4%B8%80%E9%94%AE-Root-2563EB?style=for-the-badge" alt="一键 Root">
<img src="https://img.shields.io/badge/SSH-%E9%9A%A7%E9%81%93-0EA5E9?style=for-the-badge" alt="SSH 隧道">
<img src="https://img.shields.io/badge/CarPlay-%E4%B8%80%E9%94%AE%E9%83%A8%E7%BD%B2-22C55E?style=for-the-badge" alt="CarPlay 一键部署">
<img src="https://img.shields.io/badge/%E5%8D%B3%E5%BC%80%E5%8D%B3%E7%94%A8-%E4%B8%80%E9%94%AE%E9%83%A8%E7%BD%B2-8B5CF6?style=for-the-badge" alt="即开即用 一键部署">
<img src="https://img.shields.io/github/v/release/ldchenzee/RootSSHCarPlay?style=for-the-badge&logo=github&label=%E6%9C%80%E6%96%B0%E7%89%88%E6%9C%AC&color=0F172A" alt="最新版本">

<br>

<a href="https://github.com/ldchenzee/RootSSHCarPlay/releases/latest/download/RootSSHCarPlay.exe"><b>⬇️ 下载 Windows 版 RootSSHCarPlay.exe</b></a>
&nbsp;｜&nbsp;
<a href="https://github.com/ldchenzee/RootSSHCarPlay/releases/latest/download/RootSSHCarPlay-macOS.dmg"><b>⬇️ 下载 macOS 版 RootSSHCarPlay-macOS.dmg</b></a>
&nbsp;｜&nbsp;
<a href="https://ldchenzee.github.io/RootSSHCarPlay/"><b>🌐 项目官网</b></a>
&nbsp;｜&nbsp;
<a href="#-下载程序"><b>📖 使用教程</b></a>
&nbsp;｜&nbsp;
<a href="https://github.com/ldchenzee/RootSSHCarPlay/stargazers"><b>⭐ 点个 Star</b></a>
&nbsp;｜&nbsp;
<a href="https://github.com/ldchenzee/RootSSHCarPlay/discussions"><b>💬 交流反馈</b></a>

</div>

> [!IMPORTANT]
> **系统支持**：**U 盘一键制作支持 300.12 以下所有系统**；**300.12 系统** 按车机硬件选择黄色 **「300.12 AMD」** 或蓝色 **「300.12 Atom」** 按钮制作触发盘（AMD 实车验证为 **2026.26.300.12 / INFOZ x86_64**；Atom 适用于 **2026.26.300.12 / Intel Atom MCU2 / goldmont**，两种镜像不能互换）。U 盘实际容量至少 128 MiB（建议 8GB 普通 U 盘），插车须 **P 档、车辆静止、车机屏幕点亮并完全唤醒、只插这一块 U 盘**，插入后等 **5～10 秒**再拔（工具检测到 SSH 已连通可提前拔）。**300.12 以下系统** 同样插入后等 **5～10 秒**再拔。制作后 Windows 若提示“需要格式化”、macOS 若提示“无法读取此磁盘”或要求初始化，请点**取消 / 忽略**，不要格式化、不要运行磁盘检查（chkdsk），直接插车即可。CarPlay 一键部署如遇个别系统版本蓝牙 / Wi-Fi 异常，可切到 **AI 工作模式** 调试。

**快速导航：** [界面预览](#-界面预览) · [功能亮点](#-功能亮点) · [下载程序](#-下载程序) · [开始前准备](#-开始前准备) · [四步教程](#-第一步打开程序) · [车机设置页](#️-车机上的-carplay-设置页) · [常见问题](#️-常见问题速查root--ssh--carplay) · [免责声明](#️-免责声明)

---

## ✨ 功能亮点

- **U 盘一键制作（300.12 以下 / AMD / Atom）**：**300.12 以下所有系统** 使用绿色按钮，只写 U 盘末扇区；**300.12 AMD** 使用黄色按钮、**300.12 Atom** 使用蓝色按钮，都会读取当前选中的电脑网卡 IP 自动生成 128 MiB 触发镜像并整盘写入、逐字节回读校验；三个按钮并排显示，Windows 和 macOS 都支持。
- **一键 Root 与 SSH 隧道**：Windows / macOS 图形界面操作，自动建立车机 SSH 连接，不需要手动敲命令。
- **macOS 通用版**：Apple 芯片（M1 / M2 / M3 / M4）和 Intel 芯片都能运行；包含 300.12 以下 / AMD / Atom 三按钮 U 盘制作（自动读取本机 IP、整盘写入并逐字节回读校验）、SSH 通道、CarPlay 一键部署、车机配置开关、文件管理、AI 帮改和车机补丁；首次启动自动生成本机独立 SSH 密钥，不内置任何私钥。
- **CarPlay 一键安装 / 更新**：内置最新安装包，自动上传、校验、备份旧版本并启动，支持无线 CarPlay。
- **车机 CarPlay 设置**：蓝牙适配器自动 / 前排 / 后排选择、Wi-Fi 热点状态、已配对手机管理、一键修复连接。
- **车机配置开关（跨版本兼容）**：自动读取车机 `ldvs` 全量配置（常见 6410 项，可改 295 个开关 + 40 个文本 / 数值），兼容新版 CSV（`键,值`）和旧版 `键=值` 输出；首次读取自动保存初值，写入后回读校验，未知项归到“其他 / 车机新增”只读显示。
- **高级功能**：导航音量、行车观看剧场、行车个性喇叭、座椅调节、屏蔽 OTA 更新、热点共享 SIM 流量、上车自动恢复窗口、恢复全屏延时、QtCar 防重启补丁、维修模式。
- **车机状态与优化加速**：实时查看 CPU、内存、磁盘使用率和温度，一键清理无用进程、临时日志和缓存。

---

## 📸 界面预览

装好之后，在车机屏幕上打开 **CarPlay 设置**，就能看到下面这些界面：顶部是车机状态与优化加速，中间是无线连接和一键修复，下面是已配对设备和 10 项高级功能。

<p align="center">
  <img src="docs/images/carplay-settings-latest.png" width="520" alt="车机 CarPlay 设置页：车机状态、优化加速、无线连接、一键修复、已配对设备与高级功能">
</p>

**Windows 程序界面**

| 主界面 · U 盘 / SSH 通道 | CarPlay 一键部署 |
| :---: | :---: |
| <img src="docs/images/exe-main.png?v=20261231b" width="420" alt="RootSSHCarPlay EXE 主界面：U 盘 / SSH 通道、300.12 以下系统、300.12 AMD 与 300.12 Atom 三个制作按钮"> | <img src="docs/images/exe-carplay.png?v=20261231a" width="420" alt="RootSSHCarPlay EXE CarPlay 一键部署页面"> |
| **车机配置开关** | **文件管理** |
| <img src="docs/images/exe-config.png" width="420" alt="RootSSHCarPlay EXE 车机配置开关页面"> | <img src="docs/images/exe-files.png" width="420" alt="RootSSHCarPlay EXE 文件管理页面"> |

> **macOS 版说明**：功能与 Windows 版一致（300.12 以下 / AMD / Atom 三按钮 U 盘制作、SSH 通道、CarPlay 一键部署、车机配置开关、文件管理、AI 帮改、车机补丁），界面为 macOS 原生风格；CarPlay 一键部署入口在 **② CarPlay 部署**（Windows 在 ⑥）。

---

## ⚡ 30 秒看懂流程

| 步骤 | 你要做什么 | 看到什么算成功 |
| :---: | --- | --- |
| **1️⃣ 做 U 盘** | 插上 U 盘：**300.12 以下所有系统** 点绿色「300.12 以下系统」；**300.12 AMD** 点黄色「300.12 AMD」；**300.12 Atom** 点蓝色「300.12 Atom」（AMD / Atom 整盘写 128 MiB） | 弹窗提示 **U 盘制作完成并校验通过** |
| **2️⃣ 连车机** | **300.12 以下所有系统** 插 U 盘等 5～10 秒拔掉；**300.12 AMD / Atom** 须 P 档、车辆静止、屏幕点亮并完全唤醒、只插这一块 U 盘，插 5～10 秒再拔 | 电脑顶部显示 **车机隧道 2200：已连通** |
| **3️⃣ 装 CarPlay** | 进入 **CarPlay 部署**（Windows 在 ⑥，macOS 在 ②），点 **一键安装 / 更新 CarPlay** | 弹窗提示 **部署完成** |
| **4️⃣ 正常使用** | 在车机打开 CarPlay，iPhone 开蓝牙和 Wi-Fi | 显示 CarPlay 画面，连接正常 |

---

## 📥 下载程序

1. 打开本仓库的 **[Releases](https://github.com/ldchenzee/RootSSHCarPlay/releases/latest)** 页面。

**Windows 版**

1. 在 Releases 附件中下载 **[RootSSHCarPlay.exe](https://github.com/ldchenzee/RootSSHCarPlay/releases/latest/download/RootSSHCarPlay.exe)**。
2. 把 EXE 放到一个单独的文件夹里，右键 **以管理员身份运行**。
3. 第一次启动会自动生成这台电脑自己的 SSH 密钥；连上车机后，配置项会实时读取。

> [!NOTE]
> 当前版本 **v1.0.0**（34,883,104 字节，约 35 MB）· SHA-256：`28C9BAAF42E3144B3F534DB71EAA963CA83733DD99FCEBF58E3FCC36E8856238`
> 下载后可以用命令 `certutil -hashfile RootSSHCarPlay.exe SHA256` 核对文件是否一致。

**macOS 版（Apple 芯片 / Intel 通用）**

1. 在 Releases 附件中下载 **[RootSSHCarPlay-macOS.dmg](https://github.com/ldchenzee/RootSSHCarPlay/releases/latest/download/RootSSHCarPlay-macOS.dmg)**（系统要求 macOS 13.0 或更高版本）。
2. 打开 DMG，把 `RootSSHCarPlay.app` 拖到「应用程序」。
3. 第一次打开如果提示“无法验证开发者”，请右键 `RootSSHCarPlay.app` → **打开**，或到「系统设置 → 隐私与安全性」点 **仍要打开**。
4. 第一次启动同样会自动生成这台电脑自己的 SSH 密钥；不内置任何私钥和车辆配置。写 U 盘时会请求管理员密码，属正常提权。

---

## 🧰 开始前准备

准备齐下面几样，再开始操作：

- [ ] **Windows 或 macOS 电脑（二选一即可）**：
  - **Windows**：Windows 10 / 11 64 位，有可用 USB 口。首次启动如弹出 Windows 防火墙提示，请点 **允许访问**（专用 / 公用网络都勾上）；程序也会尝试自动放行 **HTTP 8000** 和 **反向 SSH 2222**，这两个端口被拦会一直连不上车机。
  - **macOS**：macOS 13 或更高版本，Apple 芯片 / Intel 均可运行；首次打开如提示无法验证开发者，右键 App → 打开；写 U 盘时需要输入系统管理员密码，如系统询问「完全磁盘访问」，按引导给 `RootSSHCarPlay.app` 授权。
- [ ] **一个专用普通 U 盘**：容量 300MB 以上，里面不要放重要资料；制作前先备份。制作过程中不要拔盘，等提示“完成并校验通过”再拔出。
- [ ] **杀毒软件处理**：建议先把程序整个文件夹加入信任区，或暂时退出 360、电脑管家、火绒等，避免 SSH 通道被拦截；同时确认入站 **TCP 2222 / TCP 8000** 没被拦截。
- [ ] **同一网络**：电脑和车机要连在**同一个 Wi-Fi 或热点**，能互相访问；路由器不要开启“客户端隔离”；电脑换了网络或 IP 变了，要重新制作一次 U 盘。
- [ ] **简单存放路径**：Windows 建议把 EXE 放到单独的文件夹（例如 `D:\RootSSHCarPlay`），macOS 建议把 App 拖到「应用程序」，不要和杂七杂八的文件混在一起。
- [ ] **iPhone**：打开蓝牙和 Wi-Fi，靠近车机。
- [ ] **管理员权限**：Windows 启动程序时要右键选择“以管理员身份运行”；macOS 写 U 盘时按系统提示输入管理员密码即可（打开 App 不需要右键）。
- [ ] **系统版本**：**U 盘制作支持 300.12 以下所有系统**；**300.12 系统** 请按车机硬件点黄色「300.12 AMD」或蓝色「300.12 Atom」，并先看下面的 **300.12 系统专用说明**。CarPlay 一键部署如遇个别版本蓝牙 / Wi-Fi 异常，可切到 AI 工作模式调试。

> [!WARNING]
> **300.12 以下所有系统** 一般只改 U 盘末尾的一个扇区，不会动里面的文件；**300.12 系统** 会整盘覆盖为 128 MiB，U 盘原有文件会全部清空。制作前请先备份，建议使用专用 8GB 普通 U 盘（512 字节扇区、实际容量必须 ≥ 128 MiB）。

---

## 🚀 第一步：打开程序

1. **Windows**：找到 `RootSSHCarPlay.exe`，**右键 → 以管理员身份运行**。
   **macOS**：打开 `RootSSHCarPlay-macOS.dmg`，把 `RootSSHCarPlay.app` 拖到「应用程序」并打开；首次若提示无法验证开发者，右键 App → **打开**。
2. Windows 第一次启动会自动准备运行环境，等 **3～8 秒**进入主界面；macOS 直接进入主界面。
3. 能看到 `① U 盘 / SSH 通道` 以及 `CarPlay 部署`、`车机配置开关` 等页面就正常（Windows 的 CarPlay 入口在 ⑥，macOS 在 ②）。
4. 程序打开就能直接用。

> [!TIP]
> Windows 如果双击没反应，或者被杀毒软件拦了：先把整个程序文件夹加入信任区/白名单，再右键“以管理员身份运行”。
> macOS 第一次打开若提示“无法验证开发者”：右键 `RootSSHCarPlay.app` → **打开**；写 U 盘时输入系统管理员密码即可。

---

## 🔌 第二步：做 U 盘并连上车机

这是最关键的一步，照着下面顺序做：

1. 点顶部导航 **① U 盘 / SSH 通道**。
2. 插上 U 盘；如果没显示，点一下 **刷新 U 盘**。
   - 只有一块 U 盘时会自动选中；
   - 插了多块 U 盘时，先核对盘符/卷名和容量，别选错（Windows 看盘符，macOS 看磁盘名称和容量）。
3. 确认电脑已经连接车机用的同一个 Wi-Fi/热点。
4. 按车机系统点对应大按钮：
   - **300.12 以下所有系统**：点左侧绿色 **「300.12 以下所有系统」**；
   - **300.12 系统**：按车机硬件点黄色 **「300.12 AMD」** 或蓝色 **「300.12 Atom」**（整盘写入 128 MiB；实际容量必须 ≥ 128 MiB，建议 8GB 普通 U 盘）。
5. 弹出确认框时：
   - 核对盘符/容量是不是你的 U 盘；
   - **300.12 系统** 会整盘清空，确认里面没有重要资料后再点“是”；确认框里也会列出 P 档、只插一块 U 盘、等 5～10 秒等要求；
   - **300.12 以下所有系统** 只写入末尾扇区、保留原文件，确认即可。
6. 等几秒，看到弹窗 **“U 盘制作完成并校验通过！”**，说明 U 盘做好了。
   - 如果 Windows 随后弹出“需要格式化”，点 **取消**，不要格式化，也不要运行磁盘检查（chkdsk）；macOS 若提示“无法读取此磁盘”或要求初始化，点 **忽略 / 取消**。这是触发盘，系统不认识属正常现象。需要恢复普通 U 盘时，Windows 用「磁盘管理」、macOS 用「磁盘工具」重新分区格式化。
7. 按系统插车：
   - **300.12 以下所有系统**：插到车机 USB 口，心里数 **5～10 秒**，然后把 U 盘拔掉（看到电脑显示已连通可提前拔）；不要一直插着不拔；
   - **300.12 系统**：先确认 **P 档、车辆静止、车机屏幕点亮并完全唤醒**；车机上**只插这一块 U 盘**——拔掉行车记录仪 U 盘，最好摘掉 USB Hub，直插车机 USB 口；插入后等 **5～10 秒**再拔掉。
8. 看电脑程序顶部状态，变成 **“车机隧道 2200：已连通”**（在线状态变绿）就成功了。
   - 这是车机主动拨回电脑的**反向隧道**，程序连的是本机 `127.0.0.1:2200`，不是车机 IP；不要手动去连车机 2222 端口；
   - 需要执行命令或看文件时，再点 **进入 Root SSH**；
   - **只装 CarPlay 不需要点它**，直接做第三步。

> [!TIP]
> **记住两个规矩：**
> 1. 车机重启后，车机里的 SSH 通道服务会消失、不会自己回来；把**同一个 U 盘**再插一次：**300.12 以下所有系统** 插到车机 **5～10 秒**再拔；**300.12 系统** 仍按 P 档、车辆静止、屏幕点亮并完全唤醒、只插这一块 U 盘，插 **5～10 秒**再拔，CarPlay、蓝牙、热点会自动恢复。
> 2. 电脑换了 Wi-Fi / 热点，或者电脑 IP 变了，要回到 **① U 盘 / SSH 通道** 页，插着 U 盘重新点一次对应系统的制作按钮。
> 3. 一直连不上先查防火墙：Windows 安全中心确认允许本程序访问网络，入站 **TCP 2222（反向 SSH）** 和 **TCP 8000（本机 HTTP）** 没被拦截；macOS 到「系统设置 → 网络 → 防火墙」确认没有拦截 `RootSSHCarPlay`；杀毒软件也要把程序加入信任区。

### 🟡 300.12 系统专用说明（AMD / Atom 双模式）

本工具在 300.12 上写入的是 **整盘 128 MiB 触发盘**，按车机硬件分两种：

- **300.12 AMD（黄色按钮）**：AMD / INFOZ x86_64，使用 `B_66030` LVM 加载器 + 本机 SSH root 代理（替代整理版里的 `plaidbox_stage2.sh`），不需要再写第二张 PlaidBox 安装盘。
- **300.12 Atom（蓝色按钮）**：Intel Atom MCU2 / goldmont，使用 Atom 专用基础镜像 + Atom 专用 root 代理；代理使用严格主机指纹校验（`StrictHostKeyChecking=yes`），端口 2222 / 隧道 2200。

两种镜像的基础加载器、LVM 元数据和校验值不同，**不能互换**。本工具会读取当前选中的电脑网卡 IP 自动生成对应镜像；换电脑或换 Wi-Fi 后要重新制作 U 盘。

操作前确认：

- **适用环境**：AMD 实车验证为 **2026.26.300.12 / INFOZ x86_64**；Atom 对应 **2026.26.300.12 / Intel Atom MCU2 / goldmont**。不确定车机是哪一种时，按实车硬件选对应按钮，选错不会触发，换按钮重做即可。
- **U 盘要求**：**512 字节扇区、实际容量 ≥ 128 MiB（134,217,728 字节）**；建议用 **8GB 普通 U 盘**。标称 128MB 但实际不足 134,217,728 字节的盘装不下。
- **会被整盘覆盖**：U 盘原有数据全部清空，先备份。Windows / macOS 都会自己整盘写入并逐字节回读校验，不需要再用 Rufus / balenaEtcher 二次写盘。制作后 Windows 若提示“需要格式化”、macOS 若提示“无法读取此磁盘”或要求初始化，点 **取消 / 忽略**，**不要格式化，也不要运行 chkdsk**，直接插车。
- **车机条件**：**P 档、车辆静止、车机屏幕点亮并完全唤醒**；插盘时车机上**只保留这一块 USB 存储**——拔掉行车记录仪 U 盘，最好摘掉 USB Hub，直插车机 USB 口。
- **插拔时间**：插入后等 **5～10 秒**再拔掉；如果程序提前检测到 SSH 已连通，可以提前拔。若一直没连通，按下面故障排查重试。

制作与检查：

1. 插上 U 盘，核对盘符/容量；Windows / macOS 主界面在 2b 区按车机硬件点黄色 **「300.12 AMD」** 或蓝色 **「300.12 Atom」**（绿色按钮只用于 300.12 以下系统）。
2. 确认后会生成 128 MiB 对应模式镜像并整盘写入，等待 **128 MiB 逐字节回读校验通过**；Windows 弹窗/日志或 macOS 页面提示对应模式制作成功。
3. 插到车机，按上面的条件等 5～10 秒再拔；电脑顶部出现 **“车机隧道 2200：已连通”** 即成功。
4. 需要复查 U 盘时，点 **「300.12 AMD/Atom 盘检查」**（macOS 为「300.12 盘检查」）：会识别 AMD 或 Atom 加载器、root 代理、写入的 IP 和端口；AMD 盘还支持检查官方 `B_66030_v3` marker（`MARKER-7f3a9` / `uid=0(root)`）以及 PlaidBox 第二阶段安装日志（LBA 262144）和退出码（LBA 262272）。
5. 没连通时：确认完全唤醒、只插一块 USB 存储、记录仪已拔、P 档；确认 AMD / Atom 没有选错；换 USB 口或重新插一次。若仍失败，说明环境与所选基础镜像不匹配，换另一个对应按钮或按实车版本确认。

---

## 📲 第三步：一键安装 / 更新 CarPlay

1. 确认顶部仍然显示 **“车机隧道 2200：已连通”**。
2. 点顶部导航的 **CarPlay 部署**（Windows 在 **⑥ CarPlay部署**，macOS 在 **② CarPlay 部署**）。
3. 点绿色大按钮 **一键安装 / 更新 CarPlay**。
4. 等 **20～60 秒**，不要关闭程序；页面会依次显示上传、校验、安装、启动进度。
5. 弹出 **“部署完成”**（提示 CarPlay 安装完成，已自动启动）就成功了。
   - 如果弹出 **“部分完成”**：等 30 秒后点 **检查运行状态**；如果还是不正常，再点一次 **一键安装 / 更新 CarPlay**。
   - 如果弹出 **“安装未完成”**：看弹窗里的提示，安装文件一般已经写入车机，可以点 **检查运行状态** 确认，或再点一次 **一键安装 / 更新 CarPlay** 重试。

程序会自动完成这些事：上传安装包 → 校验环境并备份旧版本 → 安装到车机 → 清理临时文件 → 启动蓝牙、热点、CarPlay 等整条链路。

> [!NOTE]
> 以后要更新 CarPlay，还是点同一个按钮 **一键安装 / 更新 CarPlay**；更新时会保留当前配对状态。

---

## 📱 第四步：在车机上使用 CarPlay

1. 在车机屏幕上打开 **CarPlay**。
2. 确认 iPhone 的 **蓝牙**和 **Wi-Fi** 都已经打开。
3. 按车机或 iPhone 屏幕提示确认配对/允许连接。
4. 看到 CarPlay 画面后，就可以正常使用了。

之后每次车机重启，只需要把**同一个 U 盘**再插一次：**300.12 以下所有系统** 插到车机 **5～10 秒再拔掉**；**300.12 系统** 按 P 档、车辆静止、屏幕点亮并完全唤醒、只插这一块 U 盘，插 **5～10 秒**再拔掉，CarPlay、蓝牙、热点会自动启动。

---

## 🖥️ 车机上的 CarPlay 设置页

装好之后，在车机上打开 **CarPlay 设置**。为了少翻页，下面按区域说明每个设置怎么用：

### 📶 无线连接

| 项目 | 怎么用 |
| --- | --- |
| **CarPlay 蓝牙** | 右侧是 **自动 / 前排 / 后排** 三档。不知道选哪个就保持 **自动**；自动会跟随当前可用适配器，前排/后排用于手动指定蓝牙芯片。 |
| **Wi-Fi 热点** | 为无线 CarPlay 提供网络；正常时右侧显示热点接口和地址，保持开关开启即可。 |
| **右上角状态** | 显示绿色 **连接正常** 就说明当前正常。 |

### ⚡ 一键修复连接

- 连接异常时，直接点 **一键修复**。
- 它会自动检测并修复：**蓝牙配对、蓝牙信任、热点接口异常**，然后重新连接 iPhone。
- **之前遇到的蓝牙信任问题已经包含在这个一键修复里**，不需要再单独找脚本或手动执行。
- 修复时让 iPhone 靠近车机，并保持蓝牙和 Wi-Fi 打开；等几秒看是否恢复 **已连接**。

### 📱 已配对的设备

- 这里会显示当前 iPhone 的连接状态。
- 支持 **连接 / 取消配对 / 配对新的手机**。
- 取消配对前，请先在 iPhone 上结束 CarPlay 投屏，避免状态卡住。

> [!TIP]
> **CarPlay 连不上 / 反复断 / 热点异常时，处理顺序：**
> 1. 先点车机上的 **一键修复**；
> 2. 等几秒看是否恢复“已连接”；
> 3. 还不行，再点 **取消配对**，然后点 **配对新的手机** 按提示重新配对。

### 🧩 高级功能

| 功能 | 作用 | 说明 |
| --- | --- | --- |
| 🔊 **导航音量** | 调整导航播报音量 | 用 `-` / `+` 调节 |
| 📺 **行车观看剧场** | 行驶中允许视频播放 | 按需开启 |
| 📢 **行车个性喇叭** | 行驶中允许外放个性喇叭 | 按需开启 |
| 💺 **座椅调节功能** | 控制座椅调节开关 | 按需开启 |
| 🚫 **屏蔽 OTA 更新** | 关闭系统 OTA 更新 | 按需开启 |
| 📡 **热点共享 SIM 流量** | 连接热点的设备通过车机流量上网 | 会消耗车机流量，按需开启 |
| 🪟 **上车自动恢复窗口** | 上车后自动恢复上次 CarPlay 画面 | 建议保持开启 |
| ⏱️ **恢复全屏延时** | 调整恢复全屏的等待时间 | 默认 5 秒，用 `-` / `+` 调节 |
| 🔄 **QtCar 防重启补丁** | 模块上电不再重启，可手动重启刷新配置 | 默认开启；点「重启 QtCar」会同步重启 QtCar、QtCarVehicle、QtCarServer 三个进程并自动校验生效 |
| 🛠️ **维修模式** | 进入车机维修模式界面 | 需要时再进入 |

---

## 🛠️ 常见问题速查（Root / SSH / CarPlay）

| 遇到什么情况 | 原因 | 怎么处理 |
| --- | --- | --- |
| 我的系统版本能不能直接一键部署 | 制作 U 盘支持 **300.12 以下所有系统**；**300.12 系统** 按 AMD / Atom 走 128 MiB 整盘触发盘方案（AMD 实车验证 2026.26.300.12 / INFOZ x86_64；Atom 对应 Intel Atom MCU2 / goldmont） | **300.12 以下所有系统** 点绿色按钮；**300.12 系统** 按硬件点黄色「300.12 AMD」或蓝色「300.12 Atom」，并按 300.12 专用说明在 P 档、屏幕唤醒、只插一块 U 盘，插 5～10 秒再拔；CarPlay 一键部署如遇个别版本异常，可用 **AI 工作模式** 调试蓝牙及 Wi-Fi 热点 |
| 车机配置开关不同系统版本通用吗？ | 读写接口都是车机自带的 `ldvs` / `sdv`；版本差异主要在输出格式和配置项多少 | 新版 CSV（`键,值`）和旧版 `键=值` 两种输出都兼容，值里带逗号也不会拆错；内置 6410 项候选表（含常见 320 项），车机新增项自动归到“其他/车机新增”只读，表里有但车机没有的显示“车机无此项”；首次读取自动保存初值并可一键还原；布尔回读兼容 `true/1/on` 与 `false/0/off`；锁定项只读 |
| 制作 U 盘后 Windows 提示“需要格式化” / macOS 提示“无法读取”怎么办？ | 触发盘不是普通文件系统，系统不认识是正常现象 | 点 **取消 / 忽略**，不要格式化、不要运行磁盘检查（chkdsk），直接插车；需要恢复成普通 U 盘时，Windows 到「磁盘管理」、macOS 到「磁盘工具」重新分区格式化 |
| 车机怎么用 U 盘一键 Root 并连接 SSH？ | 需要先制作触发 U 盘并保证电脑和车机在同一网络 | 按上方“做 U 盘 → 连车机”两步操作，顶部显示“车机隧道 2200：已连通”就成功了 |
| 无线 CarPlay 怎么安装或更新？ | 需要先连上车机 SSH 通道 | 进入 **CarPlay 部署**（Windows 在 ⑥，macOS 在 ②），点 **一键安装 / 更新 CarPlay**，等待提示“部署完成” |
| 怎么屏蔽车机 OTA 更新？ | 在车机端 CarPlay 设置里控制 | 打开车机 **CarPlay 设置 → 高级功能 → 屏蔽 OTA 更新**，按需开启 |
| 车机 CPU 温度、内存和磁盘占用在哪看？ | 在车机端 CarPlay 设置里查看 | 打开 **CarPlay 设置**，顶部“车机状态”会实时显示 CPU / 内存 / 磁盘使用率和温度；需要清理时点 **立即优化** |
| 程序打不开、双击没反应，或报病毒/被隔离 | Windows 杀毒软件拦截了 SSH 通道或后台服务；macOS 首次打开被系统拦截（未公证应用） | **Windows**：把整个程序文件夹加入信任区，或暂时退出杀毒软件，再右键 **以管理员身份运行**；**macOS**：右键 `RootSSHCarPlay.app` → **打开**，或到「系统设置 → 隐私与安全性」点 **仍要打开** |
| 提示“需要管理员权限” | Windows 没有用管理员身份启动；macOS 写 U 盘时未通过管理员验证 | **Windows**：关闭程序，右键 EXE → **以管理员身份运行**；**macOS**：重新点制作，按系统弹窗输入开机密码（管理员密码） |
| 提示 U 盘扇区不支持 / 让换一块 U 盘 | 这块 U 盘的扇区规格不支持 | 换一块普通 U 盘（不要用加密盘、移动硬盘或特殊格式盘） |
| 制作 U 盘时提示要清空整盘 | U 盘末尾没有预留空间 | 确认里面没有重要资料后再确认；最好用专门的闲置 U 盘 |
| 顶部一直不显示“车机隧道 2200：已连通” | 电脑和车机不在同一网络；U 盘没插好；电脑 IP 变了；防火墙拦了入站 2222 / 8000；车机重启后没重新插 U 盘；300.12 插盘条件/等待时间不对 | ① 让电脑连车机同一个 Wi-Fi/热点，路由器关闭客户端隔离；② **300.12 以下** 插到车机 5～10 秒再拔（已连通可提前）；**300.12** 确认 P 档、车辆静止、屏幕点亮并完全唤醒、拔掉记录仪盘/Hub、只插这一块 U 盘，等 5～10 秒再拔；③ 车机重启后必须重新插拔同一 U 盘；④ 换过网络就回第二步重新点对应系统的制作按钮；⑤ 检查 Windows 防火墙 / 杀毒、macOS 防火墙是否放行入站 TCP 2222 和 8000；⑥ 用「300.12 盘检查」查看 marker/日志 |
| 点安装时提示“还没连上车机” | SSH 通道还没连通 | 回到 **① U 盘 / SSH 通道**，按第二步重新插拔 U 盘，等显示 **已连通** 再安装 |
| 安装弹出“部分完成” | CarPlay 核心已启动，但蓝牙或热点还在恢复 | 等 30 秒，点 **检查运行状态**；还不正常就再点一次 **一键安装 / 更新 CarPlay** |
| 安装弹出“安装未完成” | 安装过程中某一步失败 | 看弹窗具体提示；可点 **检查运行状态** 确认，或再点 **一键安装 / 更新 CarPlay** 重试 |
| 车机上 CarPlay 连不上或总断 | 蓝牙配对/蓝牙信任/热点状态异常 | 在车机 CarPlay 设置里点 **⚡ 一键修复**；保持 iPhone 蓝牙和 Wi-Fi 开启；还不行就取消配对后重新配对 |
| 300.12 插盘后多久拔？要读什么判断有没有触发？ | 本工具 300.12 触发盘插入后等 5～10 秒即可；root 成功会在 marker 位置写入 `MARKER-7f3a9` / `uid=0(root)` | 插盘后等 **5～10 秒**再拔（工具检测到 SSH 可提前）；用「300.12 盘检查」看 SSH 加载器/代理或 marker 状态；读到全 0 或没连通就先检查 P 档、屏幕唤醒、是否只插一块 U 盘 |
| 车机重启后 CarPlay 没出现 | 车机重启后，车机里的 SSH 通道服务会消失，不会自己连回来 | **300.12 以下** 把同一个 U 盘插到车机 **5～10 秒**再拔掉；**300.12** 按 P 档、车辆静止、屏幕点亮并完全唤醒、只插一块 U 盘，插 **5～10 秒**再拔；如果电脑换过网络，重新制作一次 U 盘 |
| 换了一台电脑或换了 Wi-Fi 就连不上 | 电脑 IP 变了，U 盘里的触发地址还是旧的 | 打开 **① U 盘 / SSH 通道**，插着 U 盘重新点对应系统的制作按钮 |

---

## 📂 车机里的文件放在哪（了解即可，不用手动改）

> 下面用 `~` 表示车机用户主目录。

| 作用 | 位置 |
| --- | --- |
| 安装包临时上传 | `~/carplay_install_payload.tar.gz`（装完自动删除） |
| 临时解压目录 | `~/carplay_install_tmp`（装完自动删除） |
| 旧版本备份 | `~/carplay_backup_时间` |
| CarPlay 主程序 | `~/allplay/pkg/bin/` |
| CarPlay 启动脚本 | `~/carplay_boot.sh` |
| 蓝牙恢复 / 看门狗脚本 | `~/bt_recover.sh`、`~/bt_watchdog.sh` |
| U 盘插拔触发脚本 | `~/fixip.sh` |
| 假云端配置 | `~/fakecloud/` |
| 已配对手机状态 | `~/allplay/phone-state`（更新时保留） |
| 运行时执行副本 | `/tmp/carplay-boot`、`/tmp/allplay-*` 等（主目录不可直接执行，启动时复制到 `/tmp` 运行） |

---

## 📦 这个公开仓库里有什么

```text
RootSSHCarPlay/
├─ README.md                        # 本教程
├─ docs/                            # 项目官网（GitHub Pages）
│  ├─ index.html                    # 中文项目主页
│  ├─ robots.txt / sitemap.xml      # SEO 收录
│  ├─ assets/social-preview.png     # 分享封面
│  └─ images/
│     ├─ logo.png                   # 项目 LOGO
│     ├─ carplay-settings-latest.png # 最新 CarPlay 设置页截图
│     ├─ exe-main.png               # Windows 程序主界面截图
│     ├─ exe-carplay.png            # CarPlay 一键部署页面截图
│     ├─ exe-config.png             # 车机配置开关页面截图
│     ├─ exe-files.png              # 文件管理页面截图
│     └─ site/                      # 首页预览图
├─ .github/                         # macOS 版构建流程与界面源码
│  ├─ workflows/build-macos.yml     # GitHub Actions 自动构建 macOS 通用版 DMG
│  ├─ scripts/prepare_macos_build.py # 为上游 macOS 工程补入 CarPlay 页面
│  ├─ macos/CarPlayView.swift       # macOS CarPlay 部署界面
│  ├─ macos/carplay.py              # macOS CarPlay 安装与状态检查后端
│  └─ release-body.md               # Release 说明
├─ src/                             # Windows 版完整源码与构建说明（仅用于查看实现）
│  ├─ *.cs                          # C# WinForms 源码（主程序、CarPlay 部署、配置、文件管理、U 盘制作等）
│  ├─ runtime/                      # 内置运行脚本与 LVM 源码资源
│  ├─ agent_server.py               # 本机 HTTP 服务
│  ├─ rev_ssh_server.py             # 反向 SSH 隧道服务
│  ├─ config_catalog.tsv            # 车机配置项名称对照表
│  ├─ app.ico / protect.crproj      # 程序图标与保护配置示例
│  └─ README.md                     # Windows 源码结构与编译说明
└─ carplay/                         # CarPlay 版完整源码（仅用于查看实现）
   ├─ src/ core/ host/ platform/    # C/C++ 主程序、协议栈与平台适配
   ├─ special/ cmake/ scripts/      # 注入模块、构建配置与编译脚本
   ├─ tests/ tools/                 # 测试与调试工具
   ├─ runtime_scripts/              # 固件内启动 / 部署 / 蓝牙恢复 / 热点脚本
   ├─ third_party/AllPlay/          # 第三方许可证与版本记录
   ├─ LICENSE                       # GPLv3 许可证
   └─ README.md                     # CarPlay 源码结构与构建说明
```

可直接下载的程序请在仓库右侧 **Releases** 页面获取：

- **Windows 版**：`RootSSHCarPlay.exe`
- **macOS 通用版（Apple 芯片 / Intel）**：`RootSSHCarPlay-macOS.dmg`（macOS 13+）

源码和文档用于查看实现和界面说明。Windows 版完整源码位于 `src/`，CarPlay 版完整源码位于 `carplay/`，macOS 构建脚本位于 `.github/`；公开源码已做品牌与敏感信息脱敏。Windows 与 macOS 双版本统一通过本仓库 **Releases** 发布。

**相关关键词**：车机一键 Root、车机 SSH 隧道、CarPlay 一键部署、无线 CarPlay 安装、U 盘制作车机触发盘、屏蔽 OTA 更新、车机状态监测、优化加速。

---

## 🌟 支持这个项目

如果 RootSSHCarPlay 帮你顺利装好了 CarPlay，可以通过下面几种方式支持项目：

- **点个 Star ⭐**：让更多有需要的人更容易搜到这个项目。
- **分享给需要的朋友**：直接转发项目地址 https://github.com/ldchenzee/RootSSHCarPlay
- **反馈问题或建议**：到 [Issues](https://github.com/ldchenzee/RootSSHCarPlay/issues) 提交问题，或到 [Discussions](https://github.com/ldchenzee/RootSSHCarPlay/discussions) 交流。

---

## ⚠️ 免责声明

> [!CAUTION]
> 使用本项目即表示你已阅读、理解并同意以下全部内容；如果不同意，请立即停止使用并删除相关文件。

1. **仅供学习交流**：本项目及公开源码仅用于个人学习、技术研究和技术交流，请勿用于任何商业用途、违法用途或未经授权的车辆改装。
2. **自行承担风险**：Root、修改系统配置、安装 CarPlay、修改蓝牙/热点/系统开关等操作，均可能影响车辆原有功能。使用前请自行评估风险，并提前备份重要数据。
3. **无任何担保**：本项目按“现状”提供，不保证兼容所有车辆版本、系统版本或硬件环境，也不保证功能始终可用、不出错或不丢失数据。
4. **责任自负**：因使用或无法使用本项目导致的车辆损坏、系统故障、数据丢失、保修失效、功能受限、交通事故、人身伤害或财产损失等，均由使用者自行承担；项目作者及贡献者不承担任何直接或间接责任。
5. **安全驾驶**：涉及行车安全的功能（包括但不限于行驶中观看视频、行车个性喇叭、屏蔽 OTA 更新等）请谨慎开启并遵守当地法律法规；驾驶过程中请勿操作或观看屏幕，因使用不当造成的一切后果由使用者自行承担。
6. **第三方无关联**：本项目为独立项目，与任何车辆厂商、系统厂商或第三方品牌均无关联、合作或授权关系；相关商标、软件和服务归各自权利人所有。
7. **第三方修改与分发**：可直接使用的程序仅通过本仓库 Releases 发布。从第三方获取的修改版、整合包或分发包与本项目作者无关，请自行甄别。
8. **合规使用**：请在使用前自行了解并遵守所在地区法律法规、车辆保修条款和相关服务协议。

---

<div align="center">

**遇到问题？** 先看 [常见问题速查](#️-常见问题速查root--ssh--carplay)，还没解决可以 [提交 Issue](https://github.com/ldchenzee/RootSSHCarPlay/issues) 或 [加入讨论](https://github.com/ldchenzee/RootSSHCarPlay/discussions)

**如果这个项目对你有帮助，点个 ⭐ Star 支持一下，也欢迎分享给需要的朋友**

</div>