# CODEBUDDY.md This file provides guidance to CodeBuddy when working with code in this repository.

## Commands

**Build the entire solution**
```bash
dotnet build -m:1
```
Builds all solution projects (currently 17; `tools/Hmi.ProjectImporter` is an 18th csproj outside the solution). Run from the solution root; `-m:1` avoids a WPF `_wpftmp` parallel-build race. TFMs: `net8.0` for Core/Storage/Agent; `net8.0-windows` for Drivers/Engine/PlcBench; `net8.0-windows10.0.19041` for Controls/Automation/Mcp/Plugins.Sample/ProjectGeneration/Runtime/Studio/Scripting/Tests and all `tools/*`.

**Run all tests**
```bash
dotnet test
```
Runs the xUnit test suite in `Hmi.Tests`. Tests cover core model serialization, storage round-trips, engine polling, alarm evaluation, user auth, and M1 integration scenarios. Uses SimDriver for offline PLC simulation.

**Run a single test**
```bash
dotnet test --filter "FullyQualifiedName~CoreModelTests"
```
Replace `CoreModelTests` with the test class or method name. The filter supports partial matching against fully qualified names.

**Run a specific test project**
```bash
dotnet test Hmi.Tests/Hmi.Tests.csproj
```

**Build a specific project**
```bash
dotnet build Hmi.Studio/Hmi.Studio.csproj
```

**Inspect / verify a project without opening the designer (CLI)**
```bash
dotnet build tools/Hmi.Cli/Hmi.Cli.csproj -m:1
tools/Hmi.Cli/bin/Debug/net8.0-windows10.0.19041/hmi.exe info   -p "Projects/<name>.hproj"
tools/Hmi.Cli/bin/Debug/net8.0-windows10.0.19041/hmi.exe check  -p "Projects/<name>.hproj"   # exit 2 = 有 Error
tools/Hmi.Cli/bin/Debug/net8.0-windows10.0.19041/hmi.exe render -p "Projects/<name>.hproj" --all -o artifacts/screens
```
stdout 只有 JSON（与对应 MCP 工具结果逐字节一致），诊断走 stderr；退出码 0/1/2/3/4。
`hmi studio -p <工程>` / `hmi runtime -p <工程>` 启动目标并等到 `ready` 才返回（超时 4）。
纯离线场景不必配 MCP 客户端。用法与**排障手册**见 `docs/CLI.md`，命令清单见 `tools/Hmi.Cli/README.md`。

---

## Architecture

This is a **WPF-based HMI/SCADA monitoring software** (similar to EasyBuilder Pro) for PLC-connected touchscreen PCs. It consists of two applications — **HmiStudio** (the designer/editor) and **HmiRuntime** (the kiosk runtime) — that share a common data model and rendering engine.

### Design Principles (Non-Negotiable)

1. **Core is zero-dependency**: `Hmi.Core` references nothing except .NET BCL — no WPF, no HslCommunication, no third-party libraries. This ensures the domain logic is UI-agnostic and fully testable without a PLC.
2. **Widget is data, not a control**: Widgets are plain C# data objects. Both Designer and Runtime consume `Widget` data through a shared `IScreenRenderer`. The only difference: Designer wraps rendered elements with selection adorners/handles. This means "what you see is what you get" is guaranteed, and there is only one rendering code path to maintain.
3. **Failure isolation**: A single tag's communication failure must not affect other tags or freeze the UI. Every `TagValue` carries a `Quality` enum (`Good`/`Bad`/`CommError`/`Uncertain`/`OutOfService`) that propagates downstream — exceptions are never used to signal read failures.
4. **Offline-first**: All development, demonstration, and testing must work without a PLC using the SimDriver.

### Project Dependency Graph

