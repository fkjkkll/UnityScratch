using System;
using BaseFramework.Module;
using NUnit.Framework;

// 本文件覆盖普通对象池的复用、容量、世代租约、退役和强制关闭不变量。
namespace BaseFramework.Pooling.Tests
{
    /// <summary>普通 C# 对象池的 EditMode 行为测试。</summary>
    public sealed class ObjectPoolTests
    {
        [SetUp]
        public void SetUp()
        {
            ModuleRepository.ResetForTests();
        }

        [TearDown]
        public void TearDown()
        {
            ModuleRepository.ResetForTests();
        }

        [Test]
        public void ReturnedObjectIsReused()
        {
            var pool = CreatePool(new DelegatePoolPolicy<SampleObject>(() => new SampleObject()));

            var firstLease = pool.Rent();
            var first = firstLease.Value;
            firstLease.Dispose();

            var secondLease = pool.Rent();
            Assert.That(secondLease.Value, Is.SameAs(first));
            secondLease.Dispose();
        }

        [Test]
        public void CopiedOldLeaseCannotReturnNewGeneration()
        {
            var pool = CreatePool(new DelegatePoolPolicy<SampleObject>(() => new SampleObject()));

            var firstLease = pool.Rent();
            var copiedLease = firstLease;
            firstLease.Dispose();

            var secondLease = pool.Rent();
            copiedLease.Dispose();

            var snapshot = pool.GetSnapshot();
            Assert.That(snapshot.ActiveCount, Is.EqualTo(1));
            Assert.That(secondLease.IsValid, Is.True);
            secondLease.Dispose();
        }

        [Test]
        public void MaxRetainedDestroysOverflowOnReturn()
        {
            var destroyed = 0;
            var policy = new DelegatePoolPolicy<SampleObject>(
                () => new SampleObject(),
                destroy: _ => destroyed++);
            var pool = CreatePool(policy, options =>
            {
                options.MaxRetained = 1;
                options.MaxActive = 2;
            });

            var first = pool.Rent();
            var second = pool.Rent();
            first.Dispose();
            second.Dispose();

            var snapshot = pool.GetSnapshot();
            Assert.That(snapshot.IdleCount, Is.EqualTo(1));
            Assert.That(snapshot.TotalDestroyed, Is.EqualTo(1));
            Assert.That(destroyed, Is.EqualTo(1));
        }

        [Test]
        public void RejectGrowthRequiresAnIdleObject()
        {
            var capacity = new PoolCapacityOptions()
            {
                InitialCapacity = 1,
                MaxRetained = 1,
                MaxActive = 2,
                OverflowBehavior = PoolOverflowBehavior.Reject,
                CollectionCheck = false,
            };
            var options = new ObjectPoolOptions<SampleObject>(
                new DelegatePoolPolicy<SampleObject>(() => new SampleObject()), capacity);
            var pool = new ObjectPool<SampleObject>(options.CopyAndValidate(), _ => { });
            pool.Prewarm(1);

            var lease = pool.Rent();
            Assert.Throws<PoolExhaustedException>(() => pool.Rent());
            lease.Dispose();
        }

        [Test]
        public void RetiringPoolDisposesAfterLastLeaseReturns()
        {
            var pool = CreatePool(new DelegatePoolPolicy<SampleObject>(() => new SampleObject()));
            var lease = pool.Rent();

            pool.Retire();
            Assert.That(pool.State, Is.EqualTo(PoolState.Retiring));
            Assert.Throws<ObjectDisposedException>(() => pool.Rent());

            lease.Dispose();
            Assert.That(pool.State, Is.EqualTo(PoolState.Disposed));
            Assert.That(lease.IsValid, Is.False);
        }

        [Test]
        public void ForceDisposeInvalidatesActiveLease()
        {
            var destroyed = 0;
            var pool = CreatePool(new DelegatePoolPolicy<SampleObject>(
                () => new SampleObject(),
                destroy: _ => destroyed++));
            var lease = pool.Rent();

            pool.ForceDispose();

            Assert.That(lease.IsValid, Is.False);
            Assert.That(destroyed, Is.EqualTo(1));
            Assert.That(pool.GetSnapshot().ActiveCount, Is.EqualTo(0));
        }

