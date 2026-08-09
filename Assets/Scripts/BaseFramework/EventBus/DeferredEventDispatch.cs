using BaseFramework.Pooling;

namespace BaseFramework.EventBus
{
    /// <summary>
    /// 为不同事件类型提供统一的延迟派发入口，使它们能够进入同一个 FIFO 队列。
    /// </summary>
    internal interface IDeferredEventDispatch
    {
        void Dispatch();
        void Release();
    }

    /// <summary>
    /// 同时保存强类型频道与事件数据，出队时无需反射、dynamic 或再次查询频道。
    /// </summary>
    internal sealed class DeferredEventDispatch<T> : IDeferredEventDispatch where T : IGameEvent
    {
        private EventChannel<T> _channel;
        private T _eventData;
        private PoolLease<DeferredEventDispatch<T>> _lease;

        /// <summary>为本次延迟派发绑定通道、事件数据和归还租约。</summary>
        public void Initialize(
            EventChannel<T> channel,
            T eventData,
            PoolLease<DeferredEventDispatch<T>> lease)
        {
            _channel = channel ?? throw new global::System.ArgumentNullException(nameof(channel));
            _eventData = eventData;
            _lease = lease;
        }

        public void Dispatch()
        {
            try
            {
                _channel.Fire(_eventData);
            }
            finally
            {
                // 无论派发是否抛出未预期异常，都不能把包装器永久留在 active 集合中。
                Release();
            }
        }

        public void Release()
        {
            var lease = _lease;
            _lease = default;
            // PoolLease 的世代校验使重复归还和旧租约归还都成为安全空操作。
            lease.Dispose();
        }

        /// <summary>清除池化对象对事件通道、事件数据和租约的引用。</summary>
        public void Reset()
        {
            _channel = null;
            _eventData = default;
            _lease = default;
        }
    }
}
