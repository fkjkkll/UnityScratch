using UnityEngine;
using UnityEngine.SceneManagement;

// 本文件定义预制体每次 Spawn 的场景、父节点和 Transform 参数。
namespace BaseFramework.Pooling
{
    /// <summary>
    /// 单次预制体 Spawn 的摆放参数。未指定 Parent 时，实例会被移动到指定 Scene；
    /// Scene 无效时使用调用时的活动场景。
    /// </summary>
    public readonly struct SpawnOptions
    {
        public Transform Parent { get; }
        public Vector3 Position { get; }
        public Quaternion Rotation { get; }
        public bool WorldPositionStays { get; }
        public Scene Scene { get; }

        public SpawnOptions(
            Vector3 position,
            Quaternion rotation,
            Transform parent = null,
            bool worldPositionStays = false,
            Scene scene = default)
        {
            Parent = parent;
            Position = position;
            Rotation = rotation;
            WorldPositionStays = worldPositionStays;
            Scene = scene;
        }

        /// <summary>零位置、单位旋转且不指定父节点和场景的默认参数。</summary>
        public static SpawnOptions Default => new SpawnOptions(Vector3.zero, Quaternion.identity);
    }
}
