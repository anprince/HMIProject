# 贡献指南

感谢参与。本文说明本仓库的构建方式、不可违反的架构约定，以及提 PR 前的检查项。

## 环境

| 项 | 要求 | 用途 |
| --- | --- | --- |
| Windows | 10 版本 2004 (19041) 及以上，x64 | 目标框架 `net8.0-windows10.0.19041` |
| .NET SDK | 8.0 或更高 | 构建、测试 |
| Inno Setup 6 | 可选 | 只有打安装包（`installer\build-installer.ps1`）才需要 |

## 构建与测试

```bash
dotnet build -m:1     # 必须 -m:1
dotnet test           # 全部用例，当前基线 1364 通过 / 0 失败
```

`-m:1` 不是建议而是要求：并行构建会触发 WPF 的 `_wpftmp` 代码生成竞态，报出假的
「`InitializeComponent` 不存在」「缺少 `Main`」等错误。见到这类错误先确认是否漏了 `-m:1`。

仓库根 `Directory.Build.props` 开启了 `TreatWarningsAsErrors`：**任何新告警都会让构建失败**。
确需放行某条告警时，在对应 `.csproj` 内用 `<NoWarn>` 局部标注并写明原因，不要全局关闭。

## 架构约定（评审必看）

1. **`Hmi.Core` 零依赖**：不得引入 WPF、HslCommunication、SqlSugar、NLog、Prism 等任何第三方包。几何类型用 `PointD`/`SizeD`/`RectD`/`ColorArgb`。
2. **Widget 是数据，不是控件**：只渲染一条代码路径（`IScreenRenderer`），设计器只在外面包选中框。新增控件不要给设计器/运行端分别写渲染。
3. **依赖方向只能向上**：下层不得引用上层；`Hmi.Studio` / `Hmi.Runtime` 不直接引用具体驱动，只通过 `IDeviceDriver` 契约（DI 注入）。
4. **失败隔离**：读取失败用 `Quality`（`Bad`/`CommError`/…）表达，不用异常打断整批。
5. **MVVM**：ViewModel 用 `ObservableObject` + `[ObservableProperty]` / `[RelayCommand]` 源生成器；View 的 code-behind 只保留 `InitializeComponent()`。
6. **无魔法字符串**：引用控件类型用 `nameof(WidgetType.Xxx)`。

新增控件类型的完整五步（数据类 → `WidgetTypes` 注册 → `WidgetRegistry` Schema/渲染 → Runtime 数值刷新 → 测试）见 [插件控件开发指南.md](插件控件开发指南.md)。

## 提交信息

使用 Conventional Commits，中文描述即可：

```text
feat(controls): 新增刀闸开关控件
fix(runtime): 弹窗关闭按钮在缩放后偏移
docs: 校准文档中的项目与控件数量
test(engine): 补充块读取合并的边界用例
```

- 一个提交只做一件事；重构与功能改动分开。
- 涉及公开行为的改动，同步更新 `docs/` 下相关文档与 `CHANGELOG.md`。

## PR 检查清单

- [ ] `dotnet build -m:1` → 0 警告 0 错误
- [ ] `dotnet test` → 全绿
- [ ] 新增/修改的公开行为有对应测试
- [ ] 没有把 `*.hproj`、工程解包目录、密钥文件带进提交（`.gitignore` 已排除，仍请确认）
- [ ] 没有引入 `Hmi.Core` 的第三方依赖
- [ ] 改动到文档描述的数字（项目数、控件数、用例数）时，一并校正

## 不要做的事

- 不要为了"兼容"放宽工程加载器：本项目只认当前工程格式，旧格式转换交给 `Hmi.ProjectDoctor`。
- 不要在两个应用里各自实现一遍同一功能（工程保存、画面渲染、自动化工具都只有一处实现）。
- 不要提交生成的产物（`artifacts/`、`bin/`、`obj/`、`publish/`）。