```
Hmi.Core  (net8.0, zero deps — domain models + contracts)
  ↑
  ├── Hmi.Controls  (net8.0-windows10.0.19041, WPF — renders Widget → FrameworkElement; charts are hand-drawn, no charting package)
  ├── Hmi.Drivers   (net8.0-windows, HslCommunication + NLog — SimDriver + real PLC drivers: 7 brands)
  ├── Hmi.Engine    (net8.0-windows, NLog — polling engine, tag cache, alarms, trends)
  │     └── also references: Hmi.Drivers (仅 SimSceneManager 用 SimDriver 做离线仿真)
  ├── Hmi.Storage   (net8.0, SqlSugarCore + Microsoft.Data.Sqlite — project save/load, data recording)
  ├── Hmi.Scripting (net8.0-windows10.0.19041, Roslyn + AvalonEdit — C# scripting)
  ├── Hmi.Agent     (net8.0, zero deps — AI natural-language widget generation)
  ├── Hmi.ProjectGeneration (net8.0-windows10.0.19041, WPF — PLC CSV → Project → .hproj)
  │     └── also references: Hmi.Controls, Hmi.Storage
  └── Hmi.Tests     (net8.0-windows10.0.19041, xUnit — unit & integration tests)
          ↑
          └── also references: Hmi.Storage, Hmi.Engine, Hmi.Drivers, Hmi.ProjectGeneration, Hmi.Studio, Hmi.Runtime

Hmi.Automation (net8.0-windows10.0.19041, ASP.NET Core shared framework + ModelContextProtocol — MCP tool implementations)
  → consumed by: Hmi.Mcp, tools/Hmi.Cli, Hmi.Studio, Hmi.Runtime
Hmi.Mcp      (Exe — MCP server entry: --offline read-only / --http-bridge)
tools/Hmi.Cli (Exe `hmi.exe` — info/check/layout/render/studio/runtime/status)
tools/Hmi.ProjectDoctor (Exe — legacy format inspect/fix/prompt)
tools/Hmi.ProjectImporter (Exe — PLC CSV → project; NOT in Hmi.slnx)

Hmi.Runtime  (net8.0-windows10.0.19041 WinExe, Prism.Wpf — kiosk runtime app)
  → depends on: Core, Controls, Engine, Scripting, Storage, Drivers
Hmi.Studio   (net8.0-windows10.0.19041 WinExe, Prism.Wpf + AvalonDock — designer/editor app)
  → depends on: Agent, Core, Controls, Engine, ProjectGeneration, Scripting, Storage
```

Key point: `Hmi.Studio` does not reference the PLC drivers at all. `Hmi.Runtime` and `Hmi.Engine` do reference `Hmi.Drivers`, but only at the composition root or for simulation: `Hmi.Runtime/App.xaml.cs` registers the interface implementations (`IDeviceDriverFactory` → `Hmi.Drivers.DefaultDriverFactory`, `IShModbusProService` → `Hmi.Drivers.ShModbusProService`), while all business code depends solely on `Hmi.Core` contracts (`IDeviceDriver`); `Hmi.Engine` touches concrete drivers only through `SimSceneManager` (offline simulation). Real PLC drivers (`HmiPlcFactory` + `HslDeviceDriver`) live inside `Hmi.Drivers` alongside the `SimDriver`.

### Layer-by-Layer Breakdown

#### Hmi.Core — Domain Model & Contracts (~74 files)

The foundation. **Must never add external dependencies.** Contains:

- **Contracts**: `IDeviceDriver` (the central driver abstraction), `TagValue`/`TagRef` (read results and address references with quality), `DriverCapabilities` (declares batch/block/subscription support).
- **Domain Models**: `Project` (root aggregate: Devices, Tags, Screens, Alarms, Recipes, Users, RuntimeSettings), `Screen` (widgets list + resolution), `Widget` (type, bounds, properties, bindings), `Tag` (device binding, address, data type, scan class, linear transform), `DeviceConfig` (connection parameters), `AlarmDef`, `RecipeGroup`, `User` (PBKDF2 auth, permissions flags).
- **Geometry Primitives**: `PointD`, `SizeD`, `RectD`, `ColorArgb` — device-independent types that avoid WPF dependencies. The renderer in `Hmi.Controls` maps these to WPF types.
- **Enums**: `DataType` (Bool..String), `PlcType` (XinJE/Inovance/MelsecFx3u/MelsecFx5u/Panasonic/Siemens/ModbusTcp), `AccessMode`, `ScanClass` (Fast=100ms / Normal=200ms / Slow=500ms / Event=0ms), `Quality`.
- **Data Contracts**: `IDataRecordRepository` — repository interface for alarm history, sample records, and audit logs.
- **I18n**: `ResourceManager` — JSON key-value multi-language with concurrent access support.

#### Hmi.Engine — Runtime Engine (~18 files)

The "brain" of the runtime. Runs on `net8.0-windows` with NLog as an external dependency, and references `Hmi.Drivers` **only** for the offline simulation scene manager (`SimSceneManager` → `SimDriver`) — all polling logic programs against `Hmi.Core`'s `IDeviceDriver`. Key components:

