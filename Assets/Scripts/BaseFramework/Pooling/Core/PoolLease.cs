using System;

// 本文件定义无每次分配的值类型租约，以及不同池实现共同遵守的内部租约令牌契约。
namespace BaseFramework.Pooling
{
    /// <summary>
    /// 由长期存在的池条目实现。租约只保存该令牌和取得租约时的世代号，
    /// 因而普通对象池和预制体池可以复用同一套有效性检查。
    /// </summary>
    internal interface IPoolLeaseToken<out T> where T : class
    {
        T Value { get; }
        bool IsValid(int generation);
        bool TryReturn(int generation);
    }

    /// <summary>
    /// 一个对象的临时使用权。该结构体可以被复制，但只有仍与条目当前世代匹配的租约才能成功归还；
    /// 因此旧副本不会误归还对象的下一次租借。
    /// </summary>
    /// <typeparam name="T">租借对象的类型。</typeparam>
    public readonly struct PoolLease<T> : IDisposable where T : class
    {
        private readonly IPoolLeaseToken<T> _token;
        private readonly int _generation;

        internal PoolLease(IPoolLeaseToken<T> token, int generation)
        {
            _token = token ?? throw new ArgumentNullException(nameof(token));
            _generation = generation;
        }

        /// <summary>租约是否仍指向当前这一轮租借中的有效对象。</summary>
        public bool IsValid => _token != null && _token.IsValid(_generation);

        /// <summary>
        /// 获取租借对象。租约已归还、池已关闭或对象已失效时抛出异常，
        /// 避免业务代码继续操作已经回到池中的实例。
        /// </summary>
        public T Value
        {
            get
            {
                if (!IsValid)
                    throw new ObjectDisposedException(nameof(PoolLease<T>), "The pool lease is no longer valid.");
                return _token.Value;
            }
        }

        /// <summary>
        /// 尝试把对象归还给原池。重复调用和陈旧副本由令牌的世代校验安全拒绝。
        /// </summary>
        public void Dispose()
        {
            _token?.TryReturn(_generation);
        }
    }
}
