using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.TestTools.TestRunner.Api;
using UnityEngine;

namespace Dsh.UnityBridge
{
    /// <summary>
    /// Test-run state for the bridge. Runs are asynchronous: <c>run_tests</c> starts one and
    /// returns immediately; poll <c>tests_status</c> until <c>running == false</c>. Keeping the
    /// run off the command response means the editor main thread stays responsive while the
    /// runner executes. Callbacks are registered once per domain: re-registering them makes
    /// every callback fire once per registration and multiplies the counts.
    /// </summary>
    internal static class BridgeTests
    {
        internal static bool Running;
        internal static long StartedAt;
        internal static long FinishedAt;
        internal static string JobId;
        internal static string LastSummary = "";
        internal static int Pass;
        internal static int Fail;
        internal static int Skip;
        internal static long TestsStartedAt;
        internal static string Error;
        internal static readonly List<string> Failures = new List<string>();
        static TestRunnerApi _api;

        internal static object Run(Args a)
        {
            a = a ?? Args.Empty;
            if (Running)
            {
                throw new BridgeException("tests_running", "A test run is already active; poll tests_status.");
            }
            if (EditorApplication.isPlaying)
            {
                // TestRunnerApi throws "This cannot be used during play mode"; reject early so a
                // failed start never leaves Running stuck until the next domain reload.
                throw new BridgeException("tests_in_play_mode", "Cannot start tests while the editor is in play mode. Stop play mode first.");
            }

            var mode = ParseMode(a.Str("mode", "edit"));
            var filter = new Filter { testMode = mode };
            var assemblies = ToArray(a, "assemblies");
            if (assemblies != null) filter.assemblyNames = assemblies;
            var groups = ToArray(a, "groups");
            if (groups != null) filter.groupNames = groups;
            var names = ToArray(a, "names");
            if (names != null) filter.testNames = names;
            var categories = ToArray(a, "categories");
            if (categories != null) filter.categoryNames = categories;

            var settings = new ExecutionSettings(filter);

            Reset();
            if (_api == null)
            {
                _api = ScriptableObject.CreateInstance<TestRunnerApi>();
                _api.RegisterCallbacks(new Callbacks());
            }

            var substring = a.Str("filter", null);
            if (!string.IsNullOrEmpty(substring))
            {
                var needle = substring;
                try
                {
                    _api.RetrieveTestList(mode, tree =>
                    {
                        var matched = new List<string>();
                        CollectMatches(tree, needle, matched);
                        if (matched.Count == 0)
                        {
                            FinishError("No tests matched filter '" + needle + "'.");
                            return;
                        }
                        filter.testNames = matched.ToArray();
                        try
                        {
                            JobId = _api.Execute(new ExecutionSettings(filter));
                        }
                        catch (Exception exception)
                        {
                            FinishError("Failed to start tests: " + exception.Message);
                        }
                    });
                }
                catch (Exception exception)
                {
                    FinishError("Failed to retrieve tests: " + exception.Message);
                    throw new BridgeException("tests_failed", "Failed to retrieve tests: " + exception.Message);
                }
                return StartedObject(mode, needle);
            }

            try
            {
                JobId = _api.Execute(settings);
            }
            catch (Exception exception)
            {
                FinishError("Failed to start tests: " + exception.Message);
                throw new BridgeException("tests_failed", "Failed to start tests: " + exception.Message);
            }
            return StartedObject(mode, null);
        }

        internal static object Status(Args a)
        {
            a = a ?? Args.Empty;
            return StatusObject(a.Bool("failures", true));
        }

        static void Reset()
        {
            Pass = 0;
            Fail = 0;
            Skip = 0;
            Failures.Clear();
            LastSummary = "";
            Error = null;
            FinishedAt = 0;
            TestsStartedAt = 0;
            JobId = null;
            Running = true;
            StartedAt = Now();
        }

