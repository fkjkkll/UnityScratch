using System;
using System.Collections.Generic;
using BaseFramework.Module;
using BaseFramework.Pooling;
using BaseFramework.System;

namespace BaseFramework.EventBus
{
    /// <summary>
    /// 延迟事件进入的 Unity 生命周期阶段。
    /// </summary>
    public enum EventDispatchPhase
    {
        /// <summary>在 ModuleRepository.Update 中派发。（常规业务逻辑下，一般是下一帧）</summary>
        Update,

        /// <summary>在 ModuleRepository.LateUpdate 中派发。（常规业务逻辑下，一般是当前帧）</summary>
        LateUpdate,
    }

    /// <summary>
    /// 持有全部事件频道、订阅关系和延迟队列，并通过静态门面向业务代码提供事件 API。
    /// </summary>
    public sealed class EventModule : IModule, IUpdatableModule, ILateUpdatableModule
    {
        private readonly List<IEventBridge> _eventBridges = new(32);
        private readonly Queue<IDeferredEventDispatch> _updateDispatchQueue = new(8);
        private readonly Queue<IDeferredEventDispatch> _lateUpdateDispatchQueue = new(8);

        private bool _isDisposed;

        private static EventModule GetOrCreateInstance()
        {
            // 只有确实需要保存状态的操作才创建模块；普通 Fire 不会隐式创建。
            return ModuleRepository.GetOrCreate<EventModule>();
        }

        /// <summary>
        /// 订阅指定类型的事件。同一个回调不能重复订阅。
        /// </summary>
        /// <exception cref="ArgumentNullException">回调为 null。</exception>
        /// <exception cref="InvalidOperationException">回调已经订阅，或模块仓库已经开始关闭。</exception>
        public static void Subscribe<T>(EventCallback<T> callback) where T : IGameEvent
        {
            if (callback == null)
                throw new ArgumentNullException(nameof(callback));
            var module = GetOrCreateInstance();
            EventBridge<T>.GetOrCreate(module).Channel.Subscribe(callback);
        }

        /// <summary>
        /// 取消订阅。模块或频道不存在时不产生效果，也不会隐式创建事件系统。
        /// </summary>
        public static void Unsubscribe<T>(EventCallback<T> callback) where T : IGameEvent
        {
            if (ModuleRepository.HasShutdownStarted)
                return;
            if (callback == null)
                throw new ArgumentNullException(nameof(callback));
            var bridge = EventBridge<T>.Current;
            bridge?.Channel.Unsubscribe(callback);
        }

        /// <summary>
        /// 立即派发事件。没有对应频道时不产生效果，也不会隐式创建事件系统。
        /// </summary>
        public static void Fire<T>(T eventData) where T : IGameEvent
        {
            if (ModuleRepository.HasShutdownStarted)
                return;
            var bridge = EventBridge<T>.Current;
            bridge?.Channel.Fire(eventData);
        }

        /// <summary>
        /// 将事件加入指定阶段的延迟派发队列，并保持同一阶段内的全局 FIFO 顺序。
        /// </summary>
        public static void FireDeferred<T>(T eventData, EventDispatchPhase phase) where T : IGameEvent
        {
            if (ModuleRepository.HasShutdownStarted)
                return;
            
            GetOrCreateInstance().Enqueue(eventData, phase);
        }

        private void Enqueue<T>(T eventData, EventDispatchPhase phase) where T : IGameEvent
        {
            EnsureNotDisposed();
            Queue<IDeferredEventDispatch> queue;
            switch (phase)
            {
                case EventDispatchPhase.Update:
                    queue = _updateDispatchQueue;
                    break;
                case EventDispatchPhase.LateUpdate:
                    queue = _lateUpdateDispatchQueue;
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(phase), phase, "Unknown event phase.");
            }

            // 入队时保存强类型频道，出队时无需再次查询字典或恢复泛型类型。
            var lease = RentDeferredDispatch<T>();
            var dispatch = lease.Value;
            try
            {
                // 入队时保存强类型通道，出队时无需反射或再次查找事件类型。
                dispatch.Initialize(EventBridge<T>.GetOrCreate(this).Channel, eventData, lease);
                queue.Enqueue(dispatch);
            }
            catch
            {
                // Queue 扩容或初始化失败时，立即归还已经租出的包装器。
                dispatch.Release();
                throw;
            }
        }

        // 显式实现生命周期接口，避免业务代码直接驱动或释放 EventModule 实例。
        void IUpdatableModule.Update()
        {
            EnsureNotDisposed();
            DispatchCurrentBatch(_updateDispatchQueue);
        }

        void ILateUpdatableModule.LateUpdate()
        {
            EnsureNotDisposed();
            DispatchCurrentBatch(_lateUpdateDispatchQueue);
        }
        
        private void DispatchCurrentBatch(Queue<IDeferredEventDispatch> queue)
        {
            // 固定本阶段开始时的数量；回调向同一阶段新入队的事件留到下一帧。
            var count = queue.Count;
            for (var i = 0; i < count && !_isDisposed && queue.Count > 0; i++)
                queue.Dequeue().Dispatch();
        }
        
        void IDisposable.Dispose()
        {
            if (_isDisposed)
                return;

            _isDisposed = true;
            ReleaseQueue(_updateDispatchQueue);
            ReleaseQueue(_lateUpdateDispatchQueue);

            foreach (var eventBridge in _eventBridges)
                eventBridge.Clear();
            _eventBridges.Clear();
        }

        private static void ReleaseQueue(Queue<IDeferredEventDispatch> queue)
        {
            while (queue.Count > 0)
                queue.Dequeue().Release();
        }

        private static PoolLease<DeferredEventDispatch<T>> RentDeferredDispatch<T>() where T : IGameEvent
        {
            // 每个事件类型拥有独立的包装器池；判断当前是否存在本类型的池子可兼容无 Domain Reload 的多次播放会话
            if (!Pool.Exists<DeferredEventDispatch<T>>())
            {
                Pool.Configure(new ObjectPoolOptions<DeferredEventDispatch<T>>(
                    new DelegatePoolPolicy<DeferredEventDispatch<T>>(
                        create: () => new DeferredEventDispatch<T>(),
                        onReturn: dispatch => dispatch.Reset(),
                        destroy: dispatch => dispatch.Reset())));
            }

            return Pool.Rent<DeferredEventDispatch<T>>();
        }

        private void EnsureNotDisposed()
        {
            if (_isDisposed)
                throw new ObjectDisposedException(nameof(EventModule));
        }

        private interface IEventBridge
        {
            void Clear();
        }
        
        private sealed class EventBridge<T> : IEventBridge where T : IGameEvent
        {
            public static EventBridge<T> Current { get; private set; }

            public EventChannel<T> Channel { get; }

            private EventBridge()
            {
                Channel = new EventChannel<T>();
            }
            
            public static EventBridge<T> GetOrCreate(EventModule owner)
            {
                if (Current != null)
                    return Current;

                var bridge = new EventBridge<T>();

                // 先纳入实例生命周期，成功后再发布静态入口。
                owner._eventBridges.Add(bridge);
                Current = bridge;
                return bridge;
            }

            public void Clear()
            {
                try
                {
                    Channel.Clear();
                }
                finally
                {
                    if (ReferenceEquals(Current, this))
                        Current = null;
                }
            }
        }
    }
}
