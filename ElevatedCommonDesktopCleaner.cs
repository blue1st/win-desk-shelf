using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;

namespace DeskShelf
{
    internal sealed class ElevatedDeleteManifest
    {
        public List<string> Paths { get; set; } = new();
    }

    internal sealed class ElevatedDeleteItemResult
    {
        public string Path { get; set; } = string.Empty;
        public bool Deleted { get; set; }
        public string? Error { get; set; }
    }

    internal sealed class ElevatedDeleteResultPayload
    {
        public List<ElevatedDeleteItemResult> Results { get; set; } = new();
    }

    public sealed record ElevatedDeleteOutcome(
        IReadOnlyCollection<string> DeletedPaths,
        IReadOnlyDictionary<string, string> Errors,
        bool WasCancelled);

    /// <summary>
    /// 全ユーザー共通デスクトップ（C:\Users\Public\Desktop）の項目を削除するための
    /// オンデマンド UAC 昇格ワンショットヘルパー。
    /// 通常プロセス側でコピーを完了した後、元ファイルの削除だけを一括で昇格実行します。
    /// </summary>
    internal static class ElevatedCommonDesktopCleaner
    {
        public const string CommandLineFlag = "--delete-common-desktop";
        private const int ErrorCancelledWin32 = 1223;
        private const int ElevatedWaitTimeoutMs = 60_000;

        private static readonly JsonSerializerOptions JsonOptions = new()
        {
            WriteIndented = false,
            PropertyNameCaseInsensitive = true
        };

        /// <summary>
        /// 起動引数に昇格削除モードが含まれる場合、GUI を起動せずに削除処理のみ実行します。
        /// </summary>
        public static bool TryHandleCommandLineArgs(string[] args, out int exitCode)
        {
            exitCode = 0;
            if (args == null || args.Length == 0) return false;

            int flagIndex = Array.FindIndex(args, a => string.Equals(a, CommandLineFlag, StringComparison.OrdinalIgnoreCase));
            if (flagIndex < 0) return false;

            if (flagIndex + 2 >= args.Length)
            {
                exitCode = 2;
                return true;
            }

            var manifestPath = args[flagIndex + 1];
            var resultPath = args[flagIndex + 2];

            exitCode = ExecuteFromManifest(manifestPath, resultPath, DesktopVaultManager.Instance);
            return true;
        }

        internal static int ExecuteFromManifest(string manifestPath, string resultPath, DesktopVaultManager vault)
        {
            var payload = new ElevatedDeleteResultPayload();
            try
            {
                if (!File.Exists(manifestPath))
                {
                    return 2;
                }

                var json = File.ReadAllText(manifestPath);
                var manifest = JsonSerializer.Deserialize<ElevatedDeleteManifest>(json, JsonOptions);
                var paths = manifest?.Paths ?? new List<string>();

                foreach (var rawPath in paths)
                {
                    var normalized = vault.NormalizePath(rawPath);
                    if (string.IsNullOrWhiteSpace(normalized))
                    {
                        continue;
                    }

                    // 安全ガード: 全ユーザー共通デスクトップ直下の項目のみ削除を許可
                    if (!vault.IsDirectChildOfCommonDesktop(normalized))
                    {
                        payload.Results.Add(new ElevatedDeleteItemResult
                        {
                            Path = normalized,
                            Deleted = false,
                            Error = "許可されていないパス（共通デスクトップ直下ではない）のため削除を拒否しました。"
                        });
                        continue;
                    }

                    try
                    {
                        if (!vault.ItemExistsOnDisk(normalized))
                        {
                            payload.Results.Add(new ElevatedDeleteItemResult
                            {
                                Path = normalized,
                                Deleted = true
                            });
                            continue;
                        }

                        DesktopVaultManager.DeletePathForcefully(normalized);
                        payload.Results.Add(new ElevatedDeleteItemResult
                        {
                            Path = normalized,
                            Deleted = true
                        });
                    }
                    catch (Exception ex)
                    {
                        payload.Results.Add(new ElevatedDeleteItemResult
                        {
                            Path = normalized,
                            Deleted = false,
                            Error = ex.Message
                        });
                    }
                }

                var outJson = JsonSerializer.Serialize(payload, JsonOptions);
                File.WriteAllText(resultPath, outJson);
                return payload.Results.All(r => r.Deleted) ? 0 : 1;
            }
            catch (Exception ex)
            {
                try
                {
                    payload.Results.Add(new ElevatedDeleteItemResult
                    {
                        Path = string.Empty,
                        Deleted = false,
                        Error = ex.Message
                    });
                    File.WriteAllText(resultPath, JsonSerializer.Serialize(payload, JsonOptions));
                }
                catch
                {
                    // ignore write failure
                }
                return 3;
            }
        }

