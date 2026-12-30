<div align="center">

# RootSSHCarPlay 一键部署工具

**车机一键 Root · SSH 隧道 · CarPlay 一键部署 · 双方案 U 盘制作 · Windows / macOS**

[⬇️ 下载 Windows 版](https://github.com/ldchenzee/RootSSHCarPlay/releases/latest/download/RootSSHCarPlay.exe) ｜ [⬇️ 下载 macOS 版（通用）](https://github.com/ldchenzee/RootSSHCarPlay/releases/latest/download/RootSSHCarPlay-macOS.dmg) ｜ [🌐 项目官网](https://ldchenzee.github.io/RootSSHCarPlay/) ｜ [📖 使用教程](https://github.com/ldchenzee/RootSSHCarPlay#readme)

</div>

---

## 🆕 本次更新重点

- **新增 macOS 通用版（Apple 芯片 / Intel 均可运行）**：支持 U 盘 / SSH 通道（300.12 以下所有系统 + 300.12 LVM 触发盘）、**CarPlay 一键部署 / 更新**、车机配置开关、自定义命令、文件管理、AI 帮改、车机补丁；CarPlay 安装包已内置，可离线部署。首次启动会自动生成这台电脑自己的 SSH 密钥，不内置任何私钥和车辆配置。
- **macOS 版首次打开提示**：安装包为本地签名，未上架 App Store；首次打开若提示“无法验证开发者”，请右键 `RootSSHCarPlay.app` → **打开**，或到「系统设置 → 隐私与安全性」点 **仍要打开**。写 U 盘时会请求管理员密码，属正常提权。
- **U 盘一键制作支持 300.12 以下所有系统**：绿色按钮「300.12 以下所有系统 / 制作 U 盘并启动 SSH」适用于 300.12 以下所有车机系统，只写 U 盘末尾扇区，不动盘内原有文件。
- **新增 300.12 系统 LVM 触发盘制作**：黄色按钮「300.12 系统 / 制作 LVM 触发盘（整盘写）」适用于 300.12 系统，整盘写入 128 MiB 触发盘并自动校验。
- **300.12 操作说明按实车流程细化并更正等待时间**：U 盘要求 512 字节扇区、实际容量 ≥128 MiB（134,217,728 字节），建议专用 8GB 普通 U 盘；插车须 P 档、车辆静止、车机屏幕点亮并完全唤醒，只插这一块 U 盘（拔掉记录仪 U 盘、最好摘掉 USB Hub）。**300.12 插盘后等 5～10 秒即可拔**（工具检测到 SSH 已连通可提前）。写盘后 128 MiB 逐字节回读校验。
- **300.12 盘检查升级**：可识别 SSH 加载器/root 代理、官方 B_66030_v3 marker（MARKER-7f3a9 / uid=0(root)）以及 PlaidBox 第二阶段安装日志（LBA 262144）和退出码（LBA 262272）。
- **两个制作按钮并排同排显示**：按钮上直接写明适用系统，不再需要上下找按钮；右侧配套「300.12 盘检查」用于核对写盘结果。
- **CarPlay 设置新增 QtCar 防重启补丁**：位于「维修模式」上方，模块上电不再重启，可随时点「重启 QtCar」手动刷新配置。
- **车机配置开关跨版本兼容增强**：`ldvs` 输出同时兼容新版 CSV（`键,值`）和旧版 `键=值`，值里带逗号也不会拆错；布尔回读把 `true/1/on` 与 `false/0/off` 视为等价；初读值存档与当前车机配置无交集时自动重建。内置 6410 项候选表，车机新增项自动归到“其他 / 车机新增”只读显示。
- **使用说明按实车流程优化（Windows / macOS 通用）**：补充写盘后 Windows 提示“需要格式化”或 macOS 提示“无法读取”时点取消 / 忽略、不要运行 chkdsk；首次启动允许防火墙访问并放行入站 TCP 2222 / 8000；车机重启后通道服务会消失、需重新插拔同一个 U 盘；反向隧道连接的是本机 127.0.0.1:2200，不是车机 IP。

---

## ✨ 主要功能

- **U 盘一键制作（双方案）**：300.12 以下所有系统（绿色按钮，只写末扇区）＋ 300.12 系统（黄色按钮，整盘写 128 MiB 触发盘并逐字节回读校验）。
- **一键 Root 与 SSH 隧道**：图形界面操作，自动建立车机 SSH 连接。
- **CarPlay 一键安装 / 更新**：内置安装包，自动上传、校验、备份旧版本并启动，支持无线 CarPlay。
- **车机 CarPlay 设置**：车机状态与优化加速、蓝牙适配器选择、Wi-Fi 热点、一键修复连接、已配对设备管理、导航音量、行车观看剧场、行车个性喇叭、座椅调节、屏蔽 OTA 更新、热点共享 SIM 流量、上车自动恢复窗口、恢复全屏延时、QtCar 防重启补丁、维修模式。
- **车机配置开关与文件管理**：连通后自动读取车机 `ldvs` 全量配置并生成可写开关（常见 6410 项），兼容新版 CSV 和旧版 `键=值` 输出，写入后 `sdv` 回读校验；支持文件浏览、上传、下载、编辑与备份。
- **AI 工作模式**：个别系统版本蓝牙 / Wi-Fi 异常时可切换调试。

---

## 📥 下载与校验

**Windows 版**

- 下载附件：**`RootSSHCarPlay.exe`**
- 文件大小：**34,727,456 字节（约 35 MB）**
- SHA-256：`850AA14E6EC5BF1BAC3375E8BC195495085CE84B875BE174953FA54FD3CC5056`

下载后可在命令行核对：

```powershell
certutil -hashfile RootSSHCarPlay.exe SHA256
```

把 EXE 放到单独文件夹，右键 **以管理员身份运行**。第一次启动会自动生成这台电脑自己的 SSH 密钥，连上车机后配置项实时读取。

**macOS 版**

- 下载附件：**`RootSSHCarPlay-macOS.dmg`**（通用版，Apple 芯片和 Intel 芯片均可用）
- 系统要求：macOS 13.0 或更高版本
- 使用方法：打开 DMG，把 `RootSSHCarPlay.app` 拖到「应用程序」；首次打开如提示无法验证开发者，右键 App → **打开**，或到「系统设置 → 隐私与安全性」点 **仍要打开**。写 U 盘时会请求管理员密码，属正常提权。同样首次启动自动生成本机独立 SSH 密钥，不内置任何私钥。
- 页面入口：macOS 版 CarPlay 一键部署在 **② CarPlay 部署**（Windows 版在 **⑥ CarPlay部署**）；其余功能与 Windows 版一致。

---

## ⚡ 30 秒看懂流程

| 步骤 | 你要做什么 | 看到什么算成功 |
| :---: | --- | --- |
| **1️⃣ 做 U 盘** | 插上 U 盘：**300.12 以下所有系统** 点左侧绿色按钮；**300.12 系统** 点右侧黄色按钮 | 弹窗提示 **U 盘制作完成并校验通过** |
| **2️⃣ 连车机** | **300.12 以下所有系统** 插 U 盘等 5～10 秒拔掉；**300.12 系统** 须 P 档、车辆静止、屏幕点亮并完全唤醒、只插这一块 U 盘，插 5～10 秒再拔 | 界面顶部显示 **车机隧道 2200：已连通** |
| **3️⃣ 装 CarPlay** | 进入 **CarPlay 部署**（Windows 在 **⑥ CarPlay部署**，macOS 在 **② CarPlay 部署**），点 **一键安装 / 更新 CarPlay** | 提示 **安装完成：CarPlay 已启动** |
| **4️⃣ 正常使用** | 在车机打开 CarPlay，iPhone 开蓝牙和 Wi-Fi | 显示 CarPlay 画面，连接正常 |

> **注意**：300.12 以下所有系统一般只改 U 盘末尾一个扇区；300.12 系统会整盘覆盖为 128 MiB（512 字节扇区、实际容量 ≥128 MiB，建议专用 8GB 普通 U 盘），U 盘原有文件全部清空，制作前请先备份。制作后 Windows 若提示“需要格式化”、macOS 若提示“无法读取此磁盘”或要求初始化，点**取消 / 忽略**，不要格式化、不要运行磁盘检查（chkdsk），直接插车。300.12 插车须 P 档、车辆静止、屏幕点亮并完全唤醒，只插这一块 U 盘（拔记录仪盘/Hub），插入后等 5～10 秒再拔；300.12 以下同样插 5～10 秒再拔（工具检测到 SSH 已连通可提前）。车机重启后通道服务会消失，需重新插拔同一个 U 盘；一直连不上请检查电脑防火墙（Windows 安全中心 / macOS 防火墙）是否放行入站 TCP 2222 / 8000。

---

## 📸 界面预览

**Windows 程序主界面**

![RootSSHCarPlay 主界面](https://raw.githubusercontent.com/ldchenzee/RootSSHCarPlay/main/docs/images/exe-main.png?v=20261231a)

**CarPlay 一键部署**

![RootSSHCarPlay CarPlay 部署页面](https://raw.githubusercontent.com/ldchenzee/RootSSHCarPlay/main/docs/images/exe-carplay.png?v=20261231a)

**车机 CarPlay 设置页（含 QtCar 防重启补丁）**

![CarPlay 设置页](https://raw.githubusercontent.com/ldchenzee/RootSSHCarPlay/main/docs/images/carplay-settings-latest.png)

---

## 🔗 相关链接

- 项目主页：https://github.com/ldchenzee/RootSSHCarPlay
- 项目官网：https://ldchenzee.github.io/RootSSHCarPlay/
- 使用教程：https://github.com/ldchenzee/RootSSHCarPlay#readme
