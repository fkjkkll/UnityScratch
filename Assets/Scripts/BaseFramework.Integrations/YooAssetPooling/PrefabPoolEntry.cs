using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.SceneManagement;

// 本文件实现单个 YooAsset 预制体池的异步加载状态机、实例条目和租约归还逻辑。
namespace BaseFramework.Pooling.YooAsset
{
    /// <summary>
    /// 一个 <see cref="PrefabPoolKey"/> 对应的完整运行时池。它拥有唯一资源句柄、全部实例条目和共享加载完成源，
    /// 负责把调用方取消与公共加载隔离，并确保最后一个活跃实例销毁后才释放资源句柄。
    /// </summary>
    internal sealed class PrefabPoolEntry
    {
        private readonly PrefabPoolKey _key;
        private readonly IPrefabAssetProvider _provider;
        private readonly PoolCapacityOptions _capacityOptions;
        private readonly int _prewarmBatchSize;
        private readonly Func<Transform> _getPoolRoot;
        private readonly Action<PrefabPoolEntry> _onDisposed;
        private readonly Stack<InstanceEntry> _idle;
        private readonly List<InstanceEntry> _entries;

        private PoolState _state = PoolState.Active;
        private IPrefabAssetHandle _assetHandle;
        private UniTaskCompletionSource _loadCompletion;
        private int _activeCount;
        private long _totalCreated;
        private long _totalDestroyed;
        private long _hitCount;
        private long _missCount;

        public PrefabPoolKey Key => _key;
        public PoolState State => _state;

        public PrefabPoolEntry(
            PrefabPoolKey key,
            IPrefabAssetProvider provider,
            PrefabPoolOptions options,
            Func<Transform> getPoolRoot,
            Action<PrefabPoolEntry> onDisposed)
        {
            _key = key;
            _provider = provider ?? throw new ArgumentNullException(nameof(provider));
            var frozenOptions = (options ?? throw new ArgumentNullException(nameof(options))).CopyAndValidate();
            _capacityOptions = frozenOptions.Capacity;
            _prewarmBatchSize = frozenOptions.PrewarmBatchSize;
            _getPoolRoot = getPoolRoot ?? throw new ArgumentNullException(nameof(getPoolRoot));
            _onDisposed = onDisposed;
            _idle = new Stack<InstanceEntry>(Math.Max(0, _capacityOptions.InitialCapacity));
            _entries = new List<InstanceEntry>(Math.Max(0, _capacityOptions.InitialCapacity));
        }

