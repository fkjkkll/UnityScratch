using System;
using System.Collections.Generic;
using BaseFramework.Module;
using Cysharp.Threading.Tasks;
using Luban;
using UnityEngine;
using YooAsset;

namespace GameConfig
{
    /// <summary>
    /// 配置表运行时入口：从 YooAsset 包中按标签取出全部 bin 数据，构造 <see cref="Tables"/>。
    /// 只负责加载，业务模块可以直接通过 <see cref="Tables"/> 读取配置。
    /// </summary>
    public sealed class ConfigModule : IModule
    {
        /// <summary>
        /// 收集器分组上配置的资源标签，必须与 BundleCollectorSetting 中 Config 分组的 AssetTags 一致。
        /// </summary>
        public const string AssetTag = "config";

        private readonly List<AssetHandle> _handles = new();
        private readonly Dictionary<string, byte[]> _files = new(StringComparer.Ordinal);
        private Tables _tables;

        public bool IsLoaded => _tables != null;

        /// <summary>
        /// 已加载的配置表集合，调用链为 <c>ConfigModule.Instance.Tables.TbItem</c>。
        /// 未加载时访问会抛异常，用于尽早暴露启动流程缺失。
        /// </summary>
        public Tables Tables => _tables ?? throw new InvalidOperationException("ConfigModule has not been initialized.");

        /// <summary>
        /// 业务侧静态入口：从模块仓库取已注册的实例，未注册或仓库已关闭时抛异常。
        /// </summary>
        public static ConfigModule Instance => ModuleRepository.Require<ConfigModule>();

        /// <summary>
        /// 从包中加载全部配置数据并构造表。重复调用是幂等的，只会在主线程使用。
        /// </summary>
        public async UniTask InitializeAsync(ResourcePackage package, Action<int, int> onFileLoaded = null)
        {
            if (IsLoaded)
            {
                return;
            }

            if (package == null)
            {
                throw new ArgumentNullException(nameof(package));
            }

            var infos = package.GetAssetInfos(AssetTag);
            if (infos == null || infos.Length == 0)
            {
                throw new InvalidOperationException($"未找到标签为 \"{AssetTag}\" 的配置资源，请检查 YooAsset 分组 Config 的 AssetTags 是否配置为 {AssetTag}。");
            }

            var loaded = new List<AssetHandle>(infos.Length);
            try
            {
                for (int i = 0; i < infos.Length; i++)
                {
                    var info = infos[i];
                    var handle = await LoadOneAsync(package, info.Address);
                    loaded.Add(handle);

                    if (!(handle.AssetObject is TextAsset text))
                    {
                        throw new InvalidOperationException($"配置资源不是 TextAsset: {info.Address}");
                    }

                    _files[info.Address] = text.bytes;
                    onFileLoaded?.Invoke(i + 1, infos.Length);
                }

                _tables = BuildTables(_files);
                _handles.AddRange(loaded);
            }
            catch
            {
                for (int i = 0; i < loaded.Count; i++)
                {
                    loaded[i].Release();
                }
                _files.Clear();
                throw;
            }
        }

        /// <summary>
        /// 由“loader key → bin 字节”的字典构造表。loader key 与 Luban 生成的代码一致，
        /// 也就是数据文件名去掉扩展名（例如 item_tbitem）。
        /// </summary>
        public static Tables BuildTables(IReadOnlyDictionary<string, byte[]> files)
        {
            if (files == null)
            {
                throw new ArgumentNullException(nameof(files));
            }

            return new Tables(key =>
            {
                if (files.TryGetValue(key, out var bytes) == false)
                {
                    throw new InvalidOperationException($"配置数据缺失: {key}");
                }

                return new ByteBuf(bytes);
            });
        }

        public void Dispose()
        {
            for (int i = 0; i < _handles.Count; i++)
            {
                try
                {
                    _handles[i].Release();
                }
                catch (Exception exception)
                {
                    Debug.LogError($"释放配置资源失败: {exception}");
                }
            }

            _handles.Clear();
            _files.Clear();
            _tables = null;
        }

        private static async UniTask<AssetHandle> LoadOneAsync(ResourcePackage package, string address)
        {
            var handle = package.LoadAssetAsync<TextAsset>(address);
            await handle;

            if (handle.Status != EOperationStatus.Succeeded)
            {
                var error = handle.Error;
                handle.Release();
                throw new InvalidOperationException($"加载配置资源失败: {address}, {error}");
            }

            return handle;
        }
    }
}
