# BaseFramework 对象池系统实施计划

日期：2026-07-26  
依据：`docs/superpowers/specs/2026-07-26-object-pool-system-design.md`

## 阶段 1：核心租约与配置

1. 在 `BaseFramework/Pooling/Core` 添加池状态、容量配置、快照和异常类型。
2. 添加内部租约令牌接口，以及公开的 `PoolLease<T>`。
3. 使用“条目引用 + 世代号”验证重复归还和陈旧租约。
4. 添加普通对象策略接口及委托策略。

验证点：租约为值类型；每次 Rent 不创建新的租约引用对象；重复归还不改变计数。

## 阶段 2：普通对象池模块

1. 实现 `ObjectPool<T>` 的创建、预热、租借、归还、裁剪、退役和强制关闭。
2. 实现 `PoolModule`，通过泛型静态槽缓存当前类型池，并跟踪已退役但仍有活跃租约的池。
3. 实现静态 `Pool` 门面。
4. 将关闭流程接入现有 `ModuleRepository`。

验证点：容量和回调异常不会破坏内部状态；关闭后旧租约失效。

## 阶段 3：Unity 池化契约

1. 添加 `IPoolable`、`SpawnOptions` 和 `PooledGameObject`。
2. 保持 Unity 类型位于 BaseFramework，但不引入 YooAsset/UniTask 引用。
3. 为集成程序集开放最小的内部租约契约。

验证点：BaseFramework.asmdef 的引用列表保持为空。

## 阶段 4：YooAsset 集成

1. 创建 `BaseFramework.YooAssetPooling` 程序集，引用 BaseFramework、YooAsset 和 UniTask。
2. 实现资源提供器抽象及 YooAsset `AssetHandle` 包装。
3. 实现 `PrefabPoolEntry` 的共享首次加载、预热、Spawn/Despawn、取消和状态机。
4. 实现 `YooPrefabPoolModule` 的资源包注册、池注册、退役及强制关闭。
5. 实现公开的 `YooPrefabPool` 门面和强类型 `PrefabPoolKey`。

验证点：同池只持有一个资源句柄；Retire 等到最后一个活跃实例归还；模块关闭强制销毁全部实例后释放句柄。

## 阶段 5：自动化测试

1. 创建 `BaseFramework.Tests` 测试程序集。
2. 覆盖普通池复用、容量、回调、租约复制、陈旧租约、退役和关闭。
3. 通过假资源提供器覆盖预制体池共享加载、失败、取消、外部 Destroy 和句柄释放顺序。

## 阶段 6：验证

1. 检查 asmdef 依赖和 Unity `.meta` 文件。
2. 运行 `git diff --check`。
3. 使用可用的 Unity Editor 批处理模式运行脚本编译和测试；若本机没有可调用的 Editor，则至少完成静态 API 核对并报告限制。
4. 修复编译或测试问题，最后对照设计验收标准复查。