- **`PollEngine`**: Groups tags by device + scan class into `ScanGroup` instances. Each group gets an independent `PeriodicTimer` loop. Results flow into `TagCache` (which implements `INotifyPropertyChanged` for WPF binding) and are published through a `System.Threading.Channels<BatchUpdate>` pipeline — this producer/consumer model feeds trend buffers and alarm evaluators without coupling.
- **`TagCache`**: In-memory store mapping tag name → current value. Updates trigger property change notifications. The cache is the single source of truth during a runtime session.
- **`DeviceManager`**: DI-managed factory. `GetOrCreate(DeviceConfig)` returns a cached `IDeviceDriver` instance. Handles connection lifecycle and reconnection state machine.
- **`ScanGroup`**: A data class grouping tags that share the same device and scan rate, with the list of `TagRef` for batch reads.
- **`AlarmEvaluator`**: Subscribes to the `BatchUpdate` channel, evaluates alarm conditions (comparison operators against thresholds), pushes triggered alarms to a real-time queue and persists them via `IDataRecordRepository`.
- **`TrendBuffer`**: Circular buffer for in-memory real-time trend data. Feeds the hand-drawn WPF chart (`TrendPlot`) for real-time display, and is flushed to SQLite every 5 s as the source of the historical chart.

#### Hmi.Drivers — SimDriver + Real PLC Drivers (~10 files)

- **`SimDriver`** (offline simulation): Implements `IDeviceDriver`. Has an internal value repository with five configurable behaviors per tag: Fixed, RandomWalk, Increment, Toggle, Sine. Supports cross-tag linked evaluation (e.g., Tag C = Tag A + Tag B). Used for development, demos, and unit testing — no PLC required.
- **`HmiPlcFactory`**: Static factory. `Create(DeviceConfig)` returns `IReadWriteNet` from HslCommunication. Adding a new PLC brand requires only: (1) add enum entry, (2) add a `switch` case in the factory. No changes needed in engine or UI layers. Inovance is split by an **explicit protocol field** (`DeviceConfig.InovanceProtocol`): `InovanceEasyNet` (Easy native, port 12939, UB/UW AutoShop addresses) or `InovanceTcpNet` (Modbus, port 502). The factory never rewrites the port or silently falls back to Modbus; conflicts/unknown values throw a device-scoped error from `InovanceProtocolResolver` (legacy `Options["Series"]="Easy"` is still recognized).
- **`HslDeviceDriver`**: Adapter wrapping `IReadWriteNet` → `IDeviceDriver`. Translates `DataType` enums to typed HslCommunication read/write calls. Each read/write is wrapped in try/catch with quality bits set on failure — a failed tag does not crash the batch. Supported PLC types: XinJE (XD/XDH/XDE), Inovance (Easy native 12939 / Modbus TCP 502), Mitsubishi FX3U (A1E), FX5U (MC), Panasonic (Mewtocol), Siemens S7-1200/1500, Modbus TCP.

#### Hmi.Storage — Persistence (~8 files)

- **`IProjectService` / `ProjectService`**: Dual-mode save/load. Development mode: project saved as a folder of JSON files (Git-diffable). Distribution mode: zipped into a single `.hproj` file. Supports `schemaVersion` migration pipeline for forward/backward compatibility.
- **`SqlSugarRecordRepository`** (implements `IDataRecordRepository`): CRUD for structured data via SqlSugar ORM on SQLite. Handles alarm history, trend samples, event/audit logs. Swapping to SQL Server or MySQL requires only a connection string change.

#### Hmi.Controls — Rendering Engine (~36 files)

- **`IScreenRenderer`**: Interface with `Render(Widget, designMode)` → WPF `FrameworkElement`. Both Studio and Runtime consume this.
- **`WidgetRegistry`**: Maps widget type strings (e.g., "Button", "Lamp") to `WidgetSchema` (property definitions + default bindings) and a renderer factory. The Studio property panel and Runtime renderer both query this registry.
- **`ScreenRenderer`**: Produces the full screen visual tree from a `Screen` model using `WidgetRegistry`. In design mode, wraps each widget in selection/scale adorners.
- **`WidgetTypes`**: Defines the widget type constants and their schemas. Trend and pie charts are hand-drawn WPF (`TrendPlot` / `PiePlot`) — no charting package is referenced anywhere in the solution.
- **`FontAwesomeFonts`**: The **single entry point** for the bundled Font Awesome 7 fonts — used by the font-icon mode of Image/StateImage and by the toolbox glyphs. Do **not** build a `FontFamily` from a pack-URI string with the single-argument constructor: WPF treats the whole string as an *installed* family name, resolves nothing and silently falls back to Arial, so PUA codepoints come out as blank boxes. Use the two-argument form (`new FontFamily(new Uri(FolderUri), "./<file>.otf#<family>")`, which this class implements) and ask `HasGlyph`/`FirstStyleWith` before picking a style. The `IconGlyph` table is guarded by tests: every constant must exist in at least one bundled font, and every widget's toolbox `IconKey` must resolve in Solid.

