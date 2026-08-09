using System;
using UnityEngine;

// 本文件为 GameObject 租约提供 Unity 友好的强类型包装和快捷属性。
namespace BaseFramework.Pooling
{
    /// <summary>
    /// 一个池化 GameObject 的临时使用权。Dispose 后不得继续访问 GameObject 或 Transform；
    /// 复制该结构体仍受底层世代校验保护。
    /// </summary>
    public readonly struct PooledGameObject : IDisposable
    {
        private readonly PoolLease<GameObject> _lease;

        internal PooledGameObject(PoolLease<GameObject> lease)
        {
            _lease = lease;
        }

        /// <summary>租约和对应 Unity 对象当前是否都有效。</summary>
        public bool IsValid => _lease.IsValid;

        /// <summary>获取池化实例；租约无效时抛出异常。</summary>
        public GameObject GameObject => _lease.Value;

        /// <summary>获取池化实例的 Transform。</summary>
        public Transform Transform => GameObject.transform;

        /// <summary>把实例归还给创建它的预制体池。</summary>
        public void Dispose()
        {
            _lease.Dispose();
        }
    }
}
