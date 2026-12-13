using System;
using System.Collections.Generic;
using UnityEngine;
using BaseFramework.System;

namespace BaseFramework.Module
{
    /// <summary>
    /// 以具体类型为键保存游戏全生命周期模块，并统一驱动更新和关闭流程。
    /// 这是轻量级模块仓库，不负责接口映射、构造函数注入或作用域管理。
    /// </summary>
    public static class ModuleRepository
    {
        private const string ShutdownMessage = "The module repository has been shut down.";
        private const string ShutdownRequestedMessage = "The module repository is shutting down.";

        private static readonly List<IModuleSlot> _moduleSlots = new(8);
        private static readonly List<IModuleSlot> _updateModuleSlots = new(8);
        private static readonly List<IModuleSlot> _lateUpdateModuleSlots = new(8);
        private static readonly List<IModuleSlot> _pendingModuleSlots = new(8);

        private static bool _isTicking;
        private static bool _shutdownRequested;
        private static bool _isShutdown;

        /// <summary>
        /// 仓库是否已经请求或完成关闭。该状态一旦开始，在本次游戏生命周期内不会恢复。
        /// </summary>
        public static bool HasShutdownStarted => _shutdownRequested || _isShutdown;

        /// <summary>
        /// 注册一个已有模块实例。同一种具体模块类型只能注册一次。
        /// </summary>
        /// <exception cref="ArgumentNullException">模块实例为 null。</exception>
        /// <exception cref="InvalidOperationException">仓库正在关闭，或该类型已经注册、正在创建。</exception>
        public static void Register<T>(T module) where T : class, IModule, new()
        {
            EnsureRunning();

            if (module == null)
                throw new ArgumentNullException(nameof(module));
            if (ModuleSlot<T>.Module != null)
                throw new InvalidOperationException($"Module {typeof(T).FullName} is already registered.");
            if (ModuleSlot<T>.IsCreationInProgress)
                throw new InvalidOperationException($"Module {typeof(T).FullName} is currently being created.");
            
            RegisterCore(module);
        }

        /// <summary>
        /// 获取指定类型的模块；尚未注册时通过公共无参构造函数创建并注册。
        /// </summary>
        /// <exception cref="InvalidOperationException">仓库正在关闭，或检测到模块循环创建。</exception>
        public static T GetOrCreate<T>() where T : class, IModule, new()
        {
            EnsureRunning();

            var module = ModuleSlot<T>.Module;
            if (module != null)
                return module;
            
            if (ModuleSlot<T>.IsCreationInProgress)
                throw new InvalidOperationException($"Circular creation detected for module {typeof(T).FullName}.");
            
            ModuleSlot<T>.IsCreationInProgress = true;
            try
            {
                module = new T();
                RegisterCore(module);
                return module;
            }
            finally
            {
                ModuleSlot<T>.IsCreationInProgress = false;
            }
        }

        /// <summary>
        /// 查询指定类型的已注册模块，不会隐式创建；仓库关闭后的清理代码也可以安全调用。
        /// </summary>
        public static bool TryGet<T>(out T module) where T : class, IModule, new()
        {
            module = ModuleSlot<T>.Module;
            return module != null;
        }

        /// <summary>
        /// 获取已注册的模块；未注册或仓库已关闭时抛出异常。供各模块的静态访问入口使用，
        /// 避免业务代码反复书写 <see cref="TryGet{T}(out T)"/>。
        /// </summary>
        /// <exception cref="InvalidOperationException">模块未注册，或仓库已关闭。</exception>
        public static T Require<T>() where T : class, IModule, new()
        {
            if (TryGet<T>(out var module))
                return module;

            if (HasShutdownStarted)
                throw new InvalidOperationException($"Module {typeof(T).FullName} is unavailable because the module repository has been shut down.");

            throw new InvalidOperationException($"Module {typeof(T).FullName} is not registered. 请确认启动流程已经注册该模块。");
        }

        /// <summary>
        /// 激活上一阶段新注册的模块，并按注册顺序执行 Update。
        /// </summary>
        public static void Update()
        {
            EnsureRunning();
            BeginTick();
            try
            {
                ActivatePendingModules();
                ExecuteUpdates();
            }
            finally
            {
                EndTick();
            }
        }

        /// <summary>
        /// 按注册顺序执行 LateUpdate。新模块必须先由一次仓库 Update 激活才会进入该阶段。
        /// </summary>
        public static void LateUpdate()
        {
            EnsureRunning();
            BeginTick();
            try
            {
                ExecuteLateUpdates();
            }
            finally
            {
                EndTick();
            }
        }

