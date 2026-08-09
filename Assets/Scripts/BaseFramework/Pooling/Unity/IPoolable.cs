// 本文件定义预制体组件可选实现的池化生命周期契约。
namespace BaseFramework.Pooling
{
    /// <summary>
    /// 允许预制体组件在实例激活后和失活前清理自身状态。
    /// 实现会在实例首次创建时被扫描并缓存，后续 Spawn/Despawn 不再遍历组件树。
    /// </summary>
    public interface IPoolable
    {
        /// <summary>实例已完成父节点、场景和 Transform 设置并被激活后调用。</summary>
        void OnSpawned();

        /// <summary>实例即将失活并返回隐藏 PoolRoot 前调用。</summary>
        void OnDespawned();
    }
}
