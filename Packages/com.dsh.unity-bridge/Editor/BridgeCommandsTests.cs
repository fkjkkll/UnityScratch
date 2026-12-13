using System.Collections.Generic;

namespace Dsh.UnityBridge
{
    /// <summary>Test-runner commands: start a run and poll its result.</summary>
    internal static partial class BridgeCommands
    {
        static void RegisterTestCommands(Dictionary<string, CommandSpec> map)
        {
            Add(map, "run_tests", "Run EditMode/PlayMode tests asynchronously via the Unity Test Framework; poll tests_status for results.",
                new[]
                {
                    "mode=edit|play|all", "filter=substring (test name)", "assemblies=[Name,...]",
                    "groups=[Group,...]", "categories=[Category,...]", "names=[FullName,...]"
                },
                "{\"mode\":\"edit\",\"filter\":\"Pool\"}", true, CmdRunTests);
            Add(map, "tests_status", "Snapshot of the current/last test run. Poll from the host until running == false; commands must not block the main thread or the runner cannot tick.",
                new[] { "failures=true" }, null, false, CmdTestsStatus);
        }

        static object CmdRunTests(Args a)
        {
            return BridgeTests.Run(a);
        }

        static object CmdTestsStatus(Args a)
        {
            return BridgeTests.Status(a);
        }
    }
}