        /// <summary>
        /// 逆注册顺序释放所有模块。关闭具有幂等性，并且在本次游戏生命周期内不可逆。
        /// </summary>
        public static void Shutdown()
        {
            if (_isShutdown || _shutdownRequested)
                return;

            if (_isTicking)
            {
                // 允许当前模块正常返回，再由 EndTick 的 finally 路径完成关闭。
                _shutdownRequested = true;
                return;
            }

            ShutdownCore();
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetForPlaySession()
        {
            // Domain Reload 关闭时静态字段不会自动重置，因此每次播放会话都主动清理。
            ResetState();
        }

        private static void RegisterCore<T>(T module) where T : class, IModule, new()
        {
            var moduleSlot = ModuleSlot<T>.Create(module);
            _moduleSlots.Add(moduleSlot);
            // 更新列表在遍历期间保持稳定，新模块统一在下一次 Update 开始时激活。
            if (moduleSlot.UpdatableModule != null || moduleSlot.LateUpdatableModule != null)
                _pendingModuleSlots.Add(moduleSlot);
        }

        private static void ActivatePendingModules()
        {
            if (_pendingModuleSlots.Count == 0)
                return;

            foreach (var registration in _pendingModuleSlots)
            {
                // 接口视角已在注册时缓存，帧循环中无需重复进行类型判断和转换。
                if (registration.UpdatableModule != null)
                    _updateModuleSlots.Add(registration);
                if (registration.LateUpdatableModule != null)
                    _lateUpdateModuleSlots.Add(registration);
            }

            _pendingModuleSlots.Clear();
        }

        private static void ExecuteUpdates()
        {
            for (var i = 0; i < _updateModuleSlots.Count && !_shutdownRequested; i++)
            {
                var moduleSlot = _updateModuleSlots[i];
                try
                {
                    moduleSlot.UpdatableModule.Update();
                }
                catch (Exception exception)
                {
                    Debug.LogException(exception);
                    UnscheduleFaultedModule(moduleSlot);
                    // Remove 会让后续元素左移，回退索引以免跳过下一个模块。
                    i--;
                }
            }
        }

        private static void ExecuteLateUpdates()
        {
            for (var i = 0; i < _lateUpdateModuleSlots.Count && !_shutdownRequested; i++)
            {
                var registration = _lateUpdateModuleSlots[i];
                try
                {
                    registration.LateUpdatableModule.LateUpdate();
                }
                catch (Exception exception)
                {
                    Debug.LogException(exception);
                    UnscheduleFaultedModule(registration);
                    // Remove 会让后续元素左移，回退索引以免跳过下一个模块。
                    i--;
                }
            }
        }

        private static void UnscheduleFaultedModule(IModuleSlot moduleSlot)
        {
            // 只停止后续更新，实例仍保持注册，以便关闭时统一释放资源。
            _updateModuleSlots.Remove(moduleSlot);
            _lateUpdateModuleSlots.Remove(moduleSlot);
            _pendingModuleSlots.Remove(moduleSlot);
        }

        private static void BeginTick()
        {
            if (_isTicking)
                throw new InvalidOperationException("The module repository cannot be ticked recursively.");

            _isTicking = true;
        }

        private static void EndTick()
        {
            _isTicking = false;
            if (_shutdownRequested)
                // Shutdown 可能由模块回调发起，必须等当前调用栈退出后再释放模块。
                ShutdownCore();
        }

        private static void ShutdownCore()
        {
            // 先进入关闭状态，防止 Dispose 期间的业务代码重新创建模块。
            _isShutdown = true;
            _shutdownRequested = false;
            DisposeModules();
        }

        private static void ResetState()
        {
            _isTicking = false;
            // 重置期间同样拒绝创建模块，避免 Dispose 回调污染下一次播放会话。
            _isShutdown = true;
            _shutdownRequested = false;
            try
            {
                DisposeModules();
            }
            finally
            {
                _isTicking = false;
                _isShutdown = false;
            }
        }

        private static void DisposeModules()
        {
            try
            {
                // 依赖通常按照注册顺序建立，逆序释放可以先销毁后注册的上层模块。
                for (var i = _moduleSlots.Count - 1; i >= 0; i--)
                {
                    try
                    {
                        _moduleSlots[i].DisposeModule();
                    }
                    catch (Exception exception)
                    {
                        Debug.LogException(exception);
                    }
                }
            }
            finally
            {
                // 即使某个 Dispose 抛出异常，也必须清空所有泛型槽位和调度集合。
                for (var i = _moduleSlots.Count - 1; i >= 0; i--)
                    _moduleSlots[i].Clear();

                _pendingModuleSlots.Clear();
                _updateModuleSlots.Clear();
                _lateUpdateModuleSlots.Clear();
                _moduleSlots.Clear();
            }
        }

        private static void EnsureRunning()
        {
            if (_isShutdown)
                throw new InvalidOperationException(ShutdownMessage);
            if (_shutdownRequested)
                throw new InvalidOperationException(ShutdownRequestedMessage);
        }
        
        private interface IModuleSlot
        {
            IUpdatableModule UpdatableModule { get; }
            ILateUpdatableModule LateUpdatableModule { get; }
            void DisposeModule();
            void Clear();
        }
        
        /// <summary>
        /// 静态字段快速访问
        /// 非静态字段服务于更新
        /// </summary>
        private sealed class ModuleSlot<T> : IModuleSlot where T : class, IModule, new()
        {
            private static ModuleSlot<T> _instance;
            public static T Module => _instance?._module;
            public static bool IsCreationInProgress { get; set; } // 循环创建检测
            
            public IUpdatableModule UpdatableModule { get; }
            public ILateUpdatableModule LateUpdatableModule { get; }

            private readonly T _module;
            
            private ModuleSlot(T module)
            {
                _module = module;
                UpdatableModule = module as IUpdatableModule;
                LateUpdatableModule = module as ILateUpdatableModule;
            }

            public static ModuleSlot<T> Create(T module)
            {
                if (module == null)
                    throw new ArgumentException($"{nameof(module)} is null!");
                if (_instance != null)
                    throw new InvalidOperationException($"Module {typeof(T).FullName} is already registered.");
                _instance = new ModuleSlot<T>(module);
                return _instance;
            }

            public void DisposeModule()
            {
                _module.Dispose();
            }

            public void Clear()
            {
                _instance = null;
                IsCreationInProgress = false;
            }
        }
        
        #region 测试代码
#if UNITY_EDITOR
        internal static void ResetForTests()
        {
            ResetState();
        }
#endif
        #endregion
    }
}
