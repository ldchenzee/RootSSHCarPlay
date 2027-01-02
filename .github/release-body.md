<div align="center">

# RootSSHCarPlay 一键部署工具

**车机一键 Root · SSH 隧道 · CarPlay 一键部署 · 300.12 以下 / AMD / Atom U 盘制作**

[⬇️ 下载 RootSSHCarPlay.exe](https://github.com/ldchenzee/RootSSHCarPlay/releases/latest/download/RootSSHCarPlay.exe) ｜ [⬇️ 下载 macOS 版 DMG](https://github.com/ldchenzee/RootSSHCarPlay/releases/latest/download/RootSSHCarPlay-macOS.dmg) ｜ [🌐 项目官网](https://ldchenzee.github.io/RootSSHCarPlay/) ｜ [📖 使用教程](https://github.com/ldchenzee/RootSSHCarPlay#readme)

</div>

---

## 🆕 本次更新重点

- **Windows 版 & macOS 版全新深色六页界面**：左侧 6 个编号步骤（`01 做 U 盘 / 连车机`、`02 改车机设置`、`03 高级命令`、`04 传文件`、`05 AI 帮改`、`06 安装 CarPlay`）+ 顶部车机在线状态胶囊 + 圆角卡片；窗口放大自动适配，不再出现一大一小或遮挡。
- **全局傻瓜化**：首页三张大按钮卡片直接做 U 盘，不确定车机版本点「不知道怎么选？」；首次启动弹出 3 步新手引导；顶部常驻「一键体检」。
- **一键体检 8 项 / 一键修复**：检查管理员权限、电脑网络、Windows 防火墙、本地服务 8000 / 2222、车机隧道 2200、当前 U 盘、车机配置读取、CarPlay 状态；红项可一键修复，支持复制诊断和保存报告。
- **300.12 还原 U 盘**：U 盘维护区提供「检查 U 盘」「还原 U 盘」和专用「300.12 还原 U 盘」，一键把触发盘格式化成普通 U 盘（exFAT，卷标 ROOTUSB），不用再手动进磁盘管理分区。
- **CarPlay 回退 / 卸载**：CarPlay 页新增「回退上一版」和「卸载 CarPlay」独立卡片，只退 CarPlay 服务，不重启车机、保留 SSH 与配对记录；右侧实时显示 4 项运行状态。
- **高级命令截屏 / 录屏另存为**：新增「截屏」「录屏」按钮，截屏保存 PNG、录屏保存 MP4，保存时弹出系统窗口自选路径。
- **Windows 版内置 CarPlay 安装包更新**：设置页新增「重启 QtCar」和「维修模式」二次点击防误触（第一次点击弹出提示，5 秒内再点一次才执行），美化维修模式进入按钮，并优化设置页上下滚动流畅度；在 CarPlay 页重新点「一键安装 / 更新 CarPlay」即可升级。
- **默认管理员模式 + 无壳编译**：EXE 内嵌管理员权限清单，双击自动弹出 UAC 确认，点「是」即可；不加密、不加壳、无混淆，保留自哈希校验。若被杀毒软件误拦，请把整个程序文件夹加入信任区，不要关闭防火墙。
- **Windows EXE 与 macOS DMG 均内置最新「剧场全屏」版 CarPlay 安装包**：包含剧场全屏补丁，以及最新设置页的二次点击防误触、维修模式按钮美化和滚动优化（`allplay-rootd`、`video_patch` 和 `video_unlock` 脚本同步升级）。
- **macOS 通用版同步升级新界面**：Apple 芯片（M1 / M2 / M3 / M4）与 Intel 芯片通用 DMG，同步改为与 Windows 版一致的深色六页界面（01 做 U 盘 / 连车机、02 改车机设置、03 高级命令、04 传文件、05 AI 帮改、06 安装 CarPlay，车机补丁在「改车机设置」页内切换），并内置最新 CarPlay 安装包；继续支持 300.12 以下 / AMD / Atom 三按钮 U 盘制作、SSH 通道、车机配置、文件管理、AI 帮改和车机补丁；首次启动自动生成本机独立 SSH 密钥，不内置任何私钥。
- **U 盘一键制作支持 300.12 以下所有系统**：绿色按钮「300.12 以下所有系统」只写 U 盘末尾扇区，不动盘内原有文件。
- **300.12 分 AMD / Atom 两种硬件**：黄色按钮「300.12 AMD」和蓝色按钮「300.12 Atom」同排显示，自动读取本机选中的网卡 IP 生成对应 128 MiB 镜像，整盘写入并逐字节回读校验；两种镜像不能互换。
- **300.12 操作说明按实车流程细化**：U 盘要求 512 字节扇区、实际容量 ≥128 MiB（134,217,728 字节），建议专用 8GB 普通 U 盘；插车须 P 档、车辆静止、车机屏幕点亮并完全唤醒，只插这一块 U 盘（拔掉记录仪 U 盘、最好摘掉 USB Hub）。**插入后等 5～10 秒即可拔**（工具检测到 SSH 已连通可提前）。写盘后 128 MiB 逐字节回读校验。
- **车机设置新增 QtCar 防重启补丁（三进程版）**：位于「维修模式」上方，模块上电不再重启；点「重启 QtCar」会同步重启 QtCar、QtCarVehicle、QtCarServer 三个相关进程并校验生效；为防止误触，第一次点击只弹出提示，5 秒内再点一次才执行。
- **车机配置开关跨版本兼容增强**：`ldvs` 输出同时兼容新版 CSV（`键,值`）和旧版 `键=值`，值里带逗号也不会拆错；布尔回读把 `true/1/on` 与 `false/0/off` 视为等价；内置 6410 项候选表，车机新增项归到“其他 / 车机新增”只读显示。

---

## ✨ 主要功能

- **U 盘一键制作（300.12 以下 / AMD / Atom）**：300.12 以下所有系统（绿色按钮，只写末扇区）＋ 300.12 AMD（黄色按钮）＋ 300.12 Atom（蓝色按钮），AMD / Atom 整盘写 128 MiB 触发盘并逐字节回读校验；Windows 和 macOS 都支持。
- **U 盘维护与还原**：检查 U 盘、普通「还原 U 盘」、专用「300.12 还原 U 盘」，以及 300.12 AMD / Atom 盘检查。
- **一键 Root 与 SSH 隧道**：Windows / macOS 图形界面操作，自动建立车机 SSH 连接。
- **CarPlay 一键安装 / 更新 / 回退 / 卸载**：内置安装包，自动上传、校验、备份旧版本并启动，支持无线 CarPlay；装坏了可回退上一版或卸载。
- **一键体检与一键修复（Windows 新版）**：8 项环境体检，红项一键修复，支持复制诊断和保存报告。
- **车机 CarPlay 设置**：车机状态与优化加速、蓝牙适配器选择、Wi-Fi 热点、一键修复连接、已配对设备管理、导航音量、行车观看剧场、行车个性喇叭、座椅调节、屏蔽 OTA 更新、热点共享 SIM 流量、上车自动恢复窗口、恢复全屏延时、QtCar 防重启补丁、维修模式。
- **车机配置开关与文件管理**：连通后自动读取车机 `ldvs` 全量配置并生成可写开关（常见 6410 项），兼容新版 CSV 和旧版 `键=值` 输出，写入后 `sdv` 回读校验；支持文件浏览、上传、下载、编辑与备份。
- **高级命令截屏 / 录屏**：一键抓取车机屏幕画面并另存为 PNG，或录制 MP4 后另存。
- **AI 工作模式**：个别系统版本蓝牙 / Wi-Fi 异常时可切换调试；也提供可直接交给 AI 的《给 AI 的一键制作教程》。

---

## 📥 下载与校验

- 下载附件：**`RootSSHCarPlay.exe`**
- 文件大小：**34,940,960 字节（约 35 MB）**
- SHA-256：`A708B5351390546D6736797F5D1D0B050352478428478BAAD56BCB4548F3C518`

下载后可在命令行核对：

```powershell
certutil -hashfile RootSSHCarPlay.exe SHA256
```

把 EXE 放到单独文件夹，双击后管理员权限提示点「是」即可（默认管理员模式启动）。第一次启动会自动生成这台电脑自己的 SSH 密钥，连上车机后配置项实时读取；程序不加壳、不混淆，若杀毒软件拦截请把整个文件夹加入信任区。

**macOS 版下载**：在同页下载 **`RootSSHCarPlay-macOS.dmg`**，打开后把 `RootSSHCarPlay.app` 拖到「应用程序」；全新深色六页界面，内置最新 CarPlay 安装包，支持 300.12 以下 / AMD / Atom 三按钮制作与自动适配本机 IP，写 U 盘时会请求管理员密码。

---

## ⚡ 30 秒看懂流程

| 步骤 | 你要做什么 | 看到什么算成功 |
| :---: | --- | --- |
| **1️⃣ 做 U 盘** | 插上 U 盘：**300.12 以下所有系统** 点绿色按钮；**300.12 AMD** 点黄色按钮；**300.12 Atom** 点蓝色按钮 | 弹窗提示 **U 盘制作完成并校验通过** |
| **2️⃣ 连车机** | **300.12 以下所有系统** 插 U 盘等 5～10 秒拔掉；**300.12 AMD / Atom** 须 P 档、车辆静止、屏幕点亮并完全唤醒、只插这一块 U 盘，插 5～10 秒再拔 | 电脑顶部显示 **车机在线 / 车机隧道 2200 已连通** |
| **3️⃣ 装 CarPlay** | 进入 **06 安装 CarPlay**（Windows 和 macOS 一致），点 **一键安装 / 更新 CarPlay** | 弹窗提示 **部署完成** |
| **4️⃣ 正常使用** | 在车机打开 CarPlay，iPhone 开蓝牙和 Wi-Fi | 显示 CarPlay 画面，连接正常 |

> **注意**：300.12 以下所有系统一般只改 U 盘末尾一个扇区；300.12 系统会整盘覆盖为 128 MiB（512 字节扇区、实际容量 ≥128 MiB，建议专用 8GB 普通 U 盘），U 盘原有文件全部清空，制作前请先备份。制作后 Windows 若提示“需要格式化”，点**取消**，不要格式化、不要运行磁盘检查（chkdsk），直接插车；需要恢复普通 U 盘时，在新版界面 U 盘维护区点「还原 U 盘」或「300.12 还原 U 盘」即可。300.12 插车须 P 档、车辆静止、屏幕点亮并完全唤醒，只插这一块 U 盘（拔记录仪盘/Hub），插入后等 5～10 秒再拔；300.12 以下同样插 5～10 秒再拔（工具检测到 SSH 已连通可提前）。车机重启后通道服务会消失，需重新插拔同一个 U 盘；一直连不上请检查 Windows 防火墙是否放行入站 TCP 2222 / 8000。

---

## 📸 界面预览

**Windows 程序主界面（全新深色六页界面）**

![RootSSHCarPlay 主界面](https://raw.githubusercontent.com/ldchenzee/RootSSHCarPlay/main/docs/images/exe-main.png?v=20270102)

**安装 CarPlay（含回退 / 卸载）**

![RootSSHCarPlay CarPlay 部署页面](https://raw.githubusercontent.com/ldchenzee/RootSSHCarPlay/main/docs/images/exe-carplay.png?v=20270102)

**车机 CarPlay 设置页（含 QtCar 防重启补丁）**

![CarPlay 设置页](https://raw.githubusercontent.com/ldchenzee/RootSSHCarPlay/main/docs/images/carplay-settings-latest.png)

---

## 🔗 相关链接

- 项目主页：https://github.com/ldchenzee/RootSSHCarPlay
- 项目官网：https://ldchenzee.github.io/RootSSHCarPlay/
- 使用教程：https://github.com/ldchenzee/RootSSHCarPlay#readme

