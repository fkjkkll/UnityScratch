using System;

// 本文件定义预制体池的稳定强类型键，避免不同 YooAsset 包中的同名地址发生冲突。
namespace BaseFramework.Pooling.YooAsset
{
    /// <summary>
    /// 唯一标识一个 YooAsset 预制体池，由资源包名和规范化后的资源地址共同组成。
    /// 比较使用 Ordinal 规则，大小写是否有效由 YooAsset 地址规则决定。
    /// </summary>
    public readonly struct PrefabPoolKey : IEquatable<PrefabPoolKey>
    {
        /// <summary>YooAsset 资源包名称。</summary>
        public string PackageName { get; }

        /// <summary>统一使用正斜杠的资源地址。</summary>
        public string Location { get; }

        /// <summary>创建并规范化一个预制体池键。</summary>
        public PrefabPoolKey(string packageName, string location)
        {
            if (string.IsNullOrWhiteSpace(packageName))
                throw new ArgumentException("Package name cannot be empty.", nameof(packageName));
            if (string.IsNullOrWhiteSpace(location))
                throw new ArgumentException("Location cannot be empty.", nameof(location));

            PackageName = packageName.Trim();
            Location = location.Trim().Replace('\\', '/');
        }

        public bool Equals(PrefabPoolKey other)
        {
            return string.Equals(PackageName, other.PackageName, StringComparison.Ordinal)
                   && string.Equals(Location, other.Location, StringComparison.Ordinal);
        }

        public override bool Equals(object obj) => obj is PrefabPoolKey other && Equals(other);

        public override int GetHashCode()
        {
            unchecked
            {
                return ((PackageName != null ? StringComparer.Ordinal.GetHashCode(PackageName) : 0) * 397)
                       ^ (Location != null ? StringComparer.Ordinal.GetHashCode(Location) : 0);
            }
        }

        public override string ToString() => $"{PackageName}:{Location}";

        public static bool operator ==(PrefabPoolKey left, PrefabPoolKey right) => left.Equals(right);
        public static bool operator !=(PrefabPoolKey left, PrefabPoolKey right) => !left.Equals(right);

        internal void EnsureValid()
        {
            // default(PrefabPoolKey) 会绕过构造函数，因此所有公共入口都需要再次验证。
            if (string.IsNullOrEmpty(PackageName) || string.IsNullOrEmpty(Location))
                throw new ArgumentException("Prefab pool key is not initialized.");
        }
    }
}
