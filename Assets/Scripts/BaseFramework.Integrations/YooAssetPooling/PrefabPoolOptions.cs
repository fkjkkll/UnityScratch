using System;
using BaseFramework.Pooling;

// 本文件定义预制体池容量、分帧预热参数以及资源加载失败异常。
namespace BaseFramework.Pooling.YooAsset
{
    /// <summary>单次预热调用的节流参数；默认值表示使用池级配置。</summary>
    public readonly struct PrewarmOptions
    {
        /// <summary>每帧最多实例化的预制体数量；0 仅用于 default 值。</summary>
        public int BatchSize { get; }

        /// <summary>创建一次调用专用的分帧批量大小。</summary>
        public PrewarmOptions(int batchSize)
        {
            if (batchSize <= 0)
                throw new ArgumentOutOfRangeException(nameof(batchSize));
            BatchSize = batchSize;
        }

        internal int ResolveBatchSize(int defaultBatchSize)
        {
            return BatchSize > 0 ? BatchSize : defaultBatchSize;
        }
    }

    /// <summary>
    /// 单个预制体池的固定配置。Capacity 控制实例数量，PrewarmBatchSize 控制初始预热的单帧开销。
    /// </summary>
    public sealed class PrefabPoolOptions
    {
        public PoolCapacityOptions Capacity { get; }
        public int PrewarmBatchSize { get; set; } = 4;

        public PrefabPoolOptions()
        {
            Capacity = new PoolCapacityOptions();
        }

        public PrefabPoolOptions(PoolCapacityOptions capacity)
        {
            Capacity = capacity ?? throw new ArgumentNullException(nameof(capacity));
        }

        internal PrefabPoolOptions CopyAndValidate()
        {
            if (PrewarmBatchSize <= 0)
                throw new ArgumentOutOfRangeException(nameof(PrewarmBatchSize));
            var capacity = Capacity.CopyAndValidate();
            
            return new PrefabPoolOptions(capacity)
            {
                PrewarmBatchSize = PrewarmBatchSize,
            };
        }
    }

    /// <summary>
    /// YooAsset 加载或初始预热失败。异常始终携带具体 <see cref="PrefabPoolKey"/>，
    /// 便于在多个包和地址并发加载时定位来源。
    /// </summary>
    public sealed class PrefabPoolLoadException : PoolException
    {
        public PrefabPoolKey Key { get; }

        public PrefabPoolLoadException(PrefabPoolKey key, string error)
            : base($"Failed to load prefab pool '{key}': {error}")
        {
            Key = key;
        }

        public PrefabPoolLoadException(PrefabPoolKey key, string error, Exception innerException)
            : base($"Failed to load prefab pool '{key}': {error}", innerException)
        {
            Key = key;
        }
    }
}
