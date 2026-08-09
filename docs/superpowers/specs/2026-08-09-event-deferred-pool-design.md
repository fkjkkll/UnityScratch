# EventModule 延迟事件包装器对象池设计

## 目标

优化 `EventModule.FireDeferred` 的托管分配：池化每次入队创建的
`DeferredEventDispatch<T>` 包装器，保持事件数据 `eventData` 的所有权不变。

目标不是池化事件数据本身。事件数据可能是值类型，也可能是业务代码仍然持有的引用类型；
EventModule 不负责创建、重置或归还它们。

## 当前分配点与必须保持的语义

当前 `EventModule.Enqueue<T>` 每次调用都会执行：

```csharp
queue.Enqueue(new DeferredEventDispatch<T>(channel, eventData));
```

`DeferredEventDispatch<T>` 同时保存强类型 `EventChannel<T>` 和 `T eventData`，使出队时无需反射、
`dynamic` 或再次查询字典。

改造后必须继续保持：

- Update 与 LateUpdate 使用各自的队列。
- 同一阶段内保持全局 FIFO，且不同事件类型之间不拆分队列。
- `DispatchCurrentBatch` 只处理进入本批次时已经存在的数量；回调中新入队的同阶段事件留到下一帧。
- 回调异常不会阻止 `EventChannel<T>` 继续通知其他订阅者。
- EventModule 关闭后，尚未派发的事件不会被执行。

## 方案选择

### 方案 A：池化包装器并由包装器保存自身租约（采用）

将 `DeferredEventDispatch<T>` 改为可复用的可变引用对象。入队前从 BaseFramework 对象池租出，
调用 `Initialize(channel, eventData, lease)`，再把包装器引用放入统一的
`Queue<IDeferredEventDispatch>`。

包装器的 `Dispatch()` 使用 `try/finally` 调用 `Release()`；EventModule 清理队列时也逐个调用
`Release()`。租约保存在包装器内部，因此异构队列只需保存一个包装器引用，不需要把泛型
`PoolLease<T>` 装箱到接口中。

优点：

- 正常派发路径不产生 `DeferredEventDispatch<T>` 的新对象。
- 不改变当前异构 FIFO 队列结构。
- 使用已有对象池的世代租约保护，重复归还和旧租约归还会被安全拒绝。
- 对象池的统计、容量、Retire 和模块关闭行为继续适用。

代价：包装器必须保存一个自引用租约；实现需要明确释放顺序和关闭时序。

### 方案 B：让队列同时保存非泛型租约

扩展对象池租约协议，让异构队列保存包装器和非泛型租约。

该方案会使结构体租约产生装箱，或需要额外创建一个引用类型租约对象；同时会扩大对象池核心
API 的改动范围，因此不采用。

### 方案 C：EventModule 内部维护每种事件类型的静态 Stack

每个 `T` 维护一个专属栈，不接入 BaseFramework 对象池。

实现简单，但会重复实现容量、关闭、诊断和租约安全逻辑，并使两套池化系统长期并存，因此不采用。

## 结构与生命周期

### `DeferredEventDispatch<T>`

改为持有以下可变字段：

- `EventChannel<T> _channel`
- `T _eventData`
- `PoolLease<DeferredEventDispatch<T>> _lease`

生命周期如下：

```text
Pool.Rent<TWrapper>()
        |
        v
Initialize(channel, eventData, lease)
        |
        v
Queue<IDeferredEventDispatch>
        |
        +--> Dispatch() --finally--> Release() --> Pool.Return
        |
        +--> EventModule.Dispose() --> Release() --> Pool.Return
```

`Release()` 必须先把本地租约字段置为默认值，再调用租约的 `Dispose()`，从而使重复调用成为
安全空操作。池的 `OnReturn` 与 `Destroy` 回调都调用 `Reset()`，清除 channel、eventData 和
租约引用，避免对象归还后继续保留业务对象或事件通道。

### 入队

`Enqueue<T>` 在校验阶段参数和选择队列后：

1. 确保 `DeferredEventDispatch<T>` 对应的对象池已经配置；配置按泛型事件类型懒创建。
2. 租出一个包装器。
3. 初始化包装器并把它加入对应队列。
4. 如果 `Queue.Enqueue` 失败，立即释放包装器后重新抛出异常。

使用的池容量沿用通用默认值：`MaxRetained = 32`、`MaxActive = int.MaxValue`、
`OverflowBehavior = Create`。对象池只限制包装器缓存，不限制事件数据的数量。

为了支持 Unity 无 Domain Reload 的多次播放会话，不能只依赖一次性的泛型静态初始化来配置池。
每次需要租出时应通过 `Pool.Exists<T>()` 判断当前活动池是否存在；池模块被关闭并重新创建后可以再次配置。

### 派发与异常

`Dispatch()` 先读取当前 channel 和 eventData，再执行 `channel.Fire(eventData)`，最后在
`finally` 中释放租约。即使将来 `EventChannel.Fire` 抛出未捕获异常，也不会遗留 active 包装器。

### EventModule 关闭

当前的 `Queue.Clear()` 必须替换为逐项出队并调用 `Release()`。这样在池模块晚于 EventModule
关闭时，包装器能正常归还；如果池模块先关闭，租约已经失效，`Release()` 也会安全地成为空操作。

模块关闭后不派发任何剩余事件，原有语义不变。

## 兼容性与非目标

- `EventModule.Fire`、`Subscribe`、`Unsubscribe` 的公共 API 不变。
- `FireDeferred<T>` 的调用方式和事件数据生命周期不变。
- 不池化 `eventData`，不复制或重置业务事件对象。
- 不改变线程模型；EventModule 和对象池仍按 Unity 主线程使用。
- 不新增面向业务代码的 EventModule 池配置 API；包装器池属于内部实现细节。

## 测试计划

在现有 `EventModuleTests` 中补充：

1. 连续两个相同类型的延迟事件在先派发后再次入队时复用包装器；池快照的 `TotalCreated` 不增加。
2. `Pool.Exists<T>()` 不会隐式创建 `PoolModule`，并且在模块关闭后返回 `false`。
3. Update 与 LateUpdate 各自完成派发并归还包装器。
4. 同阶段回调中新入队的事件仍然延迟到下一帧。
5. 不同事件类型的全局 FIFO 顺序不变。
6. 派发异常路径仍然归还包装器。
7. EventModule 关闭时，Update/LateUpdate 队列中的未派发包装器均被释放。
8. 池模块关闭后，队列清理不会抛出旧租约或重复归还异常。

除新增测试外，运行现有 EventBus、ObjectPool EditMode 测试，并执行 `git diff --check`。
