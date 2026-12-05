# Hmi.ProjectDoctor

HMI 工程格式的**离线诊断与升级工具**。

程序本体（Studio / Runtime）只认当前格式：遇到旧格式一律拒绝打开并给出精确诊断。
所有"旧 → 新"的映射知识都放在这个工具里，而不是运行时。

## 为什么要有它

旧做法是让加载器"尽量兼容"：未知控件静默跳过、改名过的字段静默丢弃。
后果不是打不开，而是**打开了但内容变少**——再保存一次就永久丢失。

新做法把边界划清：

| 层 | 职责 |
| --- | --- |
| `ProjectService`（运行时） | 只认当前格式，结构不兼容即拒绝并输出 `ProjectFormatReport` |
| `Hmi.ProjectDoctor`（离线） | 承载全部兼容知识：改名表、旧字段搬迁、版本号盖章 |
| AI / 人工 | 只处理语义级改写（工具无法确定性判断的部分） |

## 用法

```bash
# 体检（退出码 0=兼容，2=不兼容）
dotnet run --project tools/Hmi.ProjectDoctor -- inspect "工程.hproj"

# 确定性修复：默认输出 工程.upgraded.hproj，不动原件
dotnet run --project tools/Hmi.ProjectDoctor -- fix "工程.hproj"

# 原地覆盖（会先写 .bak）
dotnet run --project tools/Hmi.ProjectDoctor -- fix "工程.hproj" --in-place

# 生成交给 AI 的升级材料（已脱敏，只含问题片段）
dotnet run --project tools/Hmi.ProjectDoctor -- prompt "工程.hproj" --out prompt.md

# 导出脱敏后的结构化诊断（回传分析用）
dotnet run --project tools/Hmi.ProjectDoctor -- report "工程.hproj" --out report.json

# 导出当前格式契约（控件字段清单）
dotnet run --project tools/Hmi.ProjectDoctor -- schema --out schema.md
```

工程路径可以是 `.hproj` 单文件，也可以是含 `project.json` 的开发模式目录。

退出码：`0` 成功/兼容，`1` 用法或文件错误，`2` 格式不兼容，`3` 修复后仍不通过。

`inspect` / `verify` 成功时会额外打印一行内容规模（画面 / 控件 / 变量 / 报警 / 设备 / 配方）。
**升级前后把这行对比一下**，就能立刻发现"打开成功但少了东西"这种假成功：

```
内容：画面 20，控件 1292，变量 281，报警 45，设备 1，配方 1
```

## 兼容知识只允许写在这里

新增一条规则的判定标准：

- **是**"旧格式 → 当前格式"的确定性映射（改名、补默认值、旧字段搬迁）→ 写进 `FixRules.cs`，并在下面登记。
- **不是**（字段语义变了、结构重构了）→ 不要写规则，让它以 `NeedsAiRewrite` 报出来交给 AI。

运行时（`Hmi.Core` / `Hmi.Storage` / `Hmi.Engine` / Studio / Runtime）**不允许**再出现"为了读旧格式"的分支。

### 现有规则表

| 类型 | 内容 |
| --- | --- |
| `WidgetTypeRenames` | `ScrollText` → `ScrollLabel` |
| `PropertyRenames` | （空）字段改名映射 |
| `ObsoleteProperties` | `retryCount`（`DeviceConfig` 已删除且从未生效） |
| 设备旧字段搬迁 | `options.Series` / `options.Protocol` → `inovanceSeries` / `inovanceProtocol` |
| 版本号 | `schemaVersion` 统一盖章为当前版本 |

`options` 与 `languages` 是**字典**（键是用户数据），字段改名/删除规则不会深入其中。

## AI 升级标准流程

1. `inspect` 看到问题清单；
2. 先跑 `fix`——能用规则解决的部分一次解决；
3. 若仍有 `NeedsAiRewrite`，`prompt` 导出材料交给 AI，要求它只回传 `[{jsonPath, action, value}]` 片段补丁；
4. 补丁回填后再跑 `verify`（等价于 `inspect`）；
5. 通过后替换原工程，保留 `.bak`。

`prompt` 的输出已经过 `ProjectRedaction` 脱敏（`apiKey` / `password` / `token` 等），
但仍建议只把片段发给外部服务，不要发送整包 `.hproj`。
