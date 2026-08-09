using System;
using BaseFramework.Module;

// 本文件提供普通对象池的静态业务入口，隐藏 PoolModule 的创建和查询细节。
namespace BaseFramework.Pooling
{
    /// <summary>
    /// 普通 C# 对象池门面。所有操作遵循 <see cref="ModuleRepository"/> 的全局生命周期，
    /// 默认按具体类型维护一个当前池。
    /// </summary>
    public static class Pool
    {
        /// <summary>在首次 Rent 前配置类型对应的池。</summary>
        public static void Configure<T>(ObjectPoolOptions<T> options) where T : class
        {
            GetOrCreateModule().Configure(options);
        }

        /// <summary>
        /// 租借一个对象。类型未配置时尝试使用公共无参构造函数创建默认池。
        /// </summary>
        public static PoolLease<T> Rent<T>() where T : class
        {
            return GetOrCreateModule().Rent<T>();
        }

        /// <summary>把空闲对象数量预热到指定目标值。</summary>
        public static void Prewarm<T>(int count) where T : class
        {
            GetOrCreateModule().Prewarm<T>(count);
        }

        /// <summary>销毁多余空闲对象，只保留指定数量。</summary>
        public static void Trim<T>(int retainedCount = 0) where T : class
        {
            if (TryGetModule(out var module))
                module.Trim<T>(retainedCount);
        }

        /// <summary>停止当前类型池的新租借；活跃对象在归还时销毁。</summary>
        public static void Retire<T>() where T : class
        {
            if (TryGetModule(out var module))
                module.Retire<T>();
        }

        /// <summary>尝试获取当前类型池的只读诊断快照，不会隐式创建池。</summary>
        public static bool TryGetSnapshot<T>(out PoolSnapshot snapshot) where T : class
        {
            if (TryGetModule(out var module))
                return module.TryGetSnapshot<T>(out snapshot);
            snapshot = default;
            return false;
        }

        /// <summary>
        /// 判断指定类型当前是否存在可供租借的活动池；不会隐式创建对象池模块或对象池。
        /// </summary>
        public static bool Exists<T>() where T : class
        {
            return TryGetModule(out var module) && module.Exists<T>();
        }
        
        /// <summary>
        /// 创建一个独立对象池。同一个类型可以创建多个独立池，它们拥有各自的容量、策略和统计数据。
        /// 返回的句柄由调用方持有；句柄 Dispose 会强制关闭对应池，但不会影响同类型的全局默认池或其他独立池。
        /// </summary>
        /// <param name="options">该独立池的固定配置。</param>
        /// <param name="name">用于诊断快照和日志的可选名称。</param>
        public static ObjectPoolHandle<T> Create<T>(ObjectPoolOptions<T> options, string name = null) where T : class
        {
            return GetOrCreateModule().Create(options, name);
        }

        private static PoolModule GetOrCreateModule()
        {
            if (ModuleRepository.HasShutdownStarted)
                throw new InvalidOperationException("The module repository is shutting down.");
            return ModuleRepository.GetOrCreate<PoolModule>();
        }

        private static bool TryGetModule(out PoolModule module)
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
