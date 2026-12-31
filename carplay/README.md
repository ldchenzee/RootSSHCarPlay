# CarPlay 版完整源码

本目录是车机 CarPlay 功能对应的 C/C++ 源码、构建脚本、测试和当前固件内的启动 / 部署脚本，用于查看实现与交流学习。

## 目录

- `src/`：主程序源码
  - `src/rootd/`：设备发现、配对、蓝牙适配器选择、热点 / USB / 音频控制、服务模式等
  - `src/view/`：CarPlay 界面、设置页、布局与状态显示
  - `src/plugin/`：Qt 窗口注入、方向 / 触控 / 方向盘按键、布局策略
  - `src/receiver/`：AirPlay / CarPlay 接收与解码
  - `src/supervisor/`、`src/usb/`、`src/common/`：守护进程、USB 导出、公共模块
- `core/`：AirPlay、CarPlay、Android Auto、CarLife 协议栈与投影后端
- `host/`、`platform/`：媒体解码与平台适配
- `special/`：注入模块、视频解锁 / 行车喇叭 / 媒体重启等辅助脚本
- `cmake/`、`CMakeLists.txt`、`scripts/`：构建配置与编译脚本
- `tests/`、`tools/`：测试与调试工具
- `runtime_scripts/`：当前固件部署包中的启动、蓝牙恢复、CarPlay 热点、守护和开关脚本
- `third_party/AllPlay/`：第三方许可证与版本记录
- `LICENSE`：GPLv3 许可证

## 构建

参考 `DEVELOPMENT.md` 与 `scripts/build.sh`：

1. 先运行 `scripts/build-ffmpeg.sh` 准备 FFmpeg 静态库（脚本会自动下载并校验 FFmpeg 源码）。
2. 再运行 `scripts/build.sh` 编译；默认使用 Docker 工具链（Ubuntu 24.04），Linux x86_64 可用 `--native`。
3. 需要 `BUILD_TESTING=ON` 时可运行 `tests/` 下的单元测试。

FFmpeg 源码压缩包体积较大，未直接放入仓库，构建脚本会自动下载并校验。

## 说明

- 为符合公开仓库脱敏要求，公开源码中的品牌字样已做中性化替换（如 `car`），仅用于查看实现；实际可执行文件与 CarPlay 安装包以 Releases / `.github/carplay_payload.tar.gz` 为准。
- 源码不包含私钥、账号、密码或本机真实 IP / MAC。
