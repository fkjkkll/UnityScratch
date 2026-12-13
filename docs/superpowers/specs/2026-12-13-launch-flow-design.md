# 单机启动流程设计（Boot 场景方案）

日期：2026-12-13
状态：已与用户确认方案 A（Boot 场景 + 显式异步启动流水线）

## 1. 背景与目标

项目已有三块可用的基础件，但缺少把它们串起来的启动流程：

- `BaseFramework.Module.ModuleRepository`：静态模块仓库，按具体类型注册，支持 `IModule` / `IUpdatableModule` / `ILateUpdatableModule`。
- `BaseFramework.Module` 的帧驱动由 `GameLogic.Logic.ModuleDriver.ModuleRepositoryDriver` 提供（跨场景单例、`DontDestroyOnLoad`）。
- `GameConfig.ConfigModule`：`IModule`，`InitializeAsync(ResourcePackage)` 从 YooAsset 的 `config` 标签读取 TextAsset 并构造 Luban `Tables`。
- `TempMono` 里有一份可运行但没有结构的 YooAsset 初始化示例。

项目定位是单机游戏，首发资源全部内置（离线模式），但启动流程要分层，未来插入补丁/DLC 检查时不需要重写。

本期目标：一条可运行、可观测、可重试的启动链路：

```
Boot 场景 → 初始化资源包 → 加载配置表 → 注册模块/创建常驻驱动器 → 加载占位场景
```

## 2. 非目标

- 不做主菜单、存档、设置、音频、UI 框架（用户明确本期只要启动框架）。
- 不做补丁/DLC/热更，只在流水线里预留扩展点。
- 不改造 `SampleScene` 与 `TempMono` 演示；不改动现有 43 个 EditMode 测试的行为。
- 不做 PlayMode 自动化测试（等真实首屏替代占位场景时再补）。

## 3. 方案选择

- **方案 A（采用）：Boot 场景 + 显式异步启动流水线。** 入口显式、可断点、失败可重试，与现有模块仓库/配置模块同构。
- 方案 B（否决）：`RuntimeInitializeOnLoadMethod` 无场景自动启动。启动隐式、排查不便，编辑器域重载状态清理更复杂。
- 方案 C（否决）：把启动逻辑直接挂在 `SampleScene`/`TempMono` 上。启动与演示场景耦合，换场景还要再搬一次。

## 4. 场景与目录

| 路径 | 内容 |
| --- | --- |
| `Assets/Scenes/Boot.unity` | Build Settings 第 0 个。根节点 `[Boot]`，挂 `GameBootstrap`；子节点 `BootScreen`（Overlay Canvas）：阶段文本、进度条、失败时的错误文本与“重试”按钮。不需要相机。 |
| `Assets/Scenes/Placeholder.unity` | Build Settings 第 1 个。空场景 + 一台相机 + 一块 uGUI Text，显示“启动完成”、包版本、`Tables.TbItem` 行数、总耗时。只作验收占位，后续替换为真实首屏。 |
| `Assets/Scripts/GameLogic/Launch/GameBootstrap.cs` | 启动唯一入口：阶段编排、进度展示、错误处理与重试。 |
| `Assets/Scripts/GameLogic/Launch/AssetService.cs` | YooAsset 封装（静态风格，与 `ModuleRepository` 一致）：编辑器模拟模式 / 真机离线模式的初始化、版本与 manifest 加载。 |
| `Assets/Scripts/GameLogic/Launch/BootPhase.cs` | 启动阶段枚举：`InitializingAssets`、`LoadingConfig`、`CreatingModules`、`LoadingScene`。 |

用 uGUI（legacy `Text`），不引入 TextMeshPro 字体资源依赖。

## 5. 启动时序

`GameBootstrap.Start()` 为 `async UniTaskVoid`，按阶段串行执行，每阶段向 `BootScreen` 推送文案，并在 `Debug.Log` 打 `[Boot]` 前缀：

1. **InitializingAssets**：`AssetService.InitializeAsync(DefaultPackageName, progress)`。幂等：已初始化则直接返回。
2. **LoadingConfig**：`if (_config == null) _config = new ConfigModule();`；`if (!_config.IsLoaded) await _config.InitializeAsync(AssetService.Package, onFileLoaded)`。`onFileLoaded` 用于显示“加载配置表 (n/N)”。
3. **CreatingModules**：`if (!ModuleRepository.TryGet<ConfigModule>(out _)) ModuleRepository.Register(_config);` 然后创建常驻驱动器：`new GameObject("[ModuleRepository]")` + `AddComponent<ModuleRepositoryDriver>()`（驱动器自身 `DontDestroyOnLoad`，重复实例会自毁）。
4. **LoadingScene**：`await SceneManager.LoadSceneAsync("Placeholder", LoadSceneMode.Single)`。Boot 场景连同 `GameBootstrap` 一起卸载；驱动器常驻。
5. 结束：打印各阶段耗时与总耗时。注意场景加载完成后 `BootScreen` 等 Boot 场景对象已被销毁，后续只允许使用局部变量或静态数据打日志，不得再访问场景对象。

### 失败与重试

- 每个阶段用 `try/catch` 包裹；失败时记录 `BootPhase` + 异常，`BootScreen` 显示可读错误，并出现“重试”按钮。
- 重试执行同一个 `RunAsync()`：`AssetService` 幂等、`ConfigModule` 用 `IsLoaded` 跳过、注册前 `TryGet` 去重、场景加载用 `_sceneLoaded` 标志防止重复。
- 不做自动重试，避免死循环；错误详情同时进 Console。
- 退出/取消：`GameBootstrap` 持有 `CancellationTokenSource`，`OnDestroy` 取消；取消导致的 `OperationCanceledException` 只记录不弹错误。

