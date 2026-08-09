using System;
using System.Collections;
using System.Threading;
using Cysharp.Threading.Tasks;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

// 本文件通过可控假资源句柄验证预制体池的共享加载、取消隔离、重试和句柄释放顺序。
namespace BaseFramework.Pooling.YooAsset.Tests
{
    /// <summary>YooAsset 预制体池异步边界的 EditMode 测试。</summary>
    public sealed class PrefabPoolTests
    {
        [UnityTest]
        public IEnumerator ConcurrentSpawnsShareOneLoad() => UniTask.ToCoroutine(async () =>
        {
            var context = CreateContext();
            try
            {
                var firstTask = context.Pool.SpawnAsync(SpawnOptions.Default, CancellationToken.None);
                var secondTask = context.Pool.SpawnAsync(SpawnOptions.Default, CancellationToken.None);
                Assert.That(context.Provider.LoadCount, Is.EqualTo(1));

                context.Provider.LastHandle.CompleteSuccess();
                var first = await firstTask;
                var second = await secondTask;

                var snapshot = context.Pool.GetSnapshot();
                Assert.That(snapshot.ActiveCount, Is.EqualTo(2));
                Assert.That(snapshot.TotalCreated, Is.EqualTo(2));

                first.Dispose();
                second.Dispose();
                Assert.That(context.Pool.GetSnapshot().IdleCount, Is.EqualTo(2));
            }
            finally
            {
                context.Dispose();
            }
        });

        [UnityTest]
        public IEnumerator CancelledWaiterDoesNotCancelSharedLoad() => UniTask.ToCoroutine(async () =>
        {
            var context = CreateContext();
            var cancellation = new CancellationTokenSource();
            try
            {
                var cancelledTask = context.Pool.SpawnAsync(SpawnOptions.Default, cancellation.Token);
                var survivingTask = context.Pool.SpawnAsync(SpawnOptions.Default, CancellationToken.None);

                cancellation.Cancel();
                try
                {
                    await cancelledTask;
                    Assert.Fail("Expected the cancelled spawn to throw.");
                }
                catch (OperationCanceledException)
                {
                }

                context.Provider.LastHandle.CompleteSuccess();
                var lease = await survivingTask;
                Assert.That(context.Provider.LoadCount, Is.EqualTo(1));
                Assert.That(context.Pool.GetSnapshot().ActiveCount, Is.EqualTo(1));
                lease.Dispose();
            }
            finally
            {
                cancellation.Dispose();
                context.Dispose();
            }
        });

        [UnityTest]
        public IEnumerator RetireReleasesHandleAfterLastActiveLease() => UniTask.ToCoroutine(async () =>
        {
            var context = CreateContext();
            try
            {
                var spawnTask = context.Pool.SpawnAsync(SpawnOptions.Default, CancellationToken.None);
                context.Provider.LastHandle.CompleteSuccess();
                var lease = await spawnTask;

                context.Pool.Retire();
                Assert.That(context.Provider.LastHandle.ReleaseCount, Is.EqualTo(0));
                Assert.That(context.Pool.State, Is.EqualTo(PoolState.Retiring));

                lease.Dispose();
                Assert.That(context.Provider.LastHandle.ReleaseCount, Is.EqualTo(1));
                Assert.That(context.Pool.State, Is.EqualTo(PoolState.Disposed));
            }
            finally
            {
                context.Dispose();
            }
        });

        [UnityTest]
        public IEnumerator FailedLoadCanBeRetried() => UniTask.ToCoroutine(async () =>
        {
            var context = CreateContext();
            try
            {
                var failedTask = context.Pool.SpawnAsync(SpawnOptions.Default, CancellationToken.None);
                context.Provider.LastHandle.CompleteFailure("expected failure");
                await UniTask.Yield();

                try
                {
                    await failedTask;
                    Assert.Fail("Expected the failed load to throw.");
                }
                catch (PrefabPoolLoadException)
                {
                }
                Assert.That(context.Provider.LastHandle.ReleaseCount, Is.EqualTo(1));

                var retryTask = context.Pool.SpawnAsync(SpawnOptions.Default, CancellationToken.None);
                Assert.That(context.Provider.LoadCount, Is.EqualTo(2));
                context.Provider.LastHandle.CompleteSuccess();
                var lease = await retryTask;
                lease.Dispose();
            }
            finally
            {
                context.Dispose();
            }
        });

        private static TestContext CreateContext()
        {
            var provider = new FakeProvider("TestPackage");
            var rootObject = new GameObject("Test Pool Root");
            var key = new PrefabPoolKey(provider.PackageName, "Test/Prefab");
            var capacity = new PoolCapacityOptions()
            {
                MaxRetained = 8,
                MaxActive = 8,
                CollectionCheck = false,
            };
            var options = new PrefabPoolOptions(capacity)
            {
                PrewarmBatchSize = 4,
            };
            var pool = new PrefabPoolEntry(key, provider, options, () => rootObject.transform, _ => { });
            return new TestContext(provider, pool, rootObject);
        }

        private sealed class TestContext : IDisposable
        {
            public FakeProvider Provider { get; }
            public PrefabPoolEntry Pool { get; }
            private readonly GameObject _root;

            public TestContext(FakeProvider provider, PrefabPoolEntry pool, GameObject root)
            {
                Provider = provider;
                Pool = pool;
                _root = root;
            }

            public void Dispose()
            {
                Pool.ForceDispose();
                if (_root != null)
                    UnityEngine.Object.DestroyImmediate(_root);
            }
        }

        private sealed class FakeProvider : IPrefabAssetProvider
        {
            // 每次 Load 生成一个由测试手动完成的句柄，从而精确构造并发和失败时序。
            public string PackageName { get; }
            public int LoadCount { get; private set; }
            public FakeHandle LastHandle { get; private set; }

            public FakeProvider(string packageName)
            {
                PackageName = packageName;
            }

            public IPrefabAssetHandle Load(string location)
            {
                LoadCount++;
                LastHandle = new FakeHandle();
                return LastHandle;
            }
        }

        private sealed class FakeHandle : IPrefabAssetHandle
        {
            private bool _succeeded;

            public bool IsValid { get; private set; } = true;
            public bool IsDone { get; private set; }
            public bool Succeeded => IsValid && IsDone && _succeeded;
            public string Error { get; private set; } = string.Empty;
            public int ReleaseCount { get; private set; }

            public void CompleteSuccess()
            {
                _succeeded = true;
                IsDone = true;
            }

            public void CompleteFailure(string error)
            {
                _succeeded = false;
                Error = error;
                IsDone = true;
            }

            public GameObject InstantiateInactive(Transform parent)
            {
                var instance = new GameObject("Fake Pooled Prefab");
                instance.transform.SetParent(parent, false);
                instance.SetActive(false);
                return instance;
            }

            public void Release()
            {
                if (!IsValid)
                    return;
                IsValid = false;
                ReleaseCount++;
            }
        }
    }
}