        /// <summary>
        /// 対象パス一覧を 1 回の UAC 昇格プロセスで一括削除します。
        /// </summary>
        public static ElevatedDeleteOutcome RunElevatedDelete(IReadOnlyList<string> paths, DesktopVaultManager vault)
        {
            var deleted = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var errors = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            var normalizedTargets = paths
                .Select(vault.NormalizePath)
                .Where(p => !string.IsNullOrWhiteSpace(p))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            if (normalizedTargets.Count == 0)
            {
                return new ElevatedDeleteOutcome(deleted, errors, WasCancelled: false);
            }

            var processPath = Environment.ProcessPath;
            if (string.IsNullOrWhiteSpace(processPath))
            {
                foreach (var p in normalizedTargets)
                {
                    errors[p] = "実行ファイルのパスを取得できませんでした。";
                }
                return new ElevatedDeleteOutcome(deleted, errors, WasCancelled: false);
            }

            var tempDir = Path.GetTempPath();
            var opId = Guid.NewGuid().ToString("N");
            var manifestPath = Path.Combine(tempDir, $"DeskShelf_cd_del_{opId}.json");
            var resultPath = Path.Combine(tempDir, $"DeskShelf_cd_res_{opId}.json");

            try
            {
                var manifest = new ElevatedDeleteManifest { Paths = normalizedTargets };
                File.WriteAllText(manifestPath, JsonSerializer.Serialize(manifest, JsonOptions));
                // 結果ファイルを現在のユーザー権限で事前作成しておくことで、別管理者アカウント昇格時でも確実に読み取り・削除できる
                File.WriteAllText(resultPath, "{}");

                string arguments = BuildElevatedArguments(processPath, manifestPath, resultPath);
                var psi = new ProcessStartInfo
                {
                    FileName = processPath,
                    Arguments = arguments,
                    UseShellExecute = true,
                    Verb = "runas",
                    CreateNoWindow = true,
                    WindowStyle = ProcessWindowStyle.Hidden
                };

                using var proc = Process.Start(psi);
                if (proc == null)
                {
                    foreach (var p in normalizedTargets)
                    {
                        errors[p] = "管理者権限ヘルパーを起動できませんでした。";
                    }
                    return new ElevatedDeleteOutcome(deleted, errors, WasCancelled: false);
                }

                if (!proc.WaitForExit(ElevatedWaitTimeoutMs))
                {
                    try { proc.Kill(); } catch { }
                    foreach (var p in normalizedTargets)
                    {
                        errors[p] = "管理者権限での削除処理がタイムアウトしました。";
                    }
                    return new ElevatedDeleteOutcome(deleted, errors, WasCancelled: false);
                }

                if (File.Exists(resultPath))
                {
                    var resultJson = File.ReadAllText(resultPath);
                    var payload = JsonSerializer.Deserialize<ElevatedDeleteResultPayload>(resultJson, JsonOptions);
                    if (payload?.Results != null)
                    {
                        foreach (var item in payload.Results)
                        {
                            if (string.IsNullOrWhiteSpace(item.Path)) continue;
                            var norm = vault.NormalizePath(item.Path);
                            if (item.Deleted)
                            {
                                deleted.Add(norm);
                            }
                            else
                            {
                                errors[norm] = string.IsNullOrWhiteSpace(item.Error)
                                    ? "削除に失敗しました。"
                                    : item.Error!;
                            }
                        }
                    }
                }

                // 結果に含まれなかった項目はディスク上の実状態で最終確認
                foreach (var target in normalizedTargets)
                {
                    if (deleted.Contains(target) || errors.ContainsKey(target)) continue;

                    if (!vault.ItemExistsOnDisk(target))
                    {
                        deleted.Add(target);
                    }
                    else
                    {
                        errors[target] = "管理者権限での削除結果を確認できませんでした。";
                    }
                }

                return new ElevatedDeleteOutcome(deleted, errors, WasCancelled: false);
            }
            catch (Win32Exception ex) when (ex.NativeErrorCode == ErrorCancelledWin32)
            {
                return new ElevatedDeleteOutcome(deleted, errors, WasCancelled: true);
            }
            catch (Exception ex)
            {
                foreach (var target in normalizedTargets)
                {
                    if (!deleted.Contains(target) && !errors.ContainsKey(target))
                    {
                        errors[target] = ex.Message;
                    }
                }
                return new ElevatedDeleteOutcome(deleted, errors, WasCancelled: false);
            }
            finally
            {
                TryDeleteFileQuietly(manifestPath);
                TryDeleteFileQuietly(resultPath);
            }
        }

        private static string BuildElevatedArguments(string processPath, string manifestPath, string resultPath)
        {
            var exeName = Path.GetFileName(processPath);
            if (string.Equals(exeName, "dotnet.exe", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(exeName, "dotnet", StringComparison.OrdinalIgnoreCase))
            {
                var entryDll = Assembly.GetExecutingAssembly().Location;
                if (!string.IsNullOrWhiteSpace(entryDll))
                {
                    return $"\"{entryDll}\" {CommandLineFlag} \"{manifestPath}\" \"{resultPath}\"";
                }
            }

            return $"{CommandLineFlag} \"{manifestPath}\" \"{resultPath}\"";
        }

        private static void TryDeleteFileQuietly(string path)
        {
            try
            {
                if (File.Exists(path))
                {
                    File.Delete(path);
                }
            }
            catch
            {
                // ignore cleanup errors
            }
        }
    }
}
