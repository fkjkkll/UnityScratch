using System;
using System.Collections.Generic;
using BaseFramework.Module;

// 本文件把各个泛型普通对象池纳入 ModuleRepository 的统一生命周期，并维护快速泛型槽。
namespace BaseFramework.Pooling
{
    /// <summary>
    /// 普通对象池的全局模块。当前可用池通过泛型静态槽直接访问，模块列表则保留所有活跃或退役中的池，
    /// 以便框架关闭时能够统一释放。
    /// </summary>
    public sealed class PoolModule : IModule
    {
        private readonly List<IManagedPool> _managedPools = new(16);
        private bool _isDisposed;
        private long _nextIndependentPoolId;

        internal void Configure<T>(ObjectPoolOptions<T> options) where T : class
        {
            EnsureNotDisposed();
            if (PoolSlot<T>.Current != null)
                throw new PoolException($"Pool for {typeof(T).FullName} is already configured.");

            CreatePool(options, typeof(T).FullName, true);
        }

        internal PoolLease<T> Rent<T>() where T : class
        {
            EnsureNotDisposed();
            var pool = PoolSlot<T>.Current ?? CreatePool(new ObjectPoolOptions<T>(), typeof(T).FullName, true);
            return pool.Rent();
        }

        internal void Prewarm<T>(int count) where T : class
        {
            EnsureNotDisposed();
            var pool = PoolSlot<T>.Current ?? CreatePool(new ObjectPoolOptions<T>(), typeof(T).FullName, true);
            pool.Prewarm(count);
        }

        internal ObjectPoolHandle<T> Create<T>(ObjectPoolOptions<T> options, string name) where T : class
        {
            EnsureNotDisposed();
            var key = CreateIndependentPoolKey<T>(name);
            // 独立池只加入模块托管列表，不写入 PoolSlot<T>，因此不会替换同类型的全局默认池。
            var pool = CreatePool(options, key, false);
            return new ObjectPoolHandle<T>(pool);
        }

        internal void Trim<T>(int retainedCount) where T : class
        {
            EnsureNotDisposed();
            PoolSlot<T>.Current?.Trim(retainedCount);
        }

        internal void Retire<T>() where T : class
        {
            EnsureNotDisposed();
            var pool = PoolSlot<T>.Current;
            if (pool == null)
                return;

            // 先摘除当前槽，允许旧池仍有活跃租约时为同一类型配置一个新池。
            PoolSlot<T>.Current = null;
            pool.Retire();
        }

        internal bool TryGetSnapshot<T>(out PoolSnapshot snapshot) where T : class
        {
            var pool = PoolSlot<T>.Current;
            if (pool == null)
            {
                snapshot = default;
                return false;
            }

            snapshot = pool.GetSnapshot();
            return true;
        }

        internal bool Exists<T>() where T : class
        {
            return PoolSlot<T>.Current?.State == PoolState.Active;
        }

        void IDisposable.Dispose()
        {
            if (_isDisposed)
                return;

            _isDisposed = true;
            for (var i = _managedPools.Count - 1; i >= 0; i--)
                _managedPools[i].ForceDispose();
            _managedPools.Clear();
        }

        private ObjectPool<T> CreatePool<T>(ObjectPoolOptions<T> options,
            string key, bool registerAsDefault) where T : class
        {
            var frozenOptions = (options ?? throw new ArgumentNullException(nameof(options))).CopyAndValidate();
            var pool = new ObjectPool<T>(frozenOptions, OnPoolDisposed, key);
            // 全局池需要占用按类型的快速槽位；独立池只由返回的句柄和模块托管列表持有。
            if (registerAsDefault)
                PoolSlot<T>.Current = pool;
            _managedPools.Add(pool);
            try
            {
                // 先发布到槽和模块列表，再预热；失败时 ForceDispose 会完整撤销注册。
                if (frozenOptions.Capacity.InitialCapacity > 0)
                    pool.Prewarm(frozenOptions.Capacity.InitialCapacity);
                return pool;
            }
            catch
            {
                pool.ForceDispose();
                throw;
            }
        }

        private string CreateIndependentPoolKey<T>(string name) where T : class
        {
            var label = string.IsNullOrWhiteSpace(name)
                ? typeof(T).FullName
                : name.Trim();
            var id = unchecked(++_nextIndependentPoolId);
            return $"{label} [IndependentPool:{id}]";
        }

        private void OnPoolDisposed<T>(ObjectPool<T> pool) where T : class
        {
            if (ReferenceEquals(PoolSlot<T>.Current, pool))
                PoolSlot<T>.Current = null;
            if (!_isDisposed)
                _managedPools.Remove(pool);
        }

        private void EnsureNotDisposed()
        {
            if (_isDisposed)
                throw new ObjectDisposedException(nameof(PoolModule));
        }

        private static class PoolSlot<T> where T : class
        {
            // 每个封闭泛型类型拥有独立静态字段，常规 Rent 无需 Type 字典查询。
            public static ObjectPool<T> Current;
        }
    }
}