#### Hmi.ProjectGeneration — Batch Project Generation

The shared generation library used by both the `Hmi.ProjectImporter` CLI and Studio MCP. It owns the PLC CSV → tags → alarms/recipes → screens pipeline and saves through `Hmi.Storage.ProjectService`, so `.hproj` packaging never has a second implementation.

- **`ProjectGenerationService`**: Single entry point. Accepts a config path plus optional output/package/checklist overrides, and returns the generated `Project` with a `GenerationSummary`.
- **`ImportOptions` / `AddressMapOptions`**: Per-project configuration (PLC CSV, device protocol/port, output paths, axes, IO comments, profile).
- **`Services/*`**: `CsvTagImporter` (array/alarm expansion + address mapping), `ScreenBuilder`, `AlarmRecipeBuilder`, `ChecklistWriter`, `BinaryTextExtractor`.
- **`Profiles/*`**: `IProjectGenerationProfile` isolates layout/alarm/critical-scan rules. `VietnamScrewProfile` wraps the existing 21-screen layout (16 content screens + 3 middle nav rails + 1 shared top status bar); new project types add config or a profile inside this same library — not a new C# project.
- **CLI**: `tools/Hmi.ProjectImporter` is now a thin shell; `--config`, `--package`, `--dry-run`, `--extract-text` behavior is preserved.

#### Hmi.Studio — Designer Application (~73 files + XAML)

The editor app. WPF with **Prism.Wpf + Prism.DryIoc** for MVVM infrastructure. Key characteristics:

- **Shell**: Uses Prism Regions to compose dockable panels (toolbox, property grid, project tree, output window). Uses `Dirkster.AvalonDock` for docking layout. The custom Canvas (drag/drop, selection, resize) does NOT use Prism Regions — it's a standalone WPF panel.
- **ViewModel convention**: ViewModels use `BindableBase` (Prism) as base class, with `CommunityToolkit.Mvvm` source generators (`[ObservableProperty]`, `[RelayCommand]`) to reduce boilerplate.
- **Cross-module communication**: `IEventAggregator` for loose coupling between panels. `IDialogService` for modal dialogs (login, numeric input, confirmations).
- **Undo/Redo**: Command pattern with an operation stack on the widget tree.
- **Automation (MCP)**: The embedded Studio MCP endpoint exposes read tools plus write tools such as `add_widget` / `update_widget` / `save_project`, and project lifecycle tools `new_project` / `open_project` / `generate_project_from_config`. The batch generation tool calls the shared `Hmi.ProjectGeneration` library; do not build a second generation path in Studio.
- **Future modules**: All features register as `IModule` via `ModuleCatalog`, even built-in ones — this allows hot-plugging of driver packs, widget packs, or industry-specific plugin modules later.

#### Hmi.Runtime — Kiosk Application (~28 files + XAML)

The full-screen touch runtime. WPF with Prism. Loads a project → connects drivers via DI → starts the polling engine → renders screens through `IScreenRenderer`. Key features:

- **Kiosk mode**: Full-screen, auto-launch, no window chrome, touch-optimized, soft keyboard for input.
- **Adaptive scaling**: Renders at design resolution (`Project.BaseResolution`, default **1024×768**; `Screen` 同样默认 1024×768，可逐画面覆盖) inside a `Viewbox` (`Stretch=Uniform`, `StretchDirection=Both`). `ScreenHost`/`DesignRoot` keep the design size, so screenshots and automation coordinates stay in design pixels; popups live in the same `DesignRoot` and scale with the picture, while the floating numeric keypad stays 1:1 in window coordinates. Non-matching aspect ratios letterbox with the theme background — no scrollbars.
- **Screen navigation**: Widget-level navigation buttons trigger screen switches. Prism Navigation is NOT used for screen transitions — this is custom widget-driven navigation.
- **Reconnection overlay**: When a device goes offline, a semi-transparent "communication interrupted" overlay appears; automatic background reconnection.

