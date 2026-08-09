using System;
using System.Threading;
using BaseFramework.Module;
using Cysharp.Threading.Tasks;
using global::YooAsset;

// 本文件提供 YooAsset 预制体池的静态业务入口，隐藏集成模块和池条目的创建细节。
namespace BaseFramework.Pooling.YooAsset
{
    /// <summary>
    /// YooAsset 预制体池门面。资源包必须由业务完成初始化后显式注册；
    /// 本类型不会初始化或销毁 <see cref="ResourcePackage"/>。
    /// </summary>
    public static class YooPrefabPool
    {
        /// <summary>注册一个已初始化的资源包；重复注册同一实例是幂等操作。</summary>
        public static void RegisterPackage(ResourcePackage package)
        {
            GetOrCreateModule().RegisterPackage(package);
        }

        /// <summary>在对应池首次创建前配置容量和预热策略。</summary>
        public static void Configure(PrefabPoolKey key, PrefabPoolOptions options)
        {
            GetOrCreateModule().Configure(key, options);
        }

        /// <summary>
        /// 异步获取一个预制体实例。取消仅影响当前调用，不会中止其他调用共享的资源加载。
        /// </summary>
        public static UniTask<PooledGameObject> SpawnAsync(
            PrefabPoolKey key,
            SpawnOptions options,
            CancellationToken cancellationToken = default)
        {
            return GetOrCreateModule().GetOrCreatePool(key).SpawnAsync(options, cancellationToken);
        }

        /// <summary>使用池级批量大小把空闲实例预热到指定数量。</summary>
        public static UniTask PrewarmAsync(
            PrefabPoolKey key,
            int count,
            CancellationToken cancellationToken = default)
        {
            return GetOrCreateModule().GetOrCreatePool(key).PrewarmAsync(count, default, cancellationToken);
        }

        /// <summary>使用本次调用指定的批量大小进行分帧预热。</summary>
        public static UniTask PrewarmAsync(
            PrefabPoolKey key,
            int count,
            PrewarmOptions options,
            CancellationToken cancellationToken = default)
        {
            return GetOrCreateModule().GetOrCreatePool(key).PrewarmAsync(count, options, cancellationToken);
        }

        /// <summary>销毁指定池的全部空闲实例，但保留资源句柄和活跃实例。</summary>
        public static void ClearIdle(PrefabPoolKey key)
        {
            if (TryGetModule(out var module))
                module.ClearIdle(key);
        }

        /// <summary>
        /// 停止指定池的新 Spawn。活跃租约归还后销毁，最后一个实例消失时释放资源句柄。
        /// </summary>
        public static void Retire(PrefabPoolKey key)
        {
            if (TryGetModule(out var module))
                module.Retire(key);
        }

        /// <summary>尝试获取指定预制体池的诊断快照，不会隐式创建池。</summary>
        public static bool TryGetSnapshot(PrefabPoolKey key, out PoolSnapshot snapshot)
        {
            if (TryGetModule(out var module))
                return module.TryGetSnapshot(key, out snapshot);
            snapshot = default;
            return false;
        }

        private static YooPrefabPoolModule GetOrCreateModule()
        {
            if (ModuleRepository.HasShutdownStarted)
                throw new InvalidOperationException("The module repository is shutting down.");
            return ModuleRepository.GetOrCreate<YooPrefabPoolModule>();
        }

        private static bool TryGetModule(out YooPrefabPoolModule module)
        {
            if (ModuleRepository.HasShutdownStarted)
            {
                module = null;
                return false;
            }
            return ModuleRepository.TryGet(out module);
        }
    }
}
