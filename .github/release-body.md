<div align="center">

# RootSSHCarPlay 一键部署工具

**车机一键 Root · SSH 隧道 · CarPlay 一键部署 · 300.12 以下 / AMD / Atom U 盘制作**

[⬇️ 下载 RootSSHCarPlay.exe](https://github.com/ldchenzee/RootSSHCarPlay/releases/latest/download/RootSSHCarPlay.exe) ｜ [⬇️ 下载 macOS 版 DMG](https://github.com/ldchenzee/RootSSHCarPlay/releases/latest/download/RootSSHCarPlay-macOS.dmg) ｜ [🌐 项目官网](https://ldchenzee.github.io/RootSSHCarPlay/) ｜ [📖 使用教程](https://github.com/ldchenzee/RootSSHCarPlay#readme)

</div>

---

## 🆕 本次更新重点

- **Windows 版默认以管理员模式启动**：EXE 内嵌管理员权限清单，双击会自动弹出 UAC 管理员确认，点「是」即可，不再需要手动右键；避免因权限不足导致写 U 盘、防火墙规则或端口操作失败。
- **CarPlay 内置安装包同步更新为「剧场全屏」最新版**：Windows EXE 和 macOS DMG 都已内置最新 CarPlay 安装包（`allplay-rootd`、`video_patch` 和 `video_unlock` 脚本同步升级），支持行驶中观看剧场 / 剧场全屏补丁，配合车机设置页「行车观看剧场」开关一键生效。
- **修复 U 盘一键制作后 root 不成功 / 车机隧道 2200 不通（Windows / macOS 同步更新）**：
  - 自动过滤 Tailscale、VPN、虚拟网卡等无效 IP，只把真实可用网卡地址写进 U 盘镜像；
  - 写盘前实际探测 HTTP 8000 的 `fixip.sh` 内容和反向 SSH 2222，端口被其他程序占用或服务没起来会直接提示原因并中止制作，不再“假成功”；
  - 防火墙规则改为先删后加并同时放行 TCP 2222 / 8000，避免旧规则被停用或策略不对；macOS 同步提示允许 Python 接受传入连接；
  - 车机每次重插 U 盘、电脑换 IP 或换电脑时会自动杀掉旧反连和旧 watchdog 重新拨号，并缩短连接超时，不会一直连旧地址；
  - Windows EXE 改为无壳编译，避免加壳被杀毒软件误报删除（安全软件拦截时请将整个程序目录加入信任）。
- **U 盘一键制作支持 300.12 以下所有系统**：绿色按钮「300.12 以下所有系统 / 制作 U 盘并启动 SSH」适用于 300.12 以下所有车机系统，只写 U 盘末尾扇区，不动盘内原有文件。
- **300.12 分 AMD / Atom 两种硬件**：黄色按钮「300.12 AMD」和蓝色按钮「300.12 Atom」同排显示，自动读取本机选中的网卡 IP 生成对应 128 MiB 镜像，整盘写入并逐字节回读校验；两种镜像的基础镜像和引导区不同，不能互换。
- **300.12 操作说明按实车流程细化并更正等待时间**：U 盘要求 512 字节扇区、实际容量 ≥128 MiB（134,217,728 字节），建议专用 8GB 普通 U 盘；插车须 P 档、车辆静止、车机屏幕点亮并完全唤醒，只插这一块 U 盘（拔掉记录仪 U 盘、最好摘掉 USB Hub）。**300.12 插盘后等 5～10 秒即可拔**（工具检测到 SSH 已连通可提前）。写盘后 128 MiB 逐字节回读校验。
- **300.12 AMD/Atom 盘检查升级**：可识别 AMD / Atom 加载器、root 代理、写入 IP 和端口（Atom 还会显示严格主机指纹）；AMD 盘可识别官方 B_66030_v3 marker（MARKER-7f3a9 / uid=0(root)）以及 PlaidBox 第二阶段安装日志（LBA 262144）和退出码（LBA 262272）。
- **三个制作按钮并排同排显示**：绿色「300.12 以下系统」、黄色「300.12 AMD」、蓝色「300.12 Atom」；右侧配套「300.12 AMD/Atom 盘检查」用于核对写盘模式和写入 IP。
- **macOS 版同步更新**：Apple 芯片 / Intel 通用 DMG 同步加入 300.12 以下 / AMD / Atom 三按钮制作，自动读取本机网卡 IP、整盘写入并逐字节回读校验，同样支持全盘检查。
- **CarPlay 设置新增 QtCar 防重启补丁（三进程版）**：位于「维修模式」上方，模块上电不再重启；点「重启 QtCar」会同步重启 QtCar、QtCarVehicle、QtCarServer 三个相关进程，并自动检查三个进程是否都加载了对应的补丁库/原库，避免只刷新界面不生效。
- **车机配置开关跨版本兼容增强**：`ldvs` 输出同时兼容新版 CSV（`键,值`）和旧版 `键=值`，值里带逗号也不会拆错；布尔回读把 `true/1/on` 与 `false/0/off` 视为等价；初读值存档与当前车机配置无交集时自动重建。内置 6410 项候选表，车机新增项自动归到“其他 / 车机新增”只读显示。
- **使用说明按实车流程优化**：补充写盘后“需要格式化”点取消、不要运行 chkdsk；首次启动允许防火墙访问并放行入站 TCP 2222 / 8000；车机重启后通道服务会消失、需重新插拔同一个 U 盘；反向隧道连接的是本机 127.0.0.1:2200，不是车机 IP。

---

## ✨ 主要功能

- **U 盘一键制作（300.12 以下 / AMD / Atom）**：300.12 以下所有系统（绿色按钮，只写末扇区）＋ 300.12 AMD（黄色按钮）＋ 300.12 Atom（蓝色按钮），AMD / Atom 整盘写 128 MiB 触发盘并逐字节回读校验；Windows 和 macOS 都支持。
- **一键 Root 与 SSH 隧道**：Windows / macOS 图形界面操作，自动建立车机 SSH 连接。
- **CarPlay 一键安装 / 更新**：内置安装包，自动上传、校验、备份旧版本并启动，支持无线 CarPlay。
- **车机 CarPlay 设置**：车机状态与优化加速、蓝牙适配器选择、Wi-Fi 热点、一键修复连接、已配对设备管理、导航音量、行车观看剧场、行车个性喇叭、座椅调节、屏蔽 OTA 更新、热点共享 SIM 流量、上车自动恢复窗口、恢复全屏延时、QtCar 防重启补丁、维修模式。
- **车机配置开关与文件管理**：连通后自动读取车机 `ldvs` 全量配置并生成可写开关（常见 6410 项），兼容新版 CSV 和旧版 `键=值` 输出，写入后 `sdv` 回读校验；支持文件浏览、上传、下载、编辑与备份。
- **AI 工作模式**：个别系统版本蓝牙 / Wi-Fi 异常时可切换调试。

---

## 📥 下载与校验

- 下载附件：**`RootSSHCarPlay.exe`**
- 文件大小：**34,833,440 字节（约 35 MB）**
- SHA-256：`28444F072624C58D84D554DAD524184B628FA3E41461C56DEC48D40781123055`

下载后可在命令行核对：

```powershell
certutil -hashfile RootSSHCarPlay.exe SHA256
```

把 EXE 放到单独文件夹，右键 **以管理员身份运行**。第一次启动会自动生成这台电脑自己的 SSH 密钥，连上车机后配置项实时读取。

**macOS 版下载**：在同页下载 **`RootSSHCarPlay-macOS.dmg`**，打开后把 `RootSSHCarPlay.app` 拖到「应用程序」；同样支持 300.12 以下 / AMD / Atom 三按钮制作与自动适配本机 IP。

---

## ⚡ 30 秒看懂流程

| 步骤 | 你要做什么 | 看到什么算成功 |
| :---: | --- | --- |
| **1️⃣ 做 U 盘** | 插上 U 盘：**300.12 以下所有系统** 点绿色按钮；**300.12 AMD** 点黄色按钮；**300.12 Atom** 点蓝色按钮 | 弹窗提示 **U 盘制作完成并校验通过** |
| **2️⃣ 连车机** | **300.12 以下所有系统** 插 U 盘等 5～10 秒拔掉；**300.12 AMD / Atom** 须 P 档、车辆静止、屏幕点亮并完全唤醒、只插这一块 U 盘，插 5～10 秒再拔 | 电脑顶部显示 **车机隧道 2200：已连通** |
| **3️⃣ 装 CarPlay** | 进入 **⑥ CarPlay部署**，点 **一键安装 / 更新 CarPlay** | 弹窗提示 **部署完成** |
| **4️⃣ 正常使用** | 在车机打开 CarPlay，iPhone 开蓝牙和 Wi-Fi | 显示 CarPlay 画面，连接正常 |

> **注意**：300.12 以下所有系统一般只改 U 盘末尾一个扇区；300.12 系统会整盘覆盖为 128 MiB（512 字节扇区、实际容量 ≥128 MiB，建议专用 8GB 普通 U 盘），U 盘原有文件全部清空，制作前请先备份。制作后 Windows 若提示“需要格式化”，点**取消**，不要格式化、不要运行磁盘检查（chkdsk），直接插车。300.12 插车须 P 档、车辆静止、屏幕点亮并完全唤醒，只插这一块 U 盘（拔记录仪盘/Hub），插入后等 5～10 秒再拔；300.12 以下同样插 5～10 秒再拔（工具检测到 SSH 已连通可提前）。车机重启后通道服务会消失，需重新插拔同一个 U 盘；一直连不上请检查 Windows 防火墙是否放行入站 TCP 2222 / 8000。

---

## 📸 界面预览

**Windows 程序主界面**

![RootSSHCarPlay 主界面](https://raw.githubusercontent.com/ldchenzee/RootSSHCarPlay/main/docs/images/exe-main.png?v=20261231b)

**CarPlay 一键部署**

![RootSSHCarPlay CarPlay 部署页面](https://raw.githubusercontent.com/ldchenzee/RootSSHCarPlay/main/docs/images/exe-carplay.png?v=20261231a)

**车机 CarPlay 设置页（含 QtCar 防重启补丁）**

![CarPlay 设置页](https://raw.githubusercontent.com/ldchenzee/RootSSHCarPlay/main/docs/images/carplay-settings-latest.png)

---

## 🔗 相关链接

- 项目主页：https://github.com/ldchenzee/RootSSHCarPlay
- 项目官网：https://ldchenzee.github.io/RootSSHCarPlay/
- 使用教程：https://github.com/ldchenzee/RootSSHCarPlay#readme
