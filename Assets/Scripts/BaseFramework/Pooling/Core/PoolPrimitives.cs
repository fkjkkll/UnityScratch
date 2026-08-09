using System;

// 本文件集中定义对象池各实现共享的状态、容量配置、诊断快照和基础异常。
namespace BaseFramework.Pooling
{
    /// <summary>
    /// 对象池在生命周期中的可观察状态。普通对象池主要使用 Active/Retiring/Disposed，
    /// 异步预制体池还会使用 Loading/Ready。
    /// </summary>
    public enum PoolState
    {
        Active,
        Loading,
        Ready,
        Retiring,
        Disposed,
    }

    /// <summary>
    /// 空闲集合耗尽时的处理方式。
    /// </summary>
    public enum PoolOverflowBehavior
    {
        /// <summary>在未达到 MaxActive 时创建新对象。</summary>
        Create,

        /// <summary>不扩容，立即以 <see cref="PoolExhaustedException"/> 拒绝租借。</summary>
        Reject,
    }

    /// <summary>
    /// 与对象类型无关的容量和安全检查配置。配置在池创建时会被复制并冻结，
    /// 后续修改调用方持有的实例不会影响已经存在的池。
    /// </summary>
    public sealed class PoolCapacityOptions
    {
        /// <summary>池初始化时希望准备的空闲对象数量。</summary>
        public int InitialCapacity { get; set; }

        /// <summary>归还后最多保留的空闲对象数量，超过的对象会被销毁。</summary>
        public int MaxRetained { get; set; } = 32;

        /// <summary>允许同时处于租出状态的最大对象数量。</summary>
        public int MaxActive { get; set; } = int.MaxValue;

        /// <summary>没有空闲对象时是否允许创建新对象。</summary>
        public PoolOverflowBehavior OverflowBehavior { get; set; } = PoolOverflowBehavior.Create;

        /// <summary>是否报告重复归还、旧租约等调用错误。</summary>
        public bool CollectionCheck { get; set; } = true;

        internal PoolCapacityOptions CopyAndValidate()
        {
            if (InitialCapacity < 0)
                throw new ArgumentOutOfRangeException(nameof(InitialCapacity));
            if (MaxRetained < 0)
                throw new ArgumentOutOfRangeException(nameof(MaxRetained));
            if (MaxActive <= 0)
                throw new ArgumentOutOfRangeException(nameof(MaxActive));
            if (InitialCapacity > MaxRetained)
                throw new ArgumentException($"{nameof(InitialCapacity)} cannot exceed {nameof(MaxRetained)}.");
            if (InitialCapacity > MaxActive)
                throw new ArgumentException($"{nameof(InitialCapacity)} cannot exceed {nameof(MaxActive)}.");
            if (!Enum.IsDefined(typeof(PoolOverflowBehavior), OverflowBehavior))
                throw new ArgumentOutOfRangeException(nameof(OverflowBehavior));

            return new PoolCapacityOptions
            {
                InitialCapacity = InitialCapacity,
                MaxRetained = MaxRetained,
                MaxActive = MaxActive,
                OverflowBehavior = OverflowBehavior,
                CollectionCheck = CollectionCheck,
            };
        }
    }

    /// <summary>
    /// 某个池在查询时刻的只读统计，用于调试和监控；读取快照不会改变池状态。
    /// </summary>
    public readonly struct PoolSnapshot
    {
        public string Key { get; }
        public PoolState State { get; }
        public int ActiveCount { get; }
        public int IdleCount { get; }
        public long TotalCreated { get; }
        public long TotalDestroyed { get; }
        public long HitCount { get; }
        public long MissCount { get; }
        public bool? AssetHandleValid { get; }

        public PoolSnapshot(
            string key,
            PoolState state,
            int activeCount,
            int idleCount,
            long totalCreated,
            long totalDestroyed,
            long hitCount,
            long missCount,
            bool? assetHandleValid = null)
        {
            Key = key ?? string.Empty;
            State = state;
            ActiveCount = activeCount;
            IdleCount = idleCount;
            TotalCreated = totalCreated;
            TotalDestroyed = totalDestroyed;
            HitCount = hitCount;
            MissCount = missCount;
            AssetHandleValid = assetHandleValid;
        }
    }

    /// <summary>对象池配置、资源加载或生命周期操作失败时的基础异常。</summary>
    public class PoolException : InvalidOperationException
    {
        public PoolException(string message) : base(message)
        {
        }

        public PoolException(string message, Exception innerException) : base(message, innerException)
        {
        }
    }

    /// <summary>池达到容量上限或被配置为禁止扩容时抛出的异常。</summary>
    public sealed class PoolExhaustedException : PoolException
    {
        public PoolExhaustedException(string message) : base(message)
        {
        }
    }
}
