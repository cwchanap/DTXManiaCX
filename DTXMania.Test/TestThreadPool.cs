using System.Runtime.CompilerServices;
using System.Threading;

namespace DTXMania.Test;

/// <summary>
/// Some tests hold a pool thread on purpose until they are released. The pool adds threads
/// slowly beyond its minimum (one per core), so on a small CI runner that delayed unrelated
/// tests past their timeouts.
/// </summary>
internal static class TestThreadPool
{
    [ModuleInitializer]
    internal static void RaiseMinimum() => ThreadPool.SetMinThreads(64, 64);
}