#### Hmi.Tests — Test Suite (132 files)

xUnit tests organized by layer:

| Test File | Covers |
|-----------|--------|
| `CoreModelTests.cs` | Model serialization round-trips, default quality=Bad |
| `StorageTests.cs` | Empty project save→folder→.hproj→reload, object graph equality |
| `EngineTests.cs` | PollEngine scheduling, TagCache updates, ScanGroup partitioning |
| `AlarmTests.cs` | Alarm condition evaluation, triggering, acknowledgment |
| `UserI18nTests.cs` | PBKDF2 auth, permission checks, language switching |
| `M1_IntegrationTests.cs` | End-to-end: project load → SimDriver connect → poll → verify values |
| `ProjectGenerationTests.cs` | Minimal CSV/config → dry-run → `.hproj` → reload; folder+package and profile/path resolution |

All tests use SimDriver (no real PLC required). Tests targeting storage use temporary file paths and clean up after completion.

### How Data Flows (Runtime)

```
PLC/Hardware
  → HslDeviceDriver.ReadBatchAsync(TagRef[])
    → TagValue[] (each with Quality flag)
      → DeviceManager
        → TagCache.Update(id, TagValue)  [sets Tag.Raw/Value/Quality, fires PropertyChanged]
          → WPF Binding on screen widgets (automatic UI refresh)
          → BatchUpdate published to Channel
            → AlarmEvaluator (check conditions → trigger/ack → SqlSugar persistence)
            → TrendBuffer (append sample → hand-drawn TrendPlot update; flushed to SQLite for the historical chart)
```

Write path is simpler: WPF widget click → ViewModel command → `DeviceManager.WriteAsync(address, value, type)` → `HslDeviceDriver.WriteAsync` → PLC hardware. Write failures set quality to `Bad` and do not crash the UI.

### Key Technology Choices

| Component | Choice | Target Framework |
|-----------|--------|-----------------|
| UI Framework | WPF only (no cross-platform plans) | `net8.0-windows10.0.19041` |
| MVVM | Prism.Wpf + Prism.DryIoc + CommunityToolkit.Mvvm | `net8.0-windows10.0.19041` |
| PLC Communication | HslCommunication v12.9.2 | `net8.0-windows` (Hmi.Drivers) |
| Logging | NLog v6.1.3 (file by date/level, optional DB target) | `net8.0` |
| ORM | SqlSugarCore v5.1.4 + Microsoft.Data.Sqlite | `net8.0` |
| Charts/Trends | Hand-drawn WPF (`TrendPlot` / `PiePlot` / `HistoryChart`) — no package | `net8.0-windows10.0.19041` |
| Studio Docking | Dirkster.AvalonDock v4.72.1 | `net8.0-windows10.0.19041` |
| Testing | xUnit v2.5.3 + coverlet | `net8.0` |
| DI Container | Prism.DryIoc (wraps DryIoc) | via Prism |

### Development Milestones

The project originally followed an M0→M4 milestone plan (`执行计划_M0-M4.md`), which was **deleted on 2026-09-02 as obsolete** — its dates, project list, and control counts no longer matched reality, and the milestone cadence had been replaced by feature-driven iteration.

Current status (verified 2026-09-02): **M0–M3 are substantially complete**, M4 is partial.

- **M0** (Foundation): Core models, storage, SimDriver, integration tests — done.
- **M1** (MVP): Engine, HSL drivers (7 PLC brands), Studio canvas/drag/property panel, Runtime rendering — done, **53** controls registered today (plan said 20/42).
- **M2** (Data): Alarms, trends, data recording, recipes — done.
- **M3** (Experience): User permissions, multi-language, offline simulation UI (`SimSceneDialog`), Kiosk deployment (`KioskLockService`) — done.
- **M4** (Polish): Excel export, in-app help, and the **5000-tag performance baseline** are done.
  Baseline (2026-09-22, `Hmi.Tests/PerformanceBaselineTests`, SimDriver in-memory): first cycle fills 5001 tags in 260 ms;
  steady state 175.4 ms per 200 ms scan cycle, 28,507 points/s, `TagCache.Snapshot()` 1.2 ms, 9 MB managed memory.
  Real PLCs will need block-read merging (`MergeGap`) for this tag count since the in-memory baseline already uses ~88% of the scan period.
