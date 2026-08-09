# BaseFramework 对象池系统设计

日期：2026-07-26  
状态：已批准，待实现计划

## 1. 背景

Unity-Mini 的 BaseFramework 当前通过 `ModuleRepository` 管理全局模块，并在关闭时按注册顺序的逆序调用 `IModule.Dispose()`。项目已引入 YooAsset 和 UniTask，但 BaseFramework 程序集目前不直接引用它们。

本设计为 BaseFramework 增加一套通用对象池系统，同时覆盖：

- 普通 C# 引用类型；
- 通过 YooAsset 加载和实例化的 Unity `GameObject` 预制体。

对象池需要保证资源句柄、预制体实例、租约和模块关闭之间的生命周期一致，避免重复归还、陈旧租约、提前释放资源句柄及未受控的框架依赖。

## 2. 目标

### 2.1 功能目标

- 为普通 C# 类提供同步对象池。
- 为 YooAsset 预制体提供异步加载、预热、租借和归还。
- 使用租约句柄作为推荐的归还方式。
- 支持容量限制、主动裁剪、退役和框架统一关闭。
- 提供对象生命周期回调和只读诊断快照。
- 对并发首次加载、调用取消、加载失败和关闭竞争作出确定性处理。

### 2.2 质量目标

- 普通租借和归还路径不产生每次租借的托管分配。
- 旧租约和重复释放不能污染池状态。
- BaseFramework 核心不直接依赖 YooAsset 或 UniTask。
- 各层职责独立，可以通过模拟资源提供器测试。
- 默认 API 保持简洁，高级策略通过配置显式开启。

## 3. 非目标

第一版不包含：

- Addressables 或其他资源系统适配；
- 场景对象和场景句柄池化；
- 基于等待队列的异步容量竞争；
- 基于空闲时间的自动淘汰；
- 对象池 Editor 可视化窗口；
- 对整个 YooAsset `ResourcePackage` 的初始化或销毁；
- 跨进程、跨播放会话的对象池状态持久化。

## 4. 总体架构

系统采用“核心池 + Unity 适配 + YooAsset 集成”的分层结构。

```text
GameLogic
   │ 初始化并注册 ResourcePackage
   ▼
BaseFramework.YooAssetPooling
   │ 实现资源加载和预制体池
   ▼
BaseFramework.Pooling
   ├─ PoolModule（普通对象池）
   ├─ ObjectPool<T>
   ├─ PoolLease<T>
   ├─ Unity 池化契约
   └─ 诊断与配置
```

### 4.1 BaseFramework.Pooling

负责与具体资源系统无关的能力：

- 普通 C# 对象池；
- 条目与世代租约；
- 池配置、容量和统计；
- Unity `GameObject` 租约及生命周期契约；
- 通过 `PoolModule` 管理普通对象池并接入 `ModuleRepository` 的关闭流程。

### 4.2 BaseFramework.YooAssetPooling

作为单独程序集引用 BaseFramework、YooAsset 和 UniTask，负责：

- 管理已注册的 `ResourcePackage`；
- 按预制体池键加载并持有 `AssetHandle`；
- 管理异步并发、取消、预热和实例化；
- 在安全时机销毁实例并释放资源句柄；
- 通过独立的 `YooPrefabPoolModule` 接入 `ModuleRepository` 的关闭流程。

`PoolModule` 不持有集成层对象，`YooPrefabPoolModule` 也不要求 BaseFramework 反向引用它。两者共享 BaseFramework 定义的租约、池条目契约和诊断模型，但分别拥有自己的池注册表。

### 4.3 GameLogic

负责：

- 初始化 YooAsset；
- 创建并初始化 `ResourcePackage`；
- 初始化清单等业务启动流程；
- 在包可用后将其注册给预制体池。

对象池不拥有 `ResourcePackage`，因此不得调用包的销毁接口。

## 5. 工程与程序集组织

建议目录如下：

```text
Assets/Scripts/
├─ BaseFramework/
│  └─ Pooling/
│     ├─ Core/
│     │  ├─ ObjectPool.cs
│     │  ├─ PoolEntry.cs
│     │  ├─ PoolLease.cs
│     │  ├─ PoolOptions.cs
│     │  ├─ PoolSnapshot.cs
│     │  └─ IPoolPolicy.cs
│     ├─ Unity/
│     │  ├─ PooledGameObject.cs
│     │  ├─ IPoolable.cs
│     │  └─ SpawnOptions.cs
│     └─ PoolModule.cs
│
├─ BaseFramework.Integrations/
│  └─ YooAssetPooling/
│     ├─ BaseFramework.YooAssetPooling.asmdef
│     ├─ YooPrefabPool.cs
│     ├─ YooPrefabPoolModule.cs
│     ├─ YooAssetPrefabProvider.cs
│     ├─ PrefabPoolEntry.cs
│     ├─ PrefabPoolKey.cs
│     └─ PrefabPoolOptions.cs
│
└─ GameLogic/
   └─ 启动流程中注册 ResourcePackage
```