        public async UniTask<PooledGameObject> SpawnAsync(SpawnOptions options, CancellationToken cancellationToken)
        {
            // 所有首次并发请求都会等待同一个 completion；调用方取消只包装自己的等待。
            await EnsureLoadedAsync(cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();

            var lease = Rent(options);
            if (cancellationToken.IsCancellationRequested)
            {
                lease.Dispose();
                cancellationToken.ThrowIfCancellationRequested();
            }

            return new PooledGameObject(lease);
        }

        public async UniTask PrewarmAsync(int count, PrewarmOptions options, CancellationToken cancellationToken)
        {
            if (count < 0 || count > _capacityOptions.MaxRetained || count > _capacityOptions.MaxActive)
                throw new ArgumentOutOfRangeException(nameof(count));

            await EnsureLoadedAsync(cancellationToken);
            await PrewarmReadyAsync(count, options.ResolveBatchSize(_prewarmBatchSize), cancellationToken);
        }

        public void ClearIdle()
        {
            EnsureNotDisposed();
            while (_idle.Count > 0)
                DestroyEntry(_idle.Pop());
        }

        public void Retire()
        {
            if (_state == PoolState.Retiring || _state == PoolState.Disposed)
                return;

            _state = PoolState.Retiring;
            // 阻止仍在等待加载的调用方继续 Spawn；共享句柄的实际释放由退役完成条件决定。
            _loadCompletion?.TrySetException(new ObjectDisposedException(_key.ToString(), "Prefab pool is retiring."));

            while (_idle.Count > 0)
                DestroyEntry(_idle.Pop());

            TryCompleteRetirement();
        }

        public void ForceDispose()
        {
            if (_state == PoolState.Disposed)
                return;

            _state = PoolState.Disposed;
            _loadCompletion?.TrySetException(new ObjectDisposedException(_key.ToString(), "Prefab pool was disposed."));
            _idle.Clear();

            // 框架关闭采用强制语义，连同仍被业务持有的活跃 GameObject 一起销毁并使租约失效。
            for (var i = _entries.Count - 1; i >= 0; i--)
                DestroyEntry(_entries[i]);

            _activeCount = 0;
            ReleaseAssetHandle();
            _onDisposed?.Invoke(this);
        }

        public PoolSnapshot GetSnapshot()
        {
            return new PoolSnapshot(
                _key.ToString(),
                _state,
                _activeCount,
                _idle.Count,
                _totalCreated,
                _totalDestroyed,
                _hitCount,
                _missCount,
                _assetHandle?.IsValid);
        }

        private async UniTask EnsureLoadedAsync(CancellationToken cancellationToken)
        {
            if (_state == PoolState.Ready)
                return;
            if (_state == PoolState.Retiring || _state == PoolState.Disposed)
                throw new ObjectDisposedException(_key.ToString(), $"Prefab pool is {_state}.");

            if (_state == PoolState.Active)
                BeginLoad();

            // AttachExternalCancellation 不会取消底层 completion，因此其他请求仍能共享同一次资源加载。
            var completion = _loadCompletion;
            if (completion == null)
                throw new PoolException($"Prefab pool '{_key}' has no active load operation.");

            await completion.Task.AttachExternalCancellation(cancellationToken);
            if (_state != PoolState.Ready)
                throw new PoolException($"Prefab pool '{_key}' did not enter the Ready state after loading.");
        }

        private void BeginLoad()
        {
            // 在发布 completion 后再创建句柄，使同步抛错也能以同一个异常结果通知本次调用。
            _state = PoolState.Loading;
            _loadCompletion = new UniTaskCompletionSource();
            try
            {
                _assetHandle = _provider.Load(_key.Location);
                if (_assetHandle == null)
                    throw new PoolException($"Asset provider for '{_key}' returned a null handle.");
                WatchLoadAsync(_assetHandle, _loadCompletion).Forget();
            }
            catch (Exception exception)
            {
                _state = PoolState.Active;
                ReleaseAssetHandle();
                _loadCompletion.TrySetException(new PrefabPoolLoadException(_key, exception.Message, exception));
            }
        }

        private async UniTaskVoid WatchLoadAsync(IPrefabAssetHandle handle, UniTaskCompletionSource completion)
        {
            try
            {
                await UniTask.WaitUntil(() => !handle.IsValid || handle.IsDone);

                if (!ReferenceEquals(_assetHandle, handle) || _state != PoolState.Loading)
                    return;

                if (!handle.IsValid || !handle.Succeeded)
                {
                    var error = handle.Error;
                    _state = PoolState.Active;
                    ReleaseAssetHandle();
                    completion.TrySetException(new PrefabPoolLoadException(_key, error));
                    return;
                }

                _state = PoolState.Ready;
                // 初始容量属于池建立的一部分；完成前所有 Spawn 仍等待共享 completion。
                if (_capacityOptions.InitialCapacity > 0)
                    await PrewarmReadyAsync(_capacityOptions.InitialCapacity, _prewarmBatchSize, CancellationToken.None);

                if (_state == PoolState.Ready)
                    completion.TrySetResult();
            }
            catch (Exception exception)
            {
                if (!ReferenceEquals(_assetHandle, handle))
                    return;

                if (_state == PoolState.Loading || _state == PoolState.Ready)
                    _state = PoolState.Active;
                DestroyAllEntries();
                ReleaseAssetHandle();
                completion.TrySetException(new PrefabPoolLoadException(_key, exception.Message, exception));
            }
        }

        private async UniTask PrewarmReadyAsync(int count, int batchSize, CancellationToken cancellationToken)
        {
            var createdInBatch = 0;
            while (_idle.Count < count)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (_state != PoolState.Ready)
                    throw new ObjectDisposedException(_key.ToString(), $"Prefab pool is {_state}.");
                if (_entries.Count >= _capacityOptions.MaxActive)
                    throw new PoolExhaustedException($"Prefab pool '{_key}' reached MaxActive ({_capacityOptions.MaxActive}) while prewarming.");

                _idle.Push(CreateEntry());
                createdInBatch++;
                if (createdInBatch >= batchSize && _idle.Count < count)
                {
                    // YooAsset 当前版本最终仍可能同步 Instantiate，主动让帧避免预热形成尖峰。
                    createdInBatch = 0;
                    await UniTask.Yield(cancellationToken);
                }
            }
        }

