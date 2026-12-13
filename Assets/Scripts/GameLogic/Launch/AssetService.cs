using System;
using Cysharp.Threading.Tasks;
using UnityEngine;
using YooAsset;

namespace GameLogic.Launch
{
    /// <summary>
    /// YooAsset 初始化的唯一入口：编辑器走模拟模式，真机走离线内置资源模式。
    /// 重复调用是幂等的，同一会话内只初始化一次资源包。
    /// </summary>
    public static class AssetService
    {
        public const string DefaultPackageName = "DefaultPackage";

        private static bool _yooInitialized;

        public static ResourcePackage Package { get; private set; }
        public static bool IsReady => Package != null;
        public static string PackageVersion { get; private set; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void Reset()
        {
            _yooInitialized = false;
            Package = null;
            PackageVersion = null;
        }

        public static async UniTask<ResourcePackage> InitializeAsync(
            string packageName = DefaultPackageName,
            IProgress<float> progress = null)
        {
            if (IsReady)
            {
                return Package;
            }

            if (string.IsNullOrEmpty(packageName))
            {
                throw new ArgumentException("packageName 不能为空。", nameof(packageName));
            }

            if (!_yooInitialized)
            {
                YooAssets.Initialize();
                _yooInitialized = true;
            }

            if (!YooAssets.TryGetPackage(packageName, out ResourcePackage package))
            {
                package = YooAssets.CreatePackage(packageName);
            }

            if (package.InitializeStatus != EOperationStatus.Succeeded)
            {
                InitializePackageOptions options = CreateOptions(packageName);
                var initOperation = package.InitializePackageAsync(options);
                await initOperation;
                if (initOperation.Status != EOperationStatus.Succeeded)
                {
                    throw new InvalidOperationException($"初始化资源包 {packageName} 失败：{initOperation.Error}");
                }
            }
            progress?.Report(0.5f);

            var versionOperation = package.RequestPackageVersionAsync();
            await versionOperation;
            if (versionOperation.Status != EOperationStatus.Succeeded)
            {
                throw new InvalidOperationException($"请求资源版本失败：{versionOperation.Error}");
            }
            string version = versionOperation.PackageVersion;
            progress?.Report(0.75f);

            var manifestOperation = package.LoadPackageManifestAsync(new LoadPackageManifestOptions(version, 60));
            await manifestOperation;
            if (manifestOperation.Status != EOperationStatus.Succeeded)
            {
                throw new InvalidOperationException($"加载资源清单失败：{manifestOperation.Error}");
            }

            Package = package;
            PackageVersion = version;
            progress?.Report(1f);
            return package;
        }

        /// <summary>
        /// 模拟加载资源的业务入口：内部转发到当前资源包，避免业务代码直接依赖 <see cref="YooAssets"/>。
        /// 使用方负责在不再使用时调用 <see cref="AssetHandle.Release"/>。
        /// </summary>
        public static AssetHandle LoadAssetAsync<T>(string location) where T : UnityEngine.Object
        {
            if (!IsReady)
            {
                throw new InvalidOperationException("资源包尚未初始化：请先执行启动流程或调用 InitializeAsync。");
            }

            return Package.LoadAssetAsync<T>(location);
        }

        private static InitializePackageOptions CreateOptions(string packageName)
        {
#if UNITY_EDITOR
            var buildResult = EditorSimulateBuildInvoker.Build(packageName, (int)EBundleType.VirtualAssetBundle);
            if (buildResult == null || string.IsNullOrEmpty(buildResult.PackageRootDirectory))
            {
                throw new InvalidOperationException($"编辑器模拟构建失败：{packageName}");
            }

            var options = new EditorSimulateModeOptions
            {
                EditorFileSystemParameters = FileSystemParameters.CreateDefaultEditorFileSystemParameters(
                    buildResult.PackageRootDirectory),
            };
            return options;
#else
            var options = new OfflinePlayModeOptions
            {
                BuiltinFileSystemParameters = FileSystemParameters.CreateDefaultBuiltinFileSystemParameters(),
            };
            return options;
#endif
        }
    }
}