        internal static void FinishError(string message)
        {
            Error = message;
            LastSummary = "error: " + message;
            FinishedAt = Now();
            Running = false;
        }

        static string[] ToArray(Args a, string key)
        {
            if (!a.Has(key))
            {
                return null;
            }
            var src = a.Arr(key);
            if (src == null)
            {
                return null;
            }
            var list = new List<string>();
            foreach (var item in src)
            {
                if (item != null)
                {
                    list.Add(item.ToString());
                }
            }
            return list.Count > 0 ? list.ToArray() : null;
        }

        static void CollectMatches(ITestAdaptor node, string needle, List<string> names)        {
            if (node == null)
            {
                return;
            }
            if (!node.HasChildren)
            {
                if (node.FullName != null && node.FullName.IndexOf(needle, StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    names.Add(node.FullName);
                }
                return;
            }
            foreach (var child in node.Children)
            {
                CollectMatches(child, needle, names);
            }
        }

        static TestMode ParseMode(string mode)
        {
            switch ((mode ?? "edit").ToLowerInvariant())
            {
                case "play":
                case "playmode":
                    return TestMode.PlayMode;
                case "all":
                    return TestMode.EditMode | TestMode.PlayMode;
                default:
                    return TestMode.EditMode;
            }
        }

        static Dictionary<string, object> StartedObject(TestMode mode, string substring)
        {
            var d = new Dictionary<string, object>
            {
                { "started", true },
                { "mode", mode.ToString() },
                { "message", "Run started. Poll tests_status from the host until running == false." }
            };
            if (substring != null)
            {
                d["filter"] = substring;
            }
            return d;
        }

        static Dictionary<string, object> StatusObject(bool includeFailures)
        {
            var d = new Dictionary<string, object>
            {
                { "running", Running },
                { "startedAt", StartedAt },
                { "testsStartedAt", TestsStartedAt },
                { "queueMs", TestsStartedAt > 0 ? TestsStartedAt - StartedAt : 0 },
                { "finishedAt", FinishedAt },
                { "jobId", JobId ?? "" },
                { "pass", Pass },
                { "fail", Fail },
                { "skip", Skip },
                { "total", Pass + Fail + Skip },
                { "summary", LastSummary }
            };
            if (!string.IsNullOrEmpty(Error))
            {
                d["error"] = Error;
            }
            if (includeFailures && Failures.Count > 0)
            {
                d["failures"] = Failures.ToArray();
            }
            return d;
        }

        static long Now()
        {
            return (long)(DateTime.UtcNow - DateTime.UnixEpoch).TotalMilliseconds;
        }

        sealed class Callbacks : ICallbacks
        {
            public void RunStarted(ITestAdaptor testsToRun)
            {
                TestsStartedAt = Now();
            }

            public void RunFinished(ITestResultAdaptor result)
            {
                // Use the adaptor's aggregate counts. Per-test callbacks can fire more than once
                // (the runner keeps every registration), so incrementing counters there reports
                // multiples of the real totals; assigning absolute values is idempotent.
                Pass = result.PassCount;
                Fail = result.FailCount;
                Skip = result.SkipCount + result.InconclusiveCount;
                Failures.Clear();
                CollectFailures(result);
                LastSummary = "pass=" + Pass + " fail=" + Fail + " skip=" + Skip;
                FinishedAt = Now();
                Running = false;
            }

            public void TestStarted(ITestAdaptor test)
            {
            }

            public void TestFinished(ITestResultAdaptor result)
            {
                // Progress is not reported; counts come from RunFinished.
            }

            static void CollectFailures(ITestResultAdaptor node)
            {
                if (!node.HasChildren)
                {
                    if (node.TestStatus == TestStatus.Failed)
                    {
                        Failures.Add(node.FullName + " :: " + node.Message);
                    }
                    return;
                }
                foreach (var child in node.Children)
                {
                    CollectFailures(child);
                }
            }
        }
    }
}