## 6. AssetService

```csharp
public static class AssetService
{
    public const string DefaultPackageName = "DefaultPackage";

    public static ResourcePackage Package { get; private set; }
    public static bool IsReady { get; }   // 包、版本、manifest 都就绪

    public static UniTask<ResourcePackage> InitializeAsync(
        string packageName = DefaultPackageName,
        IProgress<float> progress = null);
}
```

初始化流程：

1. `YooAssets.Initialize()`（未初始化时）。
2. `YooAssets.TryGetPackage`，找不到则 `CreatePackage`。
3. 若 `IsReady` 直接返回。
4. 按平台选择初始化参数：
   - 编辑器（`#if UNITY_EDITOR`）：先 `EditorSimulateBuildInvoker.Build(packageName, (int)EBundleType.VirtualAssetBundle)`，用返回的 `PackageRootDirectory` 构造
     `new EditorSimulateModeOptions { EditorFileSystemParameters = FileSystemParameters.CreateDefaultEditorFileSystemParameters(packageRoot) }`。
   - 真机 / 非编辑器：`new OfflinePlayModeOptions { BuiltinFileSystemParameters = FileSystemParameters.CreateDefaultBuiltinFileSystemParameters() }`。
5. `await package.InitializePackageAsync(options)`，校验 `Status == EOperationStatus.Succeeded`，失败抛带 `Error` 的异常。
6. `await package.RequestPackageVersionAsync()`，校验状态，取 `PackageVersion`。
7. `await package.LoadPackageManifestAsync(new LoadPackageManifestOptions(version, 60))`，校验状态。
8. 记录 `Package`、置 `IsReady`，返回。

其他约定：

- `[RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]` 重置静态状态，兼容关闭 Domain Reload 的播放会话。
- 编辑器下每次 Play 都会跑一次模拟构建；当前 collector 只有 `Vfx` 与 `Config` 两组，成本可控。“collector 未变则跳过构建”的缓存留作后续优化，不进本期。

## 7. ConfigModule 变更

只加一个可选进度回调，不改变既有行为：

```csharp
public async UniTask InitializeAsync(ResourcePackage package, Action<int, int> onFileLoaded = null)
```

- 每加载完一个 TextAsset 调用 `onFileLoaded?.Invoke(loadedCount, infos.Length)`。
- `BuildTables` 与现有测试（`Assets/Tests/GameConfig/ConfigTableTests.cs`）不受影响。

业务访问约定：通过 `ConfigModule.Instance.Tables.TbItem` 读取（与公司项目一致）；`Tables` 在 `InitializeAsync` 成功时才有值，未加载时访问会抛异常，用于尽早暴露启动流程缺失。`Dispose` 会释放资源并清空实例内的表引用。

## 8. 编辑器体验

- `Boot.unity` 是正式启动场景（Build Settings 第 0 个）；从 Boot 场景按 Play 即执行完整启动流程，不提供额外编辑器菜单。
- 从其他场景按 Play 不会走启动流程，这是方案 A 的已知取舍。
- `Tools/Scenes/Scene Launcher` 窗口（独立工具）用于快速打开场景列表。

## 9. 日志与可观测

- 统一前缀 `[Boot]`，示例：
  - `[Boot] assets initialized in 1234ms (version=..., package=DefaultPackage)`
  - `[Boot] config loaded 6 files in 12ms (TbItem=3)`
  - `[Boot] scene 'Placeholder' loaded, total 1567ms`
- 失败日志包含阶段名与完整异常堆栈。

## 10. 测试与验收

手动验收：

1. 打开 `Assets/Scenes/Boot.unity` 按 Play：依次看到四个阶段文案，最终进入 `Placeholder`，屏幕显示包版本、`TbItem` 行数与总耗时。
2. 退出播放再进入一次：仍成功（验证静态状态重置与幂等）。
3. 失败路径：临时把 `AssetService` 的包名改成不存在的名字（或移除 Config 组），确认停在错误界面且“重试”可用；验收后还原。
4. 回归：`run_tests`（或 Test Runner）跑全部 EditMode 测试，43 项全绿。

验收标准：

- 启动链路可从 Boot 场景完整跑到 Placeholder，控制台无异常。
- 配置表可读：`ConfigModule.Instance.Tables.TbItem` 可用且行数正确。
- 失败可见、可重试；连续两次 Play 无残留状态。

## 11. 风险

- YooAsset 3.0-beta 的 API 可能随升级变动；`AssetService` 是唯一收口点，改动集中。
- 编辑器模拟构建在资源多时会拖慢 Play；先接受，后续按 collector 变更与否缓存。
- `Boot.unity` / `Placeholder.unity` 必须加入 Build Settings，否则 `SceneManager.LoadSceneAsync` 失败；首次创建场景时一并配置。
- 占位场景里的 uGUI Text 依赖内置 `UnityEngine.UI`，无需额外包。

## 12. 后续扩展点（不在本期）

- 在 `InitializingAssets` 之前插入“版本检查/补丁下载”阶段，切换 `HostPlayModeOptions`。
- 把 `Placeholder` 换成主菜单场景，再进玩法场景。
- 启动进度改为可配置的 Loading 界面，支持最小展示时长与淡入淡出。
