using System;
using System.Collections.Generic;
using UnityEngine;

// 本文件实现普通 C# 对象池的状态机、条目存储、容量控制和世代租约归还逻辑。
namespace BaseFramework.Pooling
{
    /// <summary>供 <see cref="PoolModule"/> 统一强制关闭不同泛型池的类型擦除契约。</summary>
    internal interface IManagedPool
    {
        PoolState State { get; }
        void ForceDispose();
    }

    /// <summary>
    /// 单一引用类型的实际对象池。池同时保存空闲栈和全部受管理条目：
    /// 前者保证 Rent 的常规路径为 O(1)，后者使模块关闭时能够使活跃租约一并失效。
    /// </summary>
    internal sealed class ObjectPool<T> : IManagedPool where T : class
    {
        private readonly string _key;
        private readonly PoolCapacityOptions _capacityOptions;
        private readonly IPoolPolicy<T> _policy;
        private readonly Stack<Entry> _idle;
        private readonly List<Entry> _entries;
        private readonly Action<ObjectPool<T>> _onDisposed;

        private PoolState _state = PoolState.Active;
        private int _activeCount;
        private long _totalCreated;
        private long _totalDestroyed;
        private long _hitCount;
        private long _missCount;

        public string Key => _key;
        public PoolState State => _state;

        public ObjectPool(ObjectPoolOptions<T> options, Action<ObjectPool<T>> onDisposed, string key = null)
        {
            if (options == null)
                throw new ArgumentNullException(nameof(options));

            _key = string.IsNullOrWhiteSpace(key) ? typeof(T).FullName : key;
            _capacityOptions = options.Capacity;
            _policy = options.Policy;
            _idle = new Stack<Entry>(Math.Max(0, _capacityOptions.InitialCapacity));
            _entries = new List<Entry>(Math.Max(0, _capacityOptions.InitialCapacity));
            _onDisposed = onDisposed;
        }

        public PoolLease<T> Rent()
        {
            EnsureActive();
            if (_activeCount >= _capacityOptions.MaxActive)
                throw new PoolExhaustedException($"Pool {_key} reached MaxActive ({_capacityOptions.MaxActive}).");

            Entry entry;
            if (_idle.Count > 0)
            {
                entry = _idle.Pop();
                _hitCount++;
            }
            else
            {
                // Reject 表示固定容量池：即使尚未达到 MaxActive，也不会隐式创建新实例。
                if (_capacityOptions.OverflowBehavior == PoolOverflowBehavior.Reject)
                    throw new PoolExhaustedException($"Pool {_key} has no idle object and is configured to reject growth.");
                entry = CreateEntry();
                _missCount++;
            }

            entry.MarkRented();
            _activeCount++;
            try
            {
                _policy.OnRent(entry.Value);
            }
            catch
            {
                DestroyEntry(entry);
                throw;
            }

            if (entry.IsDestroyed || _state == PoolState.Disposed)
                throw new ObjectDisposedException(_key, "Pool was disposed from its OnRent callback.");

            return new PoolLease<T>(entry, entry.Generation);
        }

        public void Prewarm(int count)
        {
            EnsureActive();
            if (count < 0 || count > _capacityOptions.MaxRetained || count > _capacityOptions.MaxActive)
                throw new ArgumentOutOfRangeException(nameof(count));

            while (_idle.Count < count)
                _idle.Push(CreateEntry());
        }

        public void Trim(int retainedCount)
        {
            EnsureActive();
            if (retainedCount < 0 || retainedCount > _capacityOptions.MaxRetained)
                throw new ArgumentOutOfRangeException(nameof(retainedCount));

            while (_idle.Count > retainedCount)
                DestroyEntry(_idle.Pop());
        }

        public void Retire()
        {
            if (_state != PoolState.Active)
                return;

            _state = PoolState.Retiring;
            // 退役只立即销毁空闲对象；活跃对象保持有效，等各自租约归还时再销毁。
            while (_idle.Count > 0)
                DestroyEntry(_idle.Pop());

            TryCompleteRetirement();
        }