程序集依赖方向固定为：

```text
GameLogic
    ├─ BaseFramework
    └─ BaseFramework.YooAssetPooling
            ├─ BaseFramework
            ├─ YooAsset
            └─ UniTask
```

BaseFramework 不反向引用集成程序集。

## 6. 普通对象池

### 6.1 核心模型

`ObjectPool<T>` 管理两类状态：

- 空闲条目栈；
- 池创建过且仍受池管理的条目。

每个 `PoolEntry<T>` 长期持有：

- 对象实例；
- 所属池；
- 当前世代号；
- 当前是否处于租出状态；
- 池退役或关闭后的失效状态。

条目只在池扩容时创建一次。每次租借只增加世代号并返回值类型租约，不创建新的托管租约对象。

### 6.2 租约

`PoolLease<T>` 是 `readonly struct`，包含条目引用和取得租约时的世代号，并提供：

- `Value`：当前对象；
- `IsValid`：租约是否仍有效；
- `Dispose()`：尝试归还对象。

归还成功必须同时满足：

- 条目仍属于原池；
- 条目处于租出状态；
- 租约世代号与条目当前世代号一致。

因此，复制后的租约只能第一次归还成功；上一轮租借遗留的旧租约也不能归还下一轮租出的对象。

### 6.3 对外 API

```csharp
Pool.Configure<T>(ObjectPoolOptions<T> options);
PoolLease<T> Pool.Rent<T>();

Pool.Prewarm<T>(int count);
Pool.Trim<T>(int retainedCount = 0);
Pool.Retire<T>();
PoolSnapshot Pool.GetSnapshot<T>();
```

约束如下：

- `T` 必须是引用类型。
- 具有公共无参构造函数的类型可以使用默认工厂。
- 其他类型必须在首次租借前配置创建工厂或 `IPoolPolicy<T>`。
- 首次创建池后配置被冻结；若需替换配置，必须先退役原池。
- 公共 API 不提供绕过租约校验的 `Release(T)`。

## 7. 池配置与容量

`PoolOptions` 的核心字段为：

| 字段 | 含义 |
| --- | --- |
| `InitialCapacity` | 首次预热的目标数量 |
| `MaxRetained` | 最多保留的空闲对象数 |
| `MaxActive` | 最大同时租借数，默认不限制 |
| `OverflowBehavior` | 达到活跃上限时的行为 |
| `CollectionCheck` | 是否启用开发期安全检查 |

第一版只支持两种溢出行为：

- `Create`：没有空闲对象时继续创建，但仍受 `MaxActive` 限制；
- `Reject`：达到限制时立即返回明确的容量错误。

第一版不等待其他租约归还，因等待队列会引入公平性、取消、超时和关闭唤醒等额外语义。

`MaxRetained` 只限制空闲对象。对象归还后若已达到上限，则直接销毁该对象。

## 8. 普通对象生命周期

普通对象生命周期由 `IPoolPolicy<T>` 或等价委托提供：

```csharp
T Create();
void OnRent(T value);
void OnReturn(T value);
void Destroy(T value);
```

正常路径：

```text
创建或取得空闲条目
→ 标记租出并增加世代号
→ OnRent
→ 返回租约
→ 租约 Dispose
→ OnReturn
→ 保留为空闲条目或 Destroy
```

异常规则：

- `Create` 失败：本次租借失败，不创建条目。
- `OnRent` 失败：对象销毁，本次租借失败。
- `OnReturn` 失败：保持池计数一致，但对象不再保留并执行销毁。
- `Destroy` 失败：记录异常并继续完成条目移除。
- `Dispose()` 归还路径不向外抛生命周期异常，避免遮盖 `using` 块内的原始异常。

## 9. Unity 预制体生命周期

### 9.1 生命周期接口

预制体及其子节点可以通过组件实现：

```csharp
public interface IPoolable
{
    void OnSpawned();
    void OnDespawned();
}
```

每个新实例仅在创建时扫描一次子节点中的 `IPoolable` 组件，并将有序结果缓存到池条目。每次租借不重复扫描组件树。

### 9.2 Spawn 顺序

