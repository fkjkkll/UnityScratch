using System;
using System.Collections.Generic;
using BaseFramework.Module;
using UnityEngine;
using global::YooAsset;

// 本文件管理所有资源包注册和预制体池条目，并把它们接入 ModuleRepository 的关闭流程。
namespace BaseFramework.Pooling.YooAsset
{
    /// <summary>
    /// YooAsset 预制体池的全局模块。模块借用 ResourcePackage、拥有自己创建的 AssetHandle，
    /// 并维护一个 DontDestroyOnLoad PoolRoot 保存所有空闲实例。
    /// </summary>
    public sealed class YooPrefabPoolModule : IModule
    {
        private readonly Dictionary<string, IPrefabAssetProvider> _providers = new(StringComparer.Ordinal);
        private readonly Dictionary<PrefabPoolKey, PrefabPoolOptions> _configuredOptions = new();
        private readonly Dictionary<PrefabPoolKey, PrefabPoolEntry> _pools = new();

        private Transform _poolRoot;
        private bool _isDisposed;

        internal void RegisterPackage(ResourcePackage package)
        {
            if (package == null)
                throw new ArgumentNullException(nameof(package));

            if (_providers.TryGetValue(package.PackageName, out var existing))
            {
                // 重复注册同一实例是幂等的；替换实例前必须保证旧包已没有任何池和句柄。
                if (existing is YooAssetPrefabProvider yooProvider && ReferenceEquals(yooProvider.Package, package))
                    return;

                foreach (var key in _pools.Keys)
                {
                    if (string.Equals(key.PackageName, package.PackageName, StringComparison.Ordinal))
                        throw new PoolException($"Package '{package.PackageName}' still has prefab pools and cannot be replaced.");
                }

                _providers.Remove(package.PackageName);
            }
            RegisterProvider(new YooAssetPrefabProvider(package));
        }

        internal void Configure(PrefabPoolKey key, PrefabPoolOptions options)
        {
            EnsureNotDisposed();
            key.EnsureValid();
            if (_pools.ContainsKey(key))
                throw new PoolException($"Prefab pool '{key}' already exists and cannot be reconfigured.");
            _configuredOptions[key] = (options ?? throw new ArgumentNullException(nameof(options))).CopyAndValidate();
        }

        internal PrefabPoolEntry GetOrCreatePool(PrefabPoolKey key)
        {
            EnsureNotDisposed();
            key.EnsureValid();
            if (_pools.TryGetValue(key, out var pool))
                return pool;
            if (!_providers.TryGetValue(key.PackageName, out var provider))
                throw new PoolException($"YooAsset package '{key.PackageName}' is not registered with the prefab pool.");

            var options = _configuredOptions.TryGetValue(key, out var configured)
                ? configured
                : new PrefabPoolOptions().CopyAndValidate();
            // 具体池按需创建；仅注册 ResourcePackage 不会触发加载或创建 PoolRoot。
            pool = new PrefabPoolEntry(key, provider, options, GetPoolRoot, OnPoolDisposed);
            _pools.Add(key, pool);
            return pool;
        }

        internal void ClearIdle(PrefabPoolKey key)
        {
            EnsureNotDisposed();
            key.EnsureValid();
            if (_pools.TryGetValue(key, out var pool))
                pool.ClearIdle();
        }

        internal void Retire(PrefabPoolKey key)
        {
            EnsureNotDisposed();
            key.EnsureValid();
            _configuredOptions.Remove(key);
            if (_pools.TryGetValue(key, out var pool))
                pool.Retire();
        }

        internal bool TryGetSnapshot(PrefabPoolKey key, out PoolSnapshot snapshot)
        {
            key.EnsureValid();
            if (_pools.TryGetValue(key, out var pool))
            {
                snapshot = pool.GetSnapshot();
                return true;
            }
            snapshot = default;
            return false;
        }

        internal void RegisterProvider(IPrefabAssetProvider provider)
        {
            EnsureNotDisposed();
            if (provider == null)
                throw new ArgumentNullException(nameof(provider));
            if (string.IsNullOrWhiteSpace(provider.PackageName))
                throw new ArgumentException("Provider package name cannot be empty.", nameof(provider));

            if (_providers.TryGetValue(provider.PackageName, out var existing))
            {
                if (ReferenceEquals(existing, provider))
                    return;
                throw new PoolException($"A different provider is already registered for package '{provider.PackageName}'.");
            }
            _providers.Add(provider.PackageName, provider);
        }

        void IDisposable.Dispose()
        {
            if (_isDisposed)
                return;

            _isDisposed = true;
            // 使用快照遍历，因为 ForceDispose 的回调会把自身从 _pools 中移除。
            var pools = new List<PrefabPoolEntry>(_pools.Values);
            foreach (var pool in pools)
                pool.ForceDispose();
            _pools.Clear();
            _configuredOptions.Clear();
            _providers.Clear();

            if (_poolRoot != null)
            {
                if (Application.isPlaying)
                    UnityEngine.Object.Destroy(_poolRoot.gameObject);
                else
                    UnityEngine.Object.DestroyImmediate(_poolRoot.gameObject);
                _poolRoot = null;
            }
        }

        private Transform GetPoolRoot()
        {
            EnsureNotDisposed();
            if (_poolRoot != null)
                return _poolRoot;

            var root = new GameObject("[BaseFramework Pool Root]")
            {
                // hideFlags = HideFlags.HideInHierarchy | HideFlags.DontSave,
                hideFlags = HideFlags.DontSave,
            };
            if (Application.isPlaying)
                // 只有空闲对象位于该场景；Spawn 后实例会进入调用方指定的父节点或活动场景。
                UnityEngine.Object.DontDestroyOnLoad(root);
            _poolRoot = root.transform;
            return _poolRoot;
        }

        private void OnPoolDisposed(PrefabPoolEntry pool)
        {
            if (_pools.TryGetValue(pool.Key, out var current) && ReferenceEquals(current, pool))
                _pools.Remove(pool.Key);
        }

        private void EnsureNotDisposed()
        {
            if (_isDisposed)
                throw new ObjectDisposedException(nameof(YooPrefabPoolModule));
        }
    }
}