        [Test]
        public void LifecycleCallbacksRunInOrder()
        {
            var calls = string.Empty;
            var pool = CreatePool(new DelegatePoolPolicy<SampleObject>(
                () =>
                {
                    calls += "create>";
                    return new SampleObject();
                },
                _ => calls += "rent>",
                _ => calls += "return>",
                _ => calls += "destroy>"));

            var lease = pool.Rent();
            lease.Dispose();
            pool.ForceDispose();

            Assert.That(calls, Is.EqualTo("create>rent>return>destroy>"));
        }

        [Test]
        public void IndependentPoolsCanShareTypeWithoutSharingState()
        {
            var first = Pool.Create(CreateOptions(), "Combat");
            var second = Pool.Create(CreateOptions(), "UI");

            Assert.That(first.Key, Is.Not.EqualTo(second.Key));
            Assert.That(first.State, Is.EqualTo(PoolState.Active));
            Assert.That(second.State, Is.EqualTo(PoolState.Active));

            using var firstLease = first.Rent();
            using var secondLease = second.Rent();
            Assert.That(firstLease.Value, Is.Not.SameAs(secondLease.Value));
            Assert.Throws<PoolExhaustedException>(() => first.Rent());
            Assert.Throws<PoolExhaustedException>(() => second.Rent());
        }

        [Test]
        public void DisposingIndependentPoolDoesNotAffectAnotherPoolOfSameType()
        {
            var first = Pool.Create(CreateOptions(), "First");
            var second = Pool.Create(CreateOptions(), "Second");
            var firstLease = first.Rent();
            var secondLease = second.Rent();

            first.Dispose();

            Assert.That(first.State, Is.EqualTo(PoolState.Disposed));
            Assert.That(firstLease.IsValid, Is.False);
            Assert.Throws<ObjectDisposedException>(() => first.Rent());
            Assert.That(secondLease.IsValid, Is.True);
            Assert.That(second.State, Is.EqualTo(PoolState.Active));

            secondLease.Dispose();
            second.Dispose();
        }

        [Test]
        public void RetiringIndependentPoolWaitsForActiveLease()
        {
            var pool = Pool.Create(CreateOptions(), "Retiring");
            var lease = pool.Rent();

            pool.Retire();

            Assert.That(pool.State, Is.EqualTo(PoolState.Retiring));
            Assert.That(lease.IsValid, Is.True);
            Assert.Throws<ObjectDisposedException>(() => pool.Rent());

            lease.Dispose();
            Assert.That(pool.State, Is.EqualTo(PoolState.Disposed));
        }

        [Test]
        public void IndependentPoolDoesNotReplaceGlobalPool()
        {
            Pool.Configure(new ObjectPoolOptions<SampleObject>(
                new DelegatePoolPolicy<SampleObject>(() => new SampleObject())));
            var independent = Pool.Create(CreateOptions(), "Independent");

            Assert.That(Pool.Exists<SampleObject>(), Is.True);
            using var globalLease = Pool.Rent<SampleObject>();
            using var independentLease = independent.Rent();
            Assert.That(globalLease.Value, Is.Not.SameAs(independentLease.Value));

            independent.Dispose();
        }

        private static ObjectPool<SampleObject> CreatePool(
            IPoolPolicy<SampleObject> policy,
            Action<PoolCapacityOptions> configure = null)
        {
            var capacity = new PoolCapacityOptions
            {
                InitialCapacity = 0,
                MaxRetained = 8,
                MaxActive = 8,
                OverflowBehavior = PoolOverflowBehavior.Create,
                CollectionCheck = false,
            };
            configure?.Invoke(capacity);
            var options = new ObjectPoolOptions<SampleObject>(policy, capacity);
            return new ObjectPool<SampleObject>(options.CopyAndValidate(), _ => { });
        }

        private static ObjectPoolOptions<SampleObject> CreateOptions()
        {
            // 独立池测试需要按需创建（Create），再由 MaxActive 制造耗尽；Reject 语义要求先 Prewarm。
            var capacity = new PoolCapacityOptions()
            {
                MaxRetained = 1,
                MaxActive = 1,
                OverflowBehavior = PoolOverflowBehavior.Create,
                CollectionCheck = true,
            };
            return new ObjectPoolOptions<SampleObject>(
                new DelegatePoolPolicy<SampleObject>(() => new SampleObject()), capacity);
        }

        private sealed class SampleObject
        {
        }
    }
}