```text
对象保持 inactive
→ 设置 parent、scene、position 和 rotation
→ 激活对象
→ 按缓存顺序调用 OnSpawned
→ 返回 PooledGameObject
```

### 9.3 Despawn 顺序

```text
按缓存顺序调用 OnDespawned
→ 关闭对象
→ 移动到隐藏的 PoolRoot
→ 根据 MaxRetained 保留或销毁
```

`PoolRoot` 使用 `DontDestroyOnLoad`，只用于保存空闲实例。激活实例若没有显式父节点，则移动到 `SpawnOptions` 指定的场景；未指定时使用调用时的活动场景。

### 9.4 非法状态

- 业务直接 `Destroy` 活跃实例：租约归还时识别 Unity 空引用，移除条目并记录开发期警告。
- `OnSpawned` 抛异常：实例销毁，Spawn 失败。
- `OnDespawned` 抛异常：继续失活和解绑，但实例不再保留。
- 旧租约或重复 `Dispose()`：开发环境报告上下文，发布环境安全忽略。

## 10. YooAsset 预制体池

### 10.1 池键

预制体池使用强类型 `PrefabPoolKey`：

```text
(packageName, normalizedLocation)
```

不同资源包的同名地址不会共享池。

注册同名但不同实例的 `ResourcePackage` 时拒绝覆盖。调用方必须先退役并清理旧包对应的所有预制体池，然后才能注册新实例。

### 10.2 对外 API

```csharp
YooPrefabPool.RegisterPackage(ResourcePackage package);

UniTask<PooledGameObject> YooPrefabPool.SpawnAsync(
    PrefabPoolKey key,
    SpawnOptions options,
    CancellationToken cancellationToken = default);

UniTask YooPrefabPool.PrewarmAsync(
    PrefabPoolKey key,
    int count,
    PrewarmOptions options,
    CancellationToken cancellationToken = default);

YooPrefabPool.ClearIdle(PrefabPoolKey key);
YooPrefabPool.Retire(PrefabPoolKey key);
PoolSnapshot YooPrefabPool.GetSnapshot(PrefabPoolKey key);
```

`PrefabPoolOptions` 在池首次创建前配置，至少包含普通容量字段和预热节流配置。

首次注册资源包时，`YooPrefabPool` 通过 `ModuleRepository.GetOrCreate<YooPrefabPoolModule>()` 延迟创建集成模块。该模块以公共无参构造函数创建，资源包通过注册 API 在创建后注入。

### 10.3 状态机

```text
Uninitialized
    ↓ 首次 Spawn 或 Prewarm
Loading
    ├─ 成功 → Ready
    ├─ 失败 → Failed → 清理句柄 → Uninitialized
    └─ 退役 → Retiring → Disposed

Ready
    └─ 退役 → Retiring → 最后一个活跃实例消失 → Disposed
```

`Retiring` 状态拒绝新请求，但允许现有活跃租约完成归还。

### 10.4 并发首次加载

同一个池的并发请求共享唯一加载过程：

1. 第一个请求通过 `ResourcePackage.LoadAssetAsync<GameObject>()` 创建 `AssetHandle`。
2. 后续请求等待同一个加载结果，不重复加载。
3. 加载成功后，请求分别复用空闲实例或创建新实例。
4. 加载失败后，所有等待者收到包含包名、地址和 YooAsset 错误的异常。
5. 失败句柄立即释放，状态恢复为 `Uninitialized`，后续请求可以重试。

当前 YooAsset 版本的异步实例化最终可能仍在主线程同步克隆，因此异步 API 主要覆盖资源加载。批量预热需要支持每帧限制实例化数量，以分散主线程开销。

### 10.5 取消

- 单个调用者取消只影响自己的等待，不取消共享资源加载。
- 其他等待者和后续请求继续使用原加载过程。
- 若取消发生在实例创建后、租约交付前，实例立即归还池。
- 对外使用标准 `OperationCanceledException` 语义。
- 第一版不会因暂时没有等待者而主动中止共享加载。

## 11. 清理、退役与关闭

### 11.1 ClearIdle

`ClearIdle`：

- 销毁当前空闲实例；
- 保留活跃实例；
- 保留 YooAsset `AssetHandle`；
- 保持池可继续租借。

### 11.2 Retire

`Retire`：

- 立即拒绝新请求；
- 销毁空闲实例；
- 活跃实例归还时销毁而不是重新入池；
- 最后一个活跃实例销毁后释放 `AssetHandle` 并移除池。

不得在活跃预制体仍存在时提前释放资源句柄，否则实例引用的材质、纹理等依赖可能失效。

