using System;

// 本文件定义普通 C# 对象的创建、租出、归还和销毁策略，以及委托式便捷实现。
namespace BaseFramework.Pooling
{
    /// <summary>
    /// 描述普通对象从创建到销毁的完整池化生命周期。
    /// 回调由池串行调用，实现不应自行把同一对象归还两次。
    /// </summary>
    /// <typeparam name="T">被池化的引用类型。</typeparam>
    public interface IPoolPolicy<T> where T : class
    {
        /// <summary>创建一个新的非空实例。</summary>
        T Create();

        /// <summary>实例交给调用方之前执行，用于恢复租出状态。</summary>
        void OnRent(T value);

        /// <summary>租约归还时执行，用于清除上一次使用遗留的数据。</summary>
        void OnReturn(T value);

        /// <summary>实例永久离开池时执行，用于释放其持有的资源。</summary>
        void Destroy(T value);
    }

    /// <summary>
    /// 使用委托快速构造 <see cref="IPoolPolicy{T}"/>，适合不希望业务类型依赖框架接口的场景。
    /// </summary>
    public sealed class DelegatePoolPolicy<T> : IPoolPolicy<T> where T : class
    {
        private readonly Func<T> _create;
        private readonly Action<T> _onRent;
        private readonly Action<T> _onReturn;
        private readonly Action<T> _destroy;

        public DelegatePoolPolicy(
            Func<T> create,
            Action<T> onRent = null,
            Action<T> onReturn = null,
            Action<T> destroy = null)
        {
            _create = create ?? throw new ArgumentNullException(nameof(create));
            _onRent = onRent;
            _onReturn = onReturn;
            _destroy = destroy;
        }

        public T Create() => _create();
        public void OnRent(T value) => _onRent?.Invoke(value);
        public void OnReturn(T value) => _onReturn?.Invoke(value);
        public void Destroy(T value) => _destroy?.Invoke(value);
    }

    /// <summary>
    /// 默认策略只负责通过公共无参构造函数创建对象；其余生命周期回调为空操作。
    /// 反射只发生在池需要扩容时，不发生在复用已有对象的路径上。
    /// </summary>
    internal sealed class DefaultPoolPolicy<T> : IPoolPolicy<T> where T : class
    {
        public DefaultPoolPolicy()
        {
            var type = typeof(T);
            if (type.IsAbstract || type.GetConstructor(Type.EmptyTypes) == null)
                throw new PoolException($"Type {type.FullName} has no public parameterless constructor. Configure a pool policy before renting it.");
        }

        public T Create() => Activator.CreateInstance<T>();
        public void OnRent(T value) { }
        public void OnReturn(T value) { }
        public void Destroy(T value) { }
    }
}
