# CODEBUDDY.md This file provides guidance to CodeBuddy when working with code in this repository.

## Commands

**Build the entire solution**
```bash
dotnet build
```
Builds all 11 projects. Run from the solution root. Non-WPF projects (Core/Engine/Storage/Agent/Demo/Tests) target `net8.0`; UI/driver projects (Controls/Runtime/Studio/Scripting/Drivers) target `net8.0-windows10.0.19041` or `net8.0-windows`.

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
  ├── Hmi.Controls  (net8.0-windows10.0.19041, WPF + LiveCharts2 — renders Widget → FrameworkElement)
  ├── Hmi.Drivers   (net8.0-windows, HslCommunication + NLog — SimDriver + real PLC drivers: 7 brands)
  ├── Hmi.Engine    (net8.0-windows, NLog — polling engine, tag cache, alarms, trends)
  ├── Hmi.Storage   (net8.0, SqlSugarCore + Microsoft.Data.Sqlite — project save/load, data recording)
  ├── Hmi.Scripting (net8.0-windows10.0.19041, Roslyn + AvalonEdit — C# scripting)
  ├── Hmi.Agent     (net8.0, zero deps — AI natural-language widget generation)
  └── Hmi.Tests     (net8.0-windows, xUnit — unit & integration tests)
          ↑
          └── also references: Hmi.Storage, Hmi.Engine, Hmi.Drivers

Hmi.Runtime  (net8.0-windows10.0.19041 WinExe, Prism.Wpf — kiosk runtime app)
  → depends on: Core, Controls, Engine, Scripting, Storage, Drivers
Hmi.Studio   (net8.0-windows10.0.19041 WinExe, Prism.Wpf + AvalonDock — designer/editor app)
  → depends on: Agent, Core, Controls, Engine, Scripting, Storage
```

Key point: `Hmi.Runtime` and `Hmi.Studio` do NOT directly reference the PLC drivers. Drivers are loaded via DI based on the project's device configuration; the engine only programs against `IDeviceDriver`. The real PLC drivers (`HmiPlcFactory` + `HslDeviceDriver`) live inside `Hmi.Drivers` alongside the `SimDriver`.

### Layer-by-Layer Breakdown

#### Hmi.Core — Domain Model & Contracts (24 files)

The foundation. **Must never add external dependencies.** Contains:

- **Contracts**: `IDeviceDriver` (the central driver abstraction), `TagValue`/`TagRef` (read results and address references with quality), `DriverCapabilities` (declares batch/block/subscription support).
- **Domain Models**: `Project` (root aggregate: Devices, Tags, Screens, Alarms, Recipes, Users, RuntimeSettings), `Screen` (widgets list + resolution), `Widget` (type, bounds, properties, bindings), `Tag` (device binding, address, data type, scan class, linear transform), `DeviceConfig` (connection parameters), `AlarmDef`, `RecipeGroup`, `User` (PBKDF2 auth, permissions flags).
- **Geometry Primitives**: `PointD`, `SizeD`, `RectD`, `ColorArgb` — device-independent types that avoid WPF dependencies. The renderer in `Hmi.Controls` maps these to WPF types.
- **Enums**: `DataType` (Bool..String), `PlcType` (XinJE/Inovance/MelsecFx3u/MelsecFx5u/Panasonic/Siemens/ModbusTcp), `AccessMode`, `ScanClass` (Fast=100ms / Normal=200ms / Slow=500ms / Event=0ms), `Quality`.
- **Data Contracts**: `IDataRecordRepository` — repository interface for alarm history, sample records, and audit logs.
- **I18n**: `ResourceManager` — JSON key-value multi-language with concurrent access support.

#### Hmi.Engine — Runtime Engine (6 files)

The "brain" of the runtime. Runs on `net8.0` with only NLog as an external dependency. Key components:

- **`PollEngine`**: Groups tags by device + scan class into `ScanGroup` instances. Each group gets an independent `PeriodicTimer` loop. Results flow into `TagCache` (which implements `INotifyPropertyChanged` for WPF binding) and are published through a `System.Threading.Channels<BatchUpdate>` pipeline — this producer/consumer model feeds trend buffers and alarm evaluators without coupling.
- **`TagCache`**: In-memory store mapping tag name → current value. Updates trigger property change notifications. The cache is the single source of truth during a runtime session.
- **`DeviceManager`**: DI-managed factory. `GetOrCreate(DeviceConfig)` returns a cached `IDeviceDriver` instance. Handles connection lifecycle and reconnection state machine.
- **`ScanGroup`**: A data class grouping tags that share the same device and scan rate, with the list of `TagRef` for batch reads.
- **`AlarmEvaluator`**: Subscribes to the `BatchUpdate` channel, evaluates alarm conditions (comparison operators against thresholds), pushes triggered alarms to a real-time queue and persists them via `IDataRecordRepository`.
- **`TrendBuffer`**: Circular buffer for in-memory real-time trend data. Feeds LiveCharts2 series for real-time curve display.

#### Hmi.Drivers — SimDriver + Real PLC Drivers (3 files)

- **`SimDriver`** (offline simulation): Implements `IDeviceDriver`. Has an internal value repository with five configurable behaviors per tag: Fixed, RandomWalk, Increment, Toggle, Sine. Supports cross-tag linked evaluation (e.g., Tag C = Tag A + Tag B). Used for development, demos, and unit testing — no PLC required.
- **`HmiPlcFactory`**: Static factory. `Create(PlcType, config)` returns `IReadWriteNet` from HslCommunication. Adding a new PLC brand requires only: (1) add enum entry, (2) add a `switch` case in the factory. No changes needed in engine or UI layers.
- **`HslDeviceDriver`**: Adapter wrapping `IReadWriteNet` → `IDeviceDriver`. Translates `DataType` enums to typed HslCommunication read/write calls. Each read/write is wrapped in try/catch with quality bits set on failure — a failed tag does not crash the batch. Supported PLC types: XinJE (XD/XDH/XDE), Inovance (H3U/H5U via Modbus TCP), Mitsubishi FX3U (A1E), FX5U (MC), Panasonic (Mewtocol), Siemens S7-1200/1500, Modbus TCP.

#### Hmi.Storage — Persistence (3 files)

- **`IProjectService` / `ProjectService`**: Dual-mode save/load. Development mode: project saved as a folder of JSON files (Git-diffable). Distribution mode: zipped into a single `.hproj` file. Supports `schemaVersion` migration pipeline for forward/backward compatibility.
- **`SqlSugarRecordRepository`** (implements `IDataRecordRepository`): CRUD for structured data via SqlSugar ORM on SQLite. Handles alarm history, trend samples, event/audit logs. Swapping to SQL Server or MySQL requires only a connection string change.

#### Hmi.Controls — Rendering Engine (4 files)

- **`IScreenRenderer`**: Interface with `Render(Widget, designMode)` → WPF `FrameworkElement`. Both Studio and Runtime consume this.
- **`WidgetRegistry`**: Maps widget type strings (e.g., "Button", "Lamp") to `WidgetSchema` (property definitions + default bindings) and a renderer factory. The Studio property panel and Runtime renderer both query this registry.
- **`ScreenRenderer`**: Produces the full screen visual tree from a `Screen` model using `WidgetRegistry`. In design mode, wraps each widget in selection/scale adorners.
- **`WidgetTypes`**: Defines the widget type constants and their schemas. Uses LiveCharts2 (`LiveChartsCore.SkiaSharpView.Wpf`) for trend curve controls.

#### Hmi.Studio — Designer Application (3 files + XAML)

The editor app. WPF with **Prism.Wpf + Prism.DryIoc** for MVVM infrastructure. Key characteristics:

- **Shell**: Uses Prism Regions to compose dockable panels (toolbox, property grid, project tree, output window). Uses `Dirkster.AvalonDock` for docking layout. The custom Canvas (drag/drop, selection, resize) does NOT use Prism Regions — it's a standalone WPF panel.
- **ViewModel convention**: ViewModels use `BindableBase` (Prism) as base class, with `CommunityToolkit.Mvvm` source generators (`[ObservableProperty]`, `[RelayCommand]`) to reduce boilerplate.
- **Cross-module communication**: `IEventAggregator` for loose coupling between panels. `IDialogService` for modal dialogs (login, numeric input, confirmations).
- **Undo/Redo**: Command pattern with an operation stack on the widget tree.
- **Future modules**: All features register as `IModule` via `ModuleCatalog`, even built-in ones — this allows hot-plugging of driver packs, widget packs, or industry-specific plugin modules later.

#### Hmi.Runtime — Kiosk Application (3 files + XAML)

The full-screen touch runtime. WPF with Prism. Loads a project → connects drivers via DI → starts the polling engine → renders screens through `IScreenRenderer`. Key features:

- **Kiosk mode**: Full-screen, auto-launch, no window chrome, touch-optimized, soft keyboard for input.
- **Adaptive scaling**: Renders at design resolution (`Project.BaseResolution`, default **1024×768**; `Screen` 同样默认 1024×768，可逐画面覆盖), uses `Viewbox`/`LayoutTransform` to fit the actual display.
- **Screen navigation**: Widget-level navigation buttons trigger screen switches. Prism Navigation is NOT used for screen transitions — this is custom widget-driven navigation.
- **Reconnection overlay**: When a device goes offline, a semi-transparent "communication interrupted" overlay appears; automatic background reconnection.

#### Hmi.Tests — Test Suite (6 files)

xUnit tests organized by layer:

| Test File | Covers |
|-----------|--------|
| `CoreModelTests.cs` | Model serialization round-trips, default quality=Bad |
| `StorageTests.cs` | Empty project save→folder→.hproj→reload, object graph equality |
| `EngineTests.cs` | PollEngine scheduling, TagCache updates, ScanGroup partitioning |
| `AlarmTests.cs` | Alarm condition evaluation, triggering, acknowledgment |
| `UserI18nTests.cs` | PBKDF2 auth, permission checks, language switching |
| `M1_IntegrationTests.cs` | End-to-end: project load → SimDriver connect → poll → verify values |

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
            → TrendBuffer (append sample → LiveCharts2 series update)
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
| Charts/Trends | LiveCharts2 (LiveChartsCore.SkiaSharpView.Wpf) | `net8.0-windows10.0.19041` |
| Studio Docking | Dirkster.AvalonDock v4.72.1 | `net8.0-windows10.0.19041` |
| Testing | xUnit v2.5.3 + coverlet | `net8.0` |
| DI Container | Prism.DryIoc (wraps DryIoc) | via Prism |

### Development Milestones

The project originally followed an M0→M4 milestone plan (`执行计划_M0-M4.md`), which was **deleted on 2026-09-02 as obsolete** — its dates, project list, and control counts no longer matched reality, and the milestone cadence had been replaced by feature-driven iteration.

Current status (verified 2026-09-02): **M0–M3 are substantially complete**, M4 is partial.

- **M0** (Foundation): Core models, storage, SimDriver, integration tests — done.
- **M1** (MVP): Engine, HSL drivers (7 PLC brands), Studio canvas/drag/property panel, Runtime rendering — done, ~51 controls registered (plan said 20/42).
- **M2** (Data): Alarms, trends, data recording, recipes — done.
- **M3** (Experience): User permissions, multi-language, offline simulation UI (`SimSceneDialog`), Kiosk deployment (`KioskLockService`) — done.
- **M4** (Polish): Excel export and in-app help done; **5000-tag performance baseline not yet done**.

Remaining work is tracked in `TODO.md` (§6 roadmap, items F01–F27; e.g. F16 performance = M4-1).
Extending the control library via plugins is documented in `插件控件开发指南.md`.

### Adding New Features

**Adding a new PLC brand**: Add entry to `PlcType` enum in `Hmi.Core`, add `case` to `HmiPlcFactory.Create()` in `Hmi.Drivers`. No other changes needed.

**Adding a new widget type**: Add schema entry to `WidgetTypes` in `Hmi.Controls`, implement renderer factory in `WidgetRegistry`. Tests go in `Hmi.Tests`.

**Adding a new HMI feature** (e.g., recipe management): Add domain model in `Hmi.Core`, engine logic in `Hmi.Engine`, UI in `Hmi.Controls` (if it's a widget) or in `Hmi.Studio`/`Hmi.Runtime` as appropriate. Register via Prism `IModule`.
