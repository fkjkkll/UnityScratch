using System.Runtime.CompilerServices;

// 测试程序集需要访问资源提供器和池条目，以便用假句柄覆盖并发与释放边界。
[assembly: InternalsVisibleTo("BaseFramework.Tests")]