- **Block-read merging** (fixed and measured against a real 信捷 internal-protocol endpoint on 127.0.0.1:502, 2026-09-22):
  - Correctness fixes that landed with it: `ExpandResults` decodes by **word offset** (it used to assume tight packing, so any
    address gap — e.g. the default `AddressMergeGap = 5` — returned *another register's value*); block length now covers
    multi-word members (Int32/Double); bit areas (X/Y/M) are merged separately and read via `ReadBool`; single-member
    "blocks" keep their own type instead of becoming `Raw`.
  - Protocol limits live in `Hmi.Core/PlcProtocolLimits.cs` (single source shared by driver + advisor): 信捷 120 words /
    1920 bits / 10000-address boundary; Modbus & Inovance 120 registers; others fall back to `MaxBatchSize` (not protocol-verified).
    Driver/advisor call `PlcProtocolLimits.ForDevice(DeviceConfig)` so Inovance word order follows the explicit protocol
    (Easy native → DCBA per third-party protocol description, **not yet verified on a real PLC**; Modbus → CDAB).
  - Measured benefit, 1000 contiguous D tags: driver read time per cycle **165 ms → ~4 ms**, protocol requests **1000 → 9**.
    `MergeGap` must be ≥ the real address stride (stride 4 needs gap ≥ 5) or nothing merges.
  - `Hmi.Engine/ScanBudgetAdvisor` estimates requests/cycle-cost per device × scan class and drives the Studio variable-table
    hint (config-time only; runtime behaviour unchanged).
  - Real-machine tool: **`Hmi.PlcBench`** — in `Hmi.slnx`, but it only references the local `ShLib.dll` when `-p:ShLibPath=...`
    is supplied (empty default, so a clone builds fine and just loses the self-hosted `XinjieServer` mode).
    Modes: `probe`, `matrix`, `reliability`, `write-latency`; see its `--help`.
    `reliability` injects an outage (stop the self-hosted server, or a local TCP gate for external endpoints) and asserts
    failure isolation: writes return `false` (no exception), the first non-Good quality is `CommError`, `IsConnected` flips,
    and reconnection completes automatically after the line returns. `write-latency` compares write latency under read load
    vs idle and prints HSL lock-wait counters.
  - **Failure / recovery timing** (measured 2026-09-22):
    - Outage detection (line cut → first `CommError`) ≈ **`DeviceConfig.TimeoutMs` + 1.1 s** (3000 ms → 4.1 s;
      1000 ms → 2.1 s). `HmiPlcFactory` uses `TimeoutMs` for both connect and receive timeout; the driver also
      aborts the rest of a batch as `CommError` once a frame fails after ≥0.5 s (a bad address on a healthy link fails
      in milliseconds, so it can't trigger this). Socket-reset style outages (TCP gate) surface in ~0.5 s.
    - `MaxBatchFailures = 1` — one fully-failed batch declares the link down; reads then take the "not connected"
      fast path (≈0 ms) until `DeviceManager` reconnects.
    - Reconnect backoff 1/2/4/8 s, capped at **10 s** (`DeviceManager.MaxReconnectBackoffMs`); worst-case recovery after
      the line returns ≈ the current backoff.
    - Write latency under read load is *not* a scheduling problem: on the real endpoint max write latency was **0.20×** a
      read cycle with P95 identical to idle — no write-priority gate needed (HSL serializes frames fairly).
  - **Quality semantics**: a read that was sent but produced no usable data (down / timeout / no response / bad response)
    → `CommError`; a request never sent (unsupported data type, …) → `Bad`. During an outage the quality is `CommError`
    from the first failing frame (it used to drift `Bad → CommError` as the connected flag flipped).

Remaining work is tracked in `TODO.md` (§5 roadmap, items F01–F27; closed items are listed in that file's header).
Extending the control library via plugins is documented in `插件控件开发指南.md`.

### Adding New Features

**Adding a new PLC brand**: Add entry to `PlcType` enum in `Hmi.Core`, add `case` to `HmiPlcFactory.Create()` in `Hmi.Drivers`. No other changes needed.

**Adding a new widget type**: Add schema entry to `WidgetTypes` in `Hmi.Controls`, implement renderer factory in `WidgetRegistry`. Tests go in `Hmi.Tests`.

**Adding a new HMI feature** (e.g., recipe management): Add domain model in `Hmi.Core`, engine logic in `Hmi.Engine`, UI in `Hmi.Controls` (if it's a widget) or in `Hmi.Studio`/`Hmi.Runtime` as appropriate. Register via Prism `IModule`.
