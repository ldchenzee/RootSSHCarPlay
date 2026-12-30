<div align="center">

<img src="docs/images/logo.png" width="128" alt="RootSSHCarPlay 车机一键 Root · SSH 隧道 · CarPlay 一键部署工具 Logo">

# RootSSHCarPlay

**RootSSHCarPlay — 车机一键 Root · SSH 隧道 · CarPlay 一键部署工具**

面向 Windows 10 / 11 的车机工具：用 U 盘一键制作车机触发盘，自动建立 SSH 隧道，一键安装或更新无线 CarPlay；同时支持屏蔽 OTA 更新、查看车机 CPU / 内存 / 磁盘状态与一键优化加速。

把 Root、SSH 通道和 CarPlay 安装合成一条流程：**做一次 U 盘 → 插拔一下 → 点一个按钮**。

<img src="https://img.shields.io/badge/Windows-10%20%2F%2011-0078D6?style=for-the-badge&logo=windows&logoColor=white" alt="Windows 10/11">
<img src="https://img.shields.io/badge/%E4%B8%80%E9%94%AE-Root-2563EB?style=for-the-badge" alt="一键 Root">
<img src="https://img.shields.io/badge/SSH-%E9%9A%A7%E9%81%93-0EA5E9?style=for-the-badge" alt="SSH 隧道">
<img src="https://img.shields.io/badge/CarPlay-%E4%B8%80%E9%94%AE%E9%83%A8%E7%BD%B2-22C55E?style=for-the-badge" alt="CarPlay 一键部署">
<img src="https://img.shields.io/badge/%E5%8D%B3%E5%BC%80%E5%8D%B3%E7%94%A8-%E4%B8%80%E9%94%AE%E9%83%A8%E7%BD%B2-8B5CF6?style=for-the-badge" alt="即开即用 一键部署">
<img src="https://img.shields.io/github/v/release/ldchenzee/RootSSHCarPlay?style=for-the-badge&logo=github&label=%E6%9C%80%E6%96%B0%E7%89%88%E6%9C%AC&color=0F172A" alt="最新版本">

<br>

<a href="https://github.com/ldchenzee/RootSSHCarPlay/releases/latest/download/RootSSHCarPlay.exe"><b>⬇️ 下载最新版 RootSSHCarPlay.exe</b></a>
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
> **实测兼容范围**：**AMD HW4.0 200.11** 实测可以一键部署；**其它系统版本** 需要使用 **AI 工作模式** 配合调试蓝牙及 Wi-Fi 热点。

