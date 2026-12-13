# 单机启动流程实施计划

日期：2026-12-13
依据：`docs/superpowers/specs/2026-12-13-launch-flow-design.md`

## 阶段 1：AssetService 与启动阶段

1. 新增 `Assets/Scripts/GameLogic/Launch/BootPhase.cs`：`InitializingAssets`、`LoadingConfig`、`CreatingModules`、`LoadingScene` 四个阶段枚举，供日志与 UI 使用。
2. 新增 `Assets/Scripts/GameLogic/Launch/AssetService.cs`（静态类，归入默认的 Assembly-CSharp）：
   - `DefaultPackageName = "DefaultPackage"`；`Package`；`IsReady`。
   - `InitializeAsync(string packageName = DefaultPackageName, IProgress<float> progress = null)`：`YooAssets.Initialize` → `TryGetPackage`/`CreatePackage` → 编辑器用 `EditorSimulateBuildInvoker.Build(packageName, (int)EBundleType.VirtualAssetBundle)` 的 `PackageRootDirectory` 构造 `EditorSimulateModeOptions`，真机用 `OfflinePlayModeOptions` + `CreateDefaultBuiltinFileSystemParameters()` → `InitializePackageAsync` → `RequestPackageVersionAsync` → `LoadPackageManifestAsync(new LoadPackageManifestOptions(version, 60))`。
   - 每一步校验 `EOperationStatus.Succeeded`，失败抛带 `Error` 的异常；成功记录版本与 manifest 后置 `IsReady`。
   - `[RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]` 重置静态状态，兼容关闭 Domain Reload。
3. 验证点：Unity 编译无错；编辑器里调用初始化能拿到 `IsReady == true`（阶段 5 一并验证）。

## 阶段 2：配置模块进度回调

1. 修改 `Assets/Config/Runtime/ConfigModule.cs`：`InitializeAsync(ResourcePackage package, Action<int, int> onFileLoaded = null)`，每加载完一个 TextAsset 调用 `onFileLoaded?.Invoke(loadedCount, infos.Length)`。
2. 不改变 `BuildTables`、`IsLoaded`、`Dispose` 的既有行为。
3. 验证点：`Assets/Tests/GameConfig/ConfigTableTests.cs` 不改动且全绿；`run_tests` 43 项通过。

## 阶段 3：Boot 场景与启动脚本

1. 新增 `Assets/Scripts/GameLogic/Launch/GameBootstrap.cs`：
   - 序列化字段：阶段文本、进度填充 `Image`、错误文本、重试 `Button`。
   - `Start()` 启动 `RunAsync()`；`RunAsync` 依次执行四个阶段并更新 UI 与 `[Boot]` 日志。
   - 配置：`_config = new ConfigModule()`；`IsLoaded` 时跳过加载；加载成功后再 `ModuleRepository.Register`（注册前 `TryGet` 去重）。
   - 常驻驱动器：`new GameObject("[ModuleRepository]")` + `ModuleRepositoryDriver`，重复实例交由其自毁逻辑处理。
   - 场景：`SceneManager.LoadSceneAsync("Placeholder", LoadSceneMode.Single)`，用 `_sceneLoaded` 防重复；加载完成后只用局部变量/静态数据写日志，不再访问 Boot 场景对象。
   - 失败：`try/catch` 记录阶段与异常，显示错误并启用重试；重试复用同一个 `RunAsync`，靠幂等保证安全；`CancellationTokenSource` 在 `OnDestroy` 取消。
2. 新增 `Assets/Scripts/GameLogic/Launch/BootReport.cs`：静态保存最近一次启动的包版本、`TbItem` 行数、总耗时，供占位场景展示。
3. 通过 Unity Editor 创建 `Assets/Scenes/Boot.unity`：
   - 根节点 `[Boot]` 挂 `GameBootstrap`。
   - `[BootScreen]`：Overlay `Canvas` + `CanvasScaler` + `GraphicRaycaster`，阶段 `Text`、错误 `Text`、进度条（`Image` 填充）、`Button`（默认隐藏）。
   - 用 `SerializedObject` 或编辑器 API 显式绑定 `GameBootstrap` 的引用字段，避免空引用。
   - 保存场景并加入 Build Settings 第 0 位。
4. 创建 `Assets/Scenes/Placeholder.unity`：
   - `Main Camera` + Overlay `Canvas` + `Text`，挂 `PlaceholderView`，`Start` 时从 `BootReport` 读取并显示包版本、`TbItem` 行数、总耗时。
   - 保存并加入 Build Settings 第 1 位。
5. 验证点：`EditorBuildSettings` 中两个场景顺序正确；场景内引用无丢失；`GameBootstrap` 字段在 Inspector 中齐全。

## 阶段 4：编辑器菜单

1. 新增 `Assets/Editor/PlayFromBootMenu.cs`（文件夹名 `Editor` 使其只进编辑器程序集）：
   - `[MenuItem("Tools/Launch/Play From Boot")]`：若有未保存修改先 `EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()`；打开 `Boot.unity` 后进入播放模式。
2. 验证点：菜单出现且点击后进入 Boot 场景播放；不引入运行时依赖。

## 阶段 5：验证与验收

1. 让 Unity 编译（bridge `refresh` 或直接修改资产后触发），确认无编译错误。
2. `run_tests`（mode=edit）：43 pass / 0 fail / 0 skip。
3. 打开 `Boot.unity`，bridge 进入播放：轮询日志/状态直到进入 `Placeholder`，截图确认文本显示包版本、`TbItem` 行数与总耗时；`stop` 后再次播放，确认第二次启动同样成功。
4. 失败路径抽查：临时把 `AssetService` 的默认包名改为不存在值，确认停在错误界面且重试按钮可用；恢复后重新编译验证。
5. `git status` 核对新增/修改文件符合预期（场景、脚本、meta、Build Settings、spec/plan）；按项目规则不暂存、不提交。

## 风险与处理

- 场景/UI 用编辑器 API 生成时引用可能丢失：一律显式赋值并用 `SerializedObject.ApplyModifiedProperties`。
- 编辑器每次播放都会跑模拟构建：验收时等待其完成，不视为卡死。
- 播放模式中途改脚本会中断验证：验证前先确保代码已编译完成。
- `Boot.unity`/`Placeholder.unity` 未进 Build Settings 会导致加载失败：阶段 3 结束即检查。
