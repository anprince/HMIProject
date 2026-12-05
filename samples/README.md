# samples

## demo-line.hproj

21 屏 / 281 变量 / 45 报警的**合成示例工程**（1024×600，Modbus TCP 502），用来演示画面组织、导航、IO 监控、参数页与报警查询。

- **不含任何客户信息**：工程名、设备名、IP 已改为占位值（`示例产线 HMI`、`示例 PLC`、`192.168.0.10`），AI Agent 配置段未启用，因此也不含 API Key。
- **不需要 PLC**：用 `hmi render` 离线渲染即可查看全部画面；直接用 Studio 打开也能编辑。
- **用 Runtime 打开会显示「通信中断」**：工程连的是 `192.168.0.10:502`，没有设备在线。要看运行效果，改设备 IP 指向真实 PLC，或在 Studio 里用离线仿真。

### 命令

```bash
# 工程概况
tools/Hmi.Cli/bin/Debug/net8.0-windows10.0.19041/hmi.exe info -p samples/demo-line.hproj

# 格式体检（当前 0 错误 0 警告）
tools/Hmi.Cli/bin/Debug/net8.0-windows10.0.19041/hmi.exe check -p samples/demo-line.hproj

# 全部 21 屏离线出图（不需要 PLC、不弹窗口）
tools/Hmi.Cli/bin/Debug/net8.0-windows10.0.19041/hmi.exe render -p samples/demo-line.hproj --all -o artifacts/screens/demo

# 布局体检（重叠 / 越界 / 零尺寸）
tools/Hmi.Cli/bin/Debug/net8.0-windows10.0.19041/hmi.exe layout -p samples/demo-line.hproj --all
```

### 为什么是单文件 `.hproj` 而不是 JSON 目录

产品只把 `.hproj` 单文件作为分发形态（开发模式的 JSON 目录是内部工作态，`.gitignore` 里排除）。示例工程因此也以单文件分发，克隆下来直接可用。

### 许可

示例工程用的图标来自仓库内置的 Font Awesome Free（见根目录 `assets/fonts/`），画面文案为原创占位内容。
