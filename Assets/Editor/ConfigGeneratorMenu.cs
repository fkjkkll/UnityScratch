using System.Diagnostics;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace GameConfig.EditorTools
{
    /// <summary>
    /// 编辑器内的配置表导表入口，转发到 DataTables/gen.ps1，保证编辑器和 CI 走同一条命令。
    /// </summary>
    public static class ConfigGeneratorMenu
    {
        private const string MenuRoot = "Tools/Config/";

        [MenuItem(MenuRoot + "生成配置表", priority = 0)]
        public static void Generate()
        {
            Run(validate: false);
        }

        [MenuItem(MenuRoot + "仅校验", priority = 1)]
        public static void Validate()
        {
            Run(validate: true);
        }

        private static void Run(bool validate)
        {
            var repoRoot = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
            var script = Path.Combine(repoRoot, "DataTables", "gen.ps1");
            if (!File.Exists(script))
            {
                Debug.LogError($"[Luban] 未找到导表脚本: {script}");
                return;
            }

            var arguments = $"-NoProfile -ExecutionPolicy Bypass -File \"{script}\"";
            if (validate)
            {
                arguments += " -Validate";
            }

            var startInfo = new ProcessStartInfo
            {
                FileName = "powershell.exe",
                Arguments = arguments,
                WorkingDirectory = repoRoot,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
            };

            // gen.ps1 会把完整日志以 UTF-8 写入 Temp/luban_last.log。
            // 通过文件读取可以绕开 PowerShell 在重定向时使用系统 ANSI 编码的问题。
            var logPath = Path.Combine(repoRoot, "Temp", "luban_last.log");

            var title = validate ? "Luban 校验配置" : "Luban 生成配置表";
            try
            {
                using (var process = Process.Start(startInfo))
                {
                    if (process == null)
                    {
                        Debug.LogError("[Luban] 无法启动 powershell.exe");
                        return;
                    }

                    var stdout = process.StandardOutput.ReadToEndAsync();
                    var stderr = process.StandardError.ReadToEndAsync();

                    while (!process.WaitForExit(200))
                    {
                        EditorUtility.DisplayProgressBar(title, "正在执行，请稍候...", 0.5f);
                    }

                    EditorUtility.ClearProgressBar();

                    var log = ReadLog(logPath, stdout.GetAwaiter().GetResult() + stderr.GetAwaiter().GetResult());
                    if (process.ExitCode != 0)
                    {
                        Debug.LogError($"[{title}] 失败（退出码 {process.ExitCode}）\n{log}");
                        EditorUtility.DisplayDialog(title, Tail(log, 2000), "关闭");
                        return;
                    }

                    Debug.Log($"[{title}] 成功\n{log}");
                    if (!validate)
                    {
                        AssetDatabase.Refresh();
                        EditorUtility.DisplayDialog(title, "生成完成，代码与数据已刷新。", "确定");
                    }
                }
            }
            finally
            {
                EditorUtility.ClearProgressBar();
            }
        }

        private static string ReadLog(string logPath, string fallback)
        {
            try
            {
                if (File.Exists(logPath))
                {
                    return File.ReadAllText(logPath, Encoding.UTF8);
                }
            }
            catch (IOException exception)
            {
                Debug.LogWarning($"[Luban] 读取日志失败，退回进程输出: {exception.Message}");
            }

            return fallback;
        }

        private static string Tail(string text, int maxLength)
        {
            if (string.IsNullOrEmpty(text) || text.Length <= maxLength)
            {
                return text;
            }

            return text.Substring(text.Length - maxLength);
        }
    }
}