        private PoolLease<GameObject> Rent(SpawnOptions options)
        {
            if (_state != PoolState.Ready)
                throw new ObjectDisposedException(_key.ToString(), $"Prefab pool is {_state}.");
            if (_activeCount >= _capacityOptions.MaxActive)
                throw new PoolExhaustedException($"Prefab pool '{_key}' reached MaxActive ({_capacityOptions.MaxActive}).");

            InstanceEntry entry = null;
            while (_idle.Count > 0 && entry == null)
            {
                var candidate = _idle.Pop();
                // Unity 对象可能被业务直接 Destroy；在重新租出前剔除这类空壳条目。
                if (candidate.Value == null)
                {
                    RemoveExternallyDestroyedEntry(candidate);
                    continue;
                }
                entry = candidate;
                _hitCount++;
            }

            if (entry == null)
            {
                if (_capacityOptions.OverflowBehavior == PoolOverflowBehavior.Reject)
                    throw new PoolExhaustedException($"Prefab pool '{_key}' has no idle instance and is configured to reject growth.");
                entry = CreateEntry();
                _missCount++;
            }

            entry.MarkRented();
            _activeCount++;
            try
            {
                PrepareForSpawn(entry, options);
            }
            catch
            {
                DestroyEntry(entry);
                throw;
            }

            return new PoolLease<GameObject>(entry, entry.Generation);
        }

        private InstanceEntry CreateEntry()
        {
            var gameObject = _assetHandle?.InstantiateInactive(_getPoolRoot());
            if (gameObject == null)
                throw new PoolException($"Failed to instantiate prefab for pool '{_key}'.");

            gameObject.SetActive(false);
            var behaviours = gameObject.GetComponentsInChildren<MonoBehaviour>(true);
            var callbacks = new List<IPoolable>(behaviours.Length);
            foreach (var behaviour in behaviours)
            {
                if (behaviour is IPoolable poolable)
                    callbacks.Add(poolable);
            }

            // 组件树只在首次实例化时扫描，后续 Spawn/Despawn 直接遍历缓存数组。
            var entry = new InstanceEntry(this, gameObject, callbacks.ToArray());
            _entries.Add(entry);
            _totalCreated++;
            return entry;
        }

        private void PrepareForSpawn(InstanceEntry entry, SpawnOptions options)
        {
            var gameObject = entry.Value;
            var transform = gameObject.transform;
            if (options.Parent != null)
            {
                transform.SetParent(options.Parent, options.WorldPositionStays);
            }
            else
            {
                transform.SetParent(null, options.WorldPositionStays);
                var targetScene = options.Scene.IsValid() && options.Scene.isLoaded
                    ? options.Scene
                    : SceneManager.GetActiveScene();
                if (targetScene.IsValid() && targetScene.isLoaded && gameObject.scene != targetScene)
                    SceneManager.MoveGameObjectToScene(gameObject, targetScene);
            }

            transform.SetPositionAndRotation(options.Position, options.Rotation);
            // IPoolable 约定在对象激活后收到 OnSpawned，便于访问已启用的其他组件。
            gameObject.SetActive(true);
            foreach (var callback in entry.Callbacks)
                callback.OnSpawned();

            if (entry.IsDestroyed || _state == PoolState.Disposed)
                throw new ObjectDisposedException(_key.ToString(), "Prefab pool was disposed from an OnSpawned callback.");
        }

        private bool Return(InstanceEntry entry, int generation)
        {
            if (!entry.MatchesLease(generation))
            {
                ReportInvalidReturn(entry, generation);
                return false;
            }

            entry.MarkReturned();

            if (entry.Value == null)
            {
                _activeCount--;
                RemoveExternallyDestroyedEntry(entry);
                TryCompleteRetirement();
                return true;
            }

            // 回调期间仍保留 active 计数，防止 OnDespawned 重入 Retire 时提前释放 AssetHandle。
            var keep = _state == PoolState.Ready;
            foreach (var callback in entry.Callbacks)
            {
                try
                {
                    callback.OnDespawned();
                }
                catch (Exception exception)
                {
                    keep = false;
                    Debug.LogException(exception);
                }
            }

            if (entry.IsDestroyed)
                return true;

            _activeCount--;
            keep = keep && _state == PoolState.Ready;
            if (entry.Value == null)
            {
                RemoveExternallyDestroyedEntry(entry);
                TryCompleteRetirement();
                return true;
            }

            var gameObject = entry.Value;
            // OnDespawned 在对象仍激活时执行；回调结束后才隐藏并移回常驻 PoolRoot。
            gameObject.SetActive(false);
            gameObject.transform.SetParent(_getPoolRoot(), false);

            if (keep && _idle.Count < _capacityOptions.MaxRetained)
                _idle.Push(entry);
            else
                DestroyEntry(entry);

            TryCompleteRetirement();
            return true;
        }

