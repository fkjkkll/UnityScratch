using System;

namespace BaseFramework.Pooling
{
    /// <summary>
    /// 持有一个独立对象池实例的业务句柄。
    /// 同一个类型可以创建多个句柄；每个句柄拥有独立的容量、策略、统计和租约世代。
    /// </summary>
    /// <typeparam name="T">池化对象的引用类型。</typeparam>
    public sealed class ObjectPoolHandle<T> : IDisposable where T : class
    {
        private readonly ObjectPool<T> _pool;

        internal ObjectPoolHandle(ObjectPool<T> pool)
        {
            _pool = pool ?? throw new ArgumentNullException(nameof(pool));
        }

        /// <summary>该独立池的诊断键；默认由框架自动生成，可用于日志和快照定位。</summary>
        public string Key => _pool.Key;

        /// <summary>独立池当前的生命周期状态。</summary>
        public PoolState State => _pool.State;

        /// <summary>独立池是否仍处于可租借状态。</summary>
        public bool IsActive => _pool.State == PoolState.Active;

        /// <summary>从该独立池租借一个对象。</summary>
        public PoolLease<T> Rent() => _pool.Rent();

        /// <summary>把空闲对象预热到指定数量。</summary>
        public void Prewarm(int count) => _pool.Prewarm(count);

        /// <summary>销毁多余空闲对象，只保留指定数量。</summary>
        public void Trim(int retainedCount = 0) => _pool.Trim(retainedCount);

        /// <summary>
        /// 让该池停止接受新的租借；活动租约归还后，对应对象会被销毁。
        /// </summary>
        public void Retire() => _pool.Retire();

        /// <summary>读取该独立池的只读诊断快照。</summary>
        public PoolSnapshot GetSnapshot() => _pool.GetSnapshot();

        /// <summary>
        /// 立即强制关闭该独立池。活动租约会失效，后续只能读取关闭后的状态或安全 Dispose。
        /// </summary>
        public void Dispose() => _pool.ForceDispose();
    }
}