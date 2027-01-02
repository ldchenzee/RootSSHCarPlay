# Windows 版完整源码（RootSSHCarPlay）

本目录是 Windows 版 `RootSSHCarPlay.exe` 的完整 C# 源码和内置运行脚本源码，用于查看实现与交流学习。

## 目录

- `RootSSHCarPlay.cs`：主程序入口、界面框架、SSH 通道、U 盘触发盘逻辑。
- `UiKit.cs`：新版界面配色、圆角卡片、圆角按钮、胶囊标签等自绘控件。
- `MainForm.NewUi.cs` / `MainForm.NewUiPages.cs`：新版侧栏 + 顶栏 + 首页三大制作卡片、U 盘维护卡片、状态卡与深色主题适配。
- `MainForm.*.cs`：CarPlay 部署、车机配置开关、文件管理、命令执行、截屏/录屏、一键体检/修复、首次引导、状态检测、自动重连、AI 辅助页面。
- `LvmUsb.cs`：300.12 AMD / Atom 两种 LVM 触发 U 盘镜像生成逻辑。
- `RuntimePack.cs`：释放内置运行环境、生成三对 Ed25519 密钥、校验运行文件完整性。
- `Activation.cs`：激活卡密窗口与本地授权存储。
- `IntegrityGuard.cs`：内嵌资源 SHA-256 完整性校验。
- `runtime/`：内置运行包中的 Python / Shell 脚本与 LVM 模板（含 AMD/Atom loader 资源）。
- `agent_server.py`、`rev_ssh_server.py`：本机 HTTP 服务与反向 SSH 隧道脚本。
- `config_catalog.tsv`：车机配置项中文名称对照表。
- `app.ico`：程序图标；`app.manifest`：默认管理员权限清单；`protect.crproj`：可选的保护配置示例（发布版未启用加壳/混淆）。

## 编译所需资源

用 .NET Framework 的 `csc.exe` 编译全部 `.cs` 文件，引用 WinForms、Drawing、Management、Web.Extensions 等程序集，（发布版使用无壳、无混淆编译，保留自哈希校验。）并把下列文件作为嵌入资源：

- `app.ico`：程序图标
- `app.manifest`：默认管理员权限清单
- `runtime_payload.zip`：由 `runtime/` + `agent_server.py` + `rev_ssh_server.py` + Windows 嵌入式 Python 运行目录（`pyruntime/`）打包而成
- `config_catalog.tsv`
- `carplay_payload.tar.gz`（仓库中存放在 `.github/carplay_payload.tar.gz`）

`pyruntime/` 是 Windows 嵌入式 Python 运行时和 `cryptography` 依赖，体积较大，未重复放进源码目录；可自行准备同版本嵌入式 Python 后与 `runtime/` 一起打成 `runtime_payload.zip`。

## 说明

- 为符合公开仓库脱敏要求，源码中的品牌字样和部分运行路径已做中性化替换（如 `car`），仅用于查看实现；实际可执行文件与运行包以 Releases 发布为准。
- 源码不包含任何私钥、账号、密码或本机真实 IP / MAC；首次运行 EXE 时会由 `keygen.py` 在本机现场生成 SSH 密钥。
