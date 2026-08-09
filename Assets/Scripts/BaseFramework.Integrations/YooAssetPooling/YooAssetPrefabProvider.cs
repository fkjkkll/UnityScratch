using System;
using UnityEngine;
using global::YooAsset;

// 本文件把 YooAsset 的 ResourcePackage/AssetHandle 适配为预制体池可测试的最小资源接口。
namespace BaseFramework.Pooling.YooAsset
{
    /// <summary>按地址创建资源句柄的包级抽象；测试可用假实现控制加载完成时机。</summary>
    internal interface IPrefabAssetProvider
    {
        string PackageName { get; }
        IPrefabAssetHandle Load(string location);
    }

    /// <summary>
    /// 预制体池实际需要的资源句柄能力。该接口刻意不暴露完整 AssetHandle，
    /// 从而把加载状态、实例化和释放的所有权限制在适配层内。
    /// </summary>
    internal interface IPrefabAssetHandle
    {
        bool IsValid { get; }
        bool IsDone { get; }
        bool Succeeded { get; }
        string Error { get; }
        GameObject InstantiateInactive(Transform parent);
        void Release();
    }

    /// <summary>
    /// 借用业务已初始化的 <see cref="ResourcePackage"/> 创建加载句柄；Provider 不拥有也不销毁资源包。
    /// </summary>
    internal sealed class YooAssetPrefabProvider : IPrefabAssetProvider
    {
        private readonly ResourcePackage _package;

        public string PackageName => _package.PackageName;
        public ResourcePackage Package => _package;

        public YooAssetPrefabProvider(ResourcePackage package)
        {
            _package = package ?? throw new ArgumentNullException(nameof(package));
        }

        public IPrefabAssetHandle Load(string location)
        {
            return new YooAssetPrefabHandle(_package.LoadAssetAsync<GameObject>(location));
        }
    }

    /// <summary>
    /// 对单个 YooAsset <see cref="AssetHandle"/> 的所有权包装。每个预制体池只创建一个包装，
    /// 所有实例共享其资源引用，直到池安全退役。
    /// </summary>
    internal sealed class YooAssetPrefabHandle : IPrefabAssetHandle
    {
        private AssetHandle _handle;

        public bool IsValid => _handle != null && _handle.IsValid;
        public bool IsDone => _handle == null || _handle.IsDone;
        public bool Succeeded => IsValid
                                 && _handle.Status == EOperationStatus.Succeeded
                                 && _handle.GetAssetObject<GameObject>() != null;
        public string Error => _handle?.Error ?? "Asset handle is invalid.";

        public YooAssetPrefabHandle(AssetHandle handle)
        {
            _handle = handle ?? throw new ArgumentNullException(nameof(handle));
        }

        public GameObject InstantiateInactive(Transform parent)
        {
            if (!Succeeded)
                return null;
            return _handle.InstantiateSync(new InstantiateOptions(false, parent, false));
        }

        public void Release()
        {
            // 由池条目保证释放时机；包装本身只保证幂等，避免重复调用 YooAsset Release。
            if (_handle == null)
                return;
            _handle.Release();
            _handle = null;
        }
    }
}