        public PoolSnapshot GetSnapshot()
        {
            return new PoolSnapshot(
                _key,
                _state,
                _activeCount,
                _idle.Count,
                _totalCreated,
                _totalDestroyed,
                _hitCount,
                _missCount);
        }

        public void ForceDispose()
        {
            if (_state == PoolState.Disposed)
                return;

            _state = PoolState.Disposed;
            _idle.Clear();

            // 模块关闭是强制语义：活跃条目也会失效，旧租约随后只能得到无效结果。
            for (var i = _entries.Count - 1; i >= 0; i--)
                DestroyEntry(_entries[i]);

            _activeCount = 0;
            _onDisposed?.Invoke(this);
        }

        private Entry CreateEntry()
        {
            var value = _policy.Create();
            if (value == null)
                throw new PoolException($"Pool policy for {_key} returned null from Create().");

            var entry = new Entry(this, value);
            _entries.Add(entry);
            _totalCreated++;
            return entry;
        }

        private bool Return(Entry entry, int generation)
        {
            if (!entry.IsValid(generation))
            {
                ReportInvalidReturn(entry, generation);
                return false;
            }

            entry.MarkReturned();

            // OnReturn 期间仍把该条目计为 active，避免回调重入 Retire 时过早完成退役。
            var keep = _state == PoolState.Active;
            try
            {
                _policy.OnReturn(entry.Value);
            }
            catch (Exception exception)
            {
                keep = false;
                Debug.LogException(exception);
            }

            if (entry.IsDestroyed)
                return true;

            _activeCount--;
            keep = keep && _state == PoolState.Active;

            if (keep && _idle.Count < _capacityOptions.MaxRetained)
                _idle.Push(entry);
            else if (!entry.IsDestroyed)
                DestroyEntry(entry);

            TryCompleteRetirement();
            return true;
        }

        private void DestroyEntry(Entry entry)
        {
            if (entry == null || entry.IsDestroyed)
                return;

            if (entry.IsRented)
                _activeCount--;

            var value = entry.MarkDestroyed();
            _entries.Remove(entry);
            _totalDestroyed++;
            try
            {
                _policy.Destroy(value);
            }
            catch (Exception exception)
            {
                Debug.LogException(exception);
            }
        }

        private void TryCompleteRetirement()
        {
            if (_state != PoolState.Retiring || _activeCount != 0)
                return;

            _state = PoolState.Disposed;
            _onDisposed?.Invoke(this);
        }

        private void EnsureActive()
        {
            if (_state != PoolState.Active)
                throw new ObjectDisposedException(_key, $"Pool is {_state}.");
        }

        private void ReportInvalidReturn(Entry entry, int generation)
        {
            if (!_capacityOptions.CollectionCheck)
                return;

            Debug.LogWarning($"Ignored invalid return to pool {_key}. Lease generation: {generation}, current generation: {entry?.Generation ?? 0}, state: {_state}.");
        }

        private sealed class Entry : IPoolLeaseToken<T>
        {
            private readonly ObjectPool<T> _owner;

            public T Value { get; private set; }
            /// <summary>
            /// 每次重新租借都会推进世代号；旧租约副本即使再次 Dispose，
            /// 也会因世代不匹配而被拒绝，避免误归还当前租约。
            /// </summary>
            public int Generation { get; private set; }
            public bool IsRented { get; private set; }
            public bool IsDestroyed { get; private set; }

            public Entry(ObjectPool<T> owner, T value)
            {
                _owner = owner;
                Value = value;
            }

            public void MarkRented()
            {
                // 每轮租借推进世代；跳过 0 便于把默认租约与真实租约区分开。
                Generation = unchecked(Generation + 1);
                if (Generation == 0) Generation = 1;
                IsRented = true;
            }

            public void MarkReturned()
            {
                IsRented = false;
            }

            public T MarkDestroyed()
            {
                var value = Value;
                Value = null;
                IsRented = false;
                IsDestroyed = true;
                return value;
            }

            public bool IsValid(int generation)
            {
                return !IsDestroyed && IsRented && Generation == generation && _owner._state != PoolState.Disposed;
            }

            public bool TryReturn(int generation)
            {
                return _owner.Return(this, generation);
            }
        }
    }
}
