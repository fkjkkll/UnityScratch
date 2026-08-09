using System;

namespace BaseFramework.Pooling
{
    /// <summary>
    /// 普通对象池的完整配置。未指定 Policy 时，仅具有公共无参构造函数的类型可以使用默认策略。
    /// </summary>
    public sealed class ObjectPoolOptions<T> where T : class
    {
        public PoolCapacityOptions Capacity { get; }
        public IPoolPolicy<T> Policy { get; }

        public ObjectPoolOptions()
        {
            Capacity = new PoolCapacityOptions();
        }

        public ObjectPoolOptions(IPoolPolicy<T> policy) : this()
        {
            Policy = policy ?? throw new ArgumentNullException(nameof(policy));
        }

        internal ObjectPoolOptions(IPoolPolicy<T> policy, PoolCapacityOptions capacity)
        {
            Policy = policy ?? throw new ArgumentNullException(nameof(policy));
            Capacity = capacity ?? throw new ArgumentNullException(nameof(capacity));
        }

        internal ObjectPoolOptions<T> CopyAndValidate()
        {
            var capacity = Capacity.CopyAndValidate();
            var policy = Policy ?? new DefaultPoolPolicy<T>();

            return new ObjectPoolOptions<T>(policy, capacity);
        }
    }
}