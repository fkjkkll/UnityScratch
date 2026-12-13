using UnityEngine;

namespace GameLogic.Launch
{
    /// <summary>最近一次启动的结果，供占位场景展示；进程内有效。</summary>
    public static class BootReport
    {
        public static bool HasValue { get; private set; }
        public static string PackageVersion { get; private set; }
        public static int TbItemCount { get; private set; }
        public static long ElapsedMs { get; private set; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void Reset()
        {
            HasValue = false;
            PackageVersion = null;
            TbItemCount = 0;
            ElapsedMs = 0;
        }

        public static void Set(string packageVersion, int tbItemCount, long elapsedMs)
        {
            PackageVersion = packageVersion;
            TbItemCount = tbItemCount;
            ElapsedMs = elapsedMs;
            HasValue = true;
        }
    }
}