### 11.3 模块关闭

`ModuleRepository.Shutdown()` 会分别调用 `YooPrefabPoolModule.Dispose()` 和 `PoolModule.Dispose()`。两个模块独立清理自己的注册表，不依赖固定的注册或销毁顺序。

`YooPrefabPoolModule.Dispose()` 执行预制体池的强制清理：

```text
拒绝新请求
→ 结束等待者
→ 使所有租约失效
→ 销毁空闲和活跃 GameObject
→ 清空池条目
→ 释放所有 AssetHandle
→ 清空包注册和池注册
```

这是强制关闭语义，因此允许销毁仍被业务持有的活跃实例。

对象池只释放自己创建的 `AssetHandle`，不销毁 `ResourcePackage`。

`PoolModule.Dispose()` 使普通对象池的全部租约失效，销毁当前受管理的对象，并清空普通池注册表。

## 12. 错误处理

应提供明确错误类型或包含上下文的异常信息，至少覆盖：

- 池未配置且对象不可默认构造；
- 池已退役或框架已关闭；
- 达到 `MaxActive`；
- 未注册资源包；
- YooAsset 加载失败；
- 加载结果不是 `GameObject`；
- Spawn 被取消；
- 重复注册同名资源包；
- 重复释放和旧世代租约。

运行时不为每次 Rent、Spawn 或 Despawn 输出日志。开发期安全检查通过条件编译或配置启用，并包含池键、对象实例、租约世代和当前池状态。

## 13. 诊断

第一版提供只读 `PoolSnapshot`：

| 字段 | 含义 |
| --- | --- |
| `Key` | 类型名或预制体池键 |
| `State` | 当前池状态 |
| `ActiveCount` | 活跃租约数 |
| `IdleCount` | 空闲对象数 |
| `TotalCreated` | 累计创建数 |
| `TotalDestroyed` | 累计销毁数 |
| `HitCount` | 从空闲池命中的次数 |
| `MissCount` | 因无空闲对象而创建的次数 |
| `AssetHandleValid` | 预制体池资源句柄是否有效 |

快照只用于按需查询，不在每帧生成全量统计对象。Editor 窗口属于后续扩展。

## 14. 测试设计

### 14.1 EditMode

- 对象创建、租借、归还和复用。
- 生命周期回调顺序。
- `InitialCapacity`、`MaxRetained` 和 `MaxActive`。
- 租约复制后的重复释放。
- 旧世代租约不能归还新租约。
- `Trim`、`Retire` 和模块关闭。
- `Create`、`OnRent`、`OnReturn`、`Destroy` 抛异常后的状态一致性。
- 配置冻结及退役后的重新配置。

### 14.2 PlayMode

- 预制体激活、失活、父节点、场景及 Transform 顺序。
- `IPoolable` 子组件缓存和回调顺序。
- 活跃实例被业务直接 `Destroy`。
- 场景切换和 `PoolRoot` 行为。
- 多个并发 Spawn 只触发一次加载。
- 单个请求取消不影响共享加载。
- 加载失败后再次调用可以重试。
- Loading 和 Ready 状态下的 Retire、ClearIdle 和 Shutdown。
- 最后一个活跃实例销毁后才释放 `AssetHandle`。
- 强制关闭后所有旧租约失效。

YooAsset 集成的大部分测试使用模拟资源提供器。另保留一个真实 YooAsset Offline 或 EditorSimulate 集成测试，验证资源句柄、实例依赖和释放顺序。

## 15. 验收标准

完成实现后必须满足：

1. 普通类和 YooAsset 预制体均可通过租约安全复用。
2. 普通租借/归还不产生每次租约的托管对象分配。
3. 重复租约释放和陈旧租约不会导致重复入池。
4. 同一预制体池的并发首次请求只创建一个 `AssetHandle`。
5. 单个请求取消不破坏共享加载。
6. 活跃预制体存在时，常规退役不会提前释放资源句柄。
7. `ModuleRepository.Shutdown()` 可以确定性销毁全部实例并释放对象池持有的句柄。
8. BaseFramework 程序集不直接依赖 YooAsset 或 UniTask。
9. 核心逻辑和关键竞争边界具备自动化测试。

## 16. 后续扩展点

不在第一版实现，但当前边界允许后续加入：

- 等待归还的异步容量队列；
- 空闲超时和分帧自动裁剪；
- Editor 运行时监控窗口；
- Addressables 等其他资源提供器；
- 以作用域管理一组池的场景级或玩法级 PoolScope；
- 更丰富的预热预算，例如每帧实例数或毫秒预算。