**快速导航：** [界面预览](#-界面预览) · [功能亮点](#-功能亮点) · [下载程序](#-下载程序) · [开始前准备](#-开始前准备) · [四步教程](#-第一步打开程序) · [车机设置页](#️-车机上的-carplay-设置页) · [常见问题](#️-常见问题速查root--ssh--carplay) · [免责声明](#️-免责声明)

---

## ✨ 功能亮点

- **U 盘一键制作**：点一下就能制作车机触发 U 盘并自动校验，插到车机 USB 口 3~5 秒即可拉起 SSH 隧道。
- **一键 Root 与 SSH 隧道**：Windows 图形界面操作，自动建立车机 SSH 连接，不需要手动敲命令。
- **CarPlay 一键安装 / 更新**：内置最新安装包，自动上传、校验、备份旧版本并启动，支持无线 CarPlay。
- **车机 CarPlay 设置**：蓝牙适配器自动 / 前排 / 后排选择、Wi-Fi 热点状态、已配对手机管理、一键修复连接。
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
| <img src="docs/images/exe-main.png" width="420" alt="RootSSHCarPlay EXE 主界面：U 盘 / SSH 通道、一键制作 U 盘并启动 SSH"> | <img src="docs/images/exe-carplay.png" width="420" alt="RootSSHCarPlay EXE CarPlay 一键部署页面"> |
| **车机配置开关** | **文件管理** |
| <img src="docs/images/exe-config.png" width="420" alt="RootSSHCarPlay EXE 车机配置开关页面"> | <img src="docs/images/exe-files.png" width="420" alt="RootSSHCarPlay EXE 文件管理页面"> |

---

## ⚡ 30 秒看懂流程

| 步骤 | 你要做什么 | 看到什么算成功 |
| :---: | --- | --- |
| **1️⃣ 做 U 盘** | 插上 U 盘，点绿色按钮 **一键制作 U 盘并启动 SSH** | 弹窗提示 **U 盘制作完成并校验通过** |
| **2️⃣ 连车机** | 把 U 盘插到车机 USB 口，等 **3~5 秒**后拔掉 | 电脑顶部显示 **车机隧道 2200：已连通** |
| **3️⃣ 装 CarPlay** | 进入 **⑥ CarPlay部署**，点 **一键安装 / 更新 CarPlay** | 弹窗提示 **部署完成** |
| **4️⃣ 正常使用** | 在车机打开 CarPlay，iPhone 开蓝牙和 Wi-Fi | 显示 CarPlay 画面，连接正常 |

---

## 📥 下载程序

1. 打开本仓库的 **[Releases](https://github.com/ldchenzee/RootSSHCarPlay/releases/latest)** 页面。
2. 下载附件 **[RootSSHCarPlay.exe](https://github.com/ldchenzee/RootSSHCarPlay/releases/latest/download/RootSSHCarPlay.exe)**。
3. 把 EXE 放到一个单独的文件夹里，右键 **以管理员身份运行**。
4. 第一次启动会自动生成这台电脑自己的 SSH 密钥；连上车机后，配置项会实时读取。

> [!NOTE]
> 当前版本 **v1.0.0**（约 35 MB）· SHA-256：`71B0F09A138E2A800721F8F74F7C9873384B1F368DAA8A9001516289F61C4148`
> 下载后可以用命令 `certutil -hashfile RootSSHCarPlay.exe SHA256` 核对文件是否一致。

---

## 🧰 开始前准备

准备齐下面几样，再开始操作：

- [ ] **Windows 电脑**：Windows 10 / 11 64 位，有可用 USB 口。
- [ ] **一个专用普通 U 盘**：容量 300MB 以上，里面不要放重要资料；制作前先备份。
- [ ] **杀毒软件处理**：建议先把程序整个文件夹加入信任区，或暂时退出 360、电脑管家、火绒等，避免 SSH 通道被拦截。
- [ ] **同一网络**：电脑和车机要连在**同一个 Wi-Fi 或热点**，能互相访问。
- [ ] **iPhone**：打开蓝牙和 Wi-Fi，靠近车机。
- [ ] **管理员权限**：后面启动程序时要右键选择“以管理员身份运行”。
- [ ] **系统版本**：**AMD HW4.0 200.11** 实测可以一键部署；**其它系统版本** 需要使用 **AI 工作模式** 配合调试蓝牙及 Wi-Fi 热点。

> [!WARNING]
> U 盘制作一般只改 U 盘末尾的一个扇区，不会动里面的文件；但如果 U 盘末尾没有预留空间，程序会提示**清空整块 U 盘重做**。所以请用闲置 U 盘，或提前把资料备份出来。

---

## 🚀 第一步：打开程序

1. 找到 `RootSSHCarPlay.exe`，**右键 → 以管理员身份运行**。
2. 第一次启动会自动准备运行环境，等 **3~8 秒**进入主界面。
3. 顶部能看到 `① U 盘 / SSH 通道` 到 `⑥ CarPlay部署` 这些页面就正常。
4. 程序打开就能直接用。

> [!TIP]
> 如果双击没反应，或者被杀毒软件拦了：先把整个程序文件夹加入信任区/白名单，再右键“以管理员身份运行”。

---

## 🔌 第二步：做 U 盘并连上车机

这是最关键的一步，照着下面顺序做：

1. 点顶部导航 **① U 盘 / SSH 通道**。
2. 插上 U 盘；如果没显示，点一下 **刷新 U 盘**。
   - 只有一块 U 盘时会自动选中；
   - 插了多块 U 盘时，先核对盘符和容量，别选错。
3. 确认电脑已经连接车机用的同一个 Wi-Fi/热点。
4. 点绿色大按钮 **一键制作 U 盘并启动 SSH**。
5. 弹出确认框时：
   - 核对盘符/容量是不是你的 U 盘；
   - 如果提示“需要清空整块 U 盘”，确认里面没有重要资料后再点“是”；
   - 如果只是写入末尾扇区、保留原文件，直接确认即可。
6. 等几秒，看到弹窗 **“U 盘制作完成并校验通过！”**，说明 U 盘做好了。
7. 拔下 U 盘，插到**车机的 USB 口**，心里数 **3~5 秒**，然后把 U 盘拔掉。
8. 看电脑程序顶部状态，变成 **“车机隧道 2200：已连通”**（在线状态变绿）就成功了。
   - 需要执行命令或看文件时，再点 **进入 Root SSH**；
   - **只装 CarPlay 不需要点它**，直接做第三步。

> [!TIP]
> **记住两个规矩：**
> 1. 车机重启后，记得把做好的 U 盘插到车机 **3~5 秒再拔掉**，CarPlay、蓝牙、热点会自动恢复。
> 2. 电脑换了 Wi-Fi / 热点，或者电脑 IP 变了，要回到 **① U 盘 / SSH 通道** 页，插着 U 盘重新点一次 **一键制作 U 盘并启动 SSH**。

---

## 📲 第三步：一键安装 / 更新 CarPlay

1. 确认顶部仍然显示 **“车机隧道 2200：已连通”**。
2. 点顶部导航 **⑥ CarPlay部署**。
3. 点绿色大按钮 **一键安装 / 更新 CarPlay**。
4. 等 **20~60 秒**，不要关闭程序；页面会依次显示上传、校验、安装、启动进度。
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

之后每次车机重启，只需要把**同一个 U 盘**插到车机 **3~5 秒再拔掉**，CarPlay、蓝牙、热点会自动启动。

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
| 🔄 **QtCar 防重启补丁** | 模块上电不再重启，可手动重启刷新配置 | 默认开启，可点「重启 QtCar」 |
| 🛠️ **维修模式** | 进入车机维修模式界面 | 需要时再进入 |

---

## 🛠️ 常见问题速查（Root / SSH / CarPlay）

| 遇到什么情况 | 原因 | 怎么处理 |
| --- | --- | --- |
| 我的系统版本能不能直接一键部署 | 目前实测版本为 **AMD HW4.0 200.11** | 该版本实测可以一键部署；**其它系统版本** 需要使用 **AI 工作模式** 配合调试蓝牙及 Wi-Fi 热点 |
| 车机怎么用 U 盘一键 Root 并连接 SSH？ | 需要先制作触发 U 盘并保证电脑和车机在同一网络 | 按上方“做 U 盘 → 连车机”两步操作，顶部显示“车机隧道 2200：已连通”就成功了 |
| 无线 CarPlay 怎么安装或更新？ | 需要先连上车机 SSH 通道 | 进入 **⑥ CarPlay部署**，点 **一键安装 / 更新 CarPlay**，等待提示“部署完成” |
| 怎么屏蔽车机 OTA 更新？ | 在车机端 CarPlay 设置里控制 | 打开车机 **CarPlay 设置 → 高级功能 → 屏蔽 OTA 更新**，按需开启 |
| 车机 CPU 温度、内存和磁盘占用在哪看？ | 在车机端 CarPlay 设置里查看 | 打开 **CarPlay 设置**，顶部“车机状态”会实时显示 CPU / 内存 / 磁盘使用率和温度；需要清理时点 **立即优化** |
| 双击程序没反应，或报病毒/被隔离 | 杀毒软件拦截了 SSH 通道或后台服务 | 把整个程序文件夹加入信任区，或暂时退出杀毒软件，再右键 **以管理员身份运行** |
| 提示“需要管理员权限” | 没有用管理员身份启动 | 关闭程序，右键 EXE → **以管理员身份运行** |
| 提示 U 盘扇区不支持 / 让换一块 U 盘 | 这块 U 盘的扇区规格不支持 | 换一块普通 U 盘（不要用加密盘、移动硬盘或特殊格式盘） |
| 制作 U 盘时提示要清空整盘 | U 盘末尾没有预留空间 | 确认里面没有重要资料后再确认；最好用专门的闲置 U 盘 |
| 顶部一直不显示“车机隧道 2200：已连通” | 电脑和车机不在同一网络；U 盘没插好；电脑 IP 变了 | ① 让电脑连车机同一个 Wi-Fi/热点；② 重新把做好的 U 盘插到车机 3~5 秒再拔掉；③ 换过网络就回第二步重新点 **一键制作 U 盘并启动 SSH** |
| 点安装时提示“还没连上车机” | SSH 通道还没连通 | 回到 **① U 盘 / SSH 通道**，按第二步重新插拔 U 盘，等显示 **已连通** 再安装 |
| 安装弹出“部分完成” | CarPlay 核心已启动，但蓝牙或热点还在恢复 | 等 30 秒，点 **检查运行状态**；还不正常就再点一次 **一键安装 / 更新 CarPlay** |
| 安装弹出“安装未完成” | 安装过程中某一步失败 | 看弹窗具体提示；可点 **检查运行状态** 确认，或再点 **一键安装 / 更新 CarPlay** 重试 |
| 车机上 CarPlay 连不上或总断 | 蓝牙配对/蓝牙信任/热点状态异常 | 在车机 CarPlay 设置里点 **⚡ 一键修复**；保持 iPhone 蓝牙和 Wi-Fi 开启；还不行就取消配对后重新配对 |
| 车机重启后 CarPlay 没出现 | 车机重启后没有重新触发 U 盘 | 把同一个 U 盘插到车机 **3~5 秒再拔掉**；如果电脑换过网络，重新制作一次 U 盘 |
| 换了一台电脑或换了 Wi-Fi 就连不上 | 电脑 IP 变了，U 盘里的触发地址还是旧的 | 打开 **① U 盘 / SSH 通道**，插着 U 盘重新点 **一键制作 U 盘并启动 SSH** |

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
└─ src/                             # 源码（仅用于查看实现）
   ├─ *.cs                          # C# WinForms 源码
   ├─ app.ico                       # 程序图标
   ├─ agent_server.py               # 本机 HTTP 服务
   ├─ rev_ssh_server.py             # 反向 SSH 隧道服务
   └─ protect.crproj                # ConfuserEx 保护配置示例
```

可直接使用的 `RootSSHCarPlay.exe` 请在仓库右侧 **Releases** 页面下载。

源码和文档用于查看实现和界面说明。可直接使用的程序通过本仓库 **Releases** 发布。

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