        private void DestroyAllEntries()
        {
            _idle.Clear();
            for (var i = _entries.Count - 1; i >= 0; i--)
                DestroyEntry(_entries[i]);
        }

        private void DestroyEntry(InstanceEntry entry)
        {
            if (entry == null || entry.IsDestroyed)
                return;

            if (entry.IsRented)
                _activeCount--;

            var gameObject = entry.MarkDestroyed();
            _entries.Remove(entry);
            _totalDestroyed++;
            DestroyUnityObject(gameObject);
        }

        private void RemoveExternallyDestroyedEntry(InstanceEntry entry)
        {
            if (entry == null || entry.IsDestroyed)
                return;

            entry.MarkDestroyed();
            _entries.Remove(entry);
            _totalDestroyed++;
            if (_capacityOptions.CollectionCheck)
                Debug.LogWarning($"Pooled instance for '{_key}' was destroyed outside the pool.");
        }

        private void TryCompleteRetirement()
        {
            if (_state != PoolState.Retiring || _activeCount != 0)
                return;

            _state = PoolState.Disposed;
            // Retire 路径只有在 active 为 0 时才能到达这里，确保依赖资源不会先于活跃实例释放。
            ReleaseAssetHandle();
            _onDisposed?.Invoke(this);
        }

        private void ReleaseAssetHandle()
        {
            if (_assetHandle == null)
                return;
            _assetHandle.Release();
            _assetHandle = null;
        }

        private void EnsureNotDisposed()
        {
            if (_state == PoolState.Disposed)
                throw new ObjectDisposedException(_key.ToString());
        }

        private void ReportInvalidReturn(InstanceEntry entry, int generation)
        {
            if (!_capacityOptions.CollectionCheck)
                return;
            Debug.LogWarning($"Ignored invalid return to prefab pool '{_key}'. Lease generation: {generation}, current generation: {entry?.Generation ?? 0}, state: {_state}.");
        }

        private static void DestroyUnityObject(UnityEngine.Object value)
        {
            if (value == null)
                return;
            if (Application.isPlaying)
                UnityEngine.Object.Destroy(value);
            else
                UnityEngine.Object.DestroyImmediate(value);
        }

        /// <summary>
        /// 长期绑定一个实例及其 IPoolable 缓存。租借只推进 Generation，不创建新的引用类型租约对象。
        /// </summary>
        private sealed class InstanceEntry : IPoolLeaseToken<GameObject>
        {
            private readonly PrefabPoolEntry _owner;

            public GameObject Value { get; private set; }
            public IPoolable[] Callbacks { get; }
            public int Generation { get; private set; }
            public bool IsRented { get; private set; }
            public bool IsDestroyed { get; private set; }

            public InstanceEntry(PrefabPoolEntry owner, GameObject value, IPoolable[] callbacks)
            {
                _owner = owner;
                Value = value;
                Callbacks = callbacks ?? Array.Empty<IPoolable>();
            }

            public void MarkRented()
            {
                // 世代号阻止上一次 Spawn 遗留的 PooledGameObject 副本归还当前实例。
                Generation = unchecked(Generation + 1);
                if (Generation == 0)
                    Generation = 1;
                IsRented = true;
            }

            public void MarkReturned()
            {
                IsRented = false;
            }

            public GameObject MarkDestroyed()
            {
                var value = Value;
                Value = null;
                IsRented = false;
                IsDestroyed = true;
                return value;
            }

            public bool MatchesLease(int generation)
            {
                return !IsDestroyed && IsRented && Generation == generation && _owner._state != PoolState.Disposed;
            }

            public bool IsValid(int generation)
            {
                return MatchesLease(generation) && Value != null;
            }

            public bool TryReturn(int generation)
            {
                return _owner.Return(this, generation);
            }
        }
    }
}
