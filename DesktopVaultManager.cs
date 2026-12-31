using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;

namespace DeskShelf
{
    public class DesktopVaultException : Exception
    {
        public DesktopVaultException(string message, Exception? innerException = null)
            : base(message, innerException)
        {
        }
    }

    public readonly record struct EvacuatedFileResult(
        Guid ItemId,
        string VaultPath,
        string OriginalDesktopPath);

    public readonly record struct EvacuatedCommonDesktopFileResult(
        Guid ItemId,
        string VaultPath,
        string PersonalDesktopRestorePath,
        string SourceCommonDesktopPath);

    public readonly record struct MigratedCommonDesktopFileResult(
        string SourceCommonDesktopPath,
        string PersonalDesktopPath);

    public sealed record CommonDesktopBatchEvacuateResult(
        IReadOnlyList<EvacuatedCommonDesktopFileResult> Evacuated,
        IReadOnlyDictionary<string, string> Errors,
        bool WasCancelled);

    public sealed record CommonDesktopBatchMigrateResult(
        IReadOnlyList<MigratedCommonDesktopFileResult> Migrated,
        IReadOnlyDictionary<string, string> Errors,
        bool WasCancelled);

    /// <summary>
    /// デスクトップ直下の項目を専用の隠しフォルダ（%USERPROFILE%\.DeskShelfVault）へ退避し、
    /// シェルフから外した際にデスクトップへ復元するマネージャー。
    /// </summary>
    public sealed class DesktopVaultManager
    {
        public const string VaultFolderName = ".DeskShelfVault";

        private static DesktopVaultManager? _instance;
        public static DesktopVaultManager Instance => _instance ??= new DesktopVaultManager();

        private static readonly HashSet<string> IgnoredDesktopEntries = new(StringComparer.OrdinalIgnoreCase)
        {
            "desktop.ini",
            ".DS_Store",
            "Thumbs.db",
            ".localized"
        };

        public string VaultDirectory { get; }
        public string DesktopDirectory { get; }
        public string CommonDesktopDirectory { get; }

        private readonly Func<IReadOnlyList<string>, ElevatedDeleteOutcome>? _elevatedDeleterOverride;
        private readonly bool _forceElevatedDelete;

        private DesktopVaultManager()
            : this(
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), VaultFolderName),
                Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
                Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory))
        {
        }

        internal DesktopVaultManager(
            string vaultDirectory,
            string desktopDirectory,
            string? commonDesktopDirectory = null,
            Func<IReadOnlyList<string>, ElevatedDeleteOutcome>? elevatedDeleterOverride = null,
            bool forceElevatedDelete = false)
        {
            VaultDirectory = NormalizePath(vaultDirectory);
            DesktopDirectory = NormalizePath(desktopDirectory);
            CommonDesktopDirectory = string.IsNullOrWhiteSpace(commonDesktopDirectory)
                ? string.Empty
                : NormalizePath(commonDesktopDirectory);
            _elevatedDeleterOverride = elevatedDeleterOverride;
            _forceElevatedDelete = forceElevatedDelete;
        }

        /// <summary>
        /// 退避フォルダを作成し、隠し属性を付与して返します。
        /// </summary>
        public string EnsureVaultDirectory()
        {
            try
            {
                if (!Directory.Exists(VaultDirectory))
                {
                    Directory.CreateDirectory(VaultDirectory);
                }

                var attrs = File.GetAttributes(VaultDirectory);
                if ((attrs & FileAttributes.Hidden) == 0)
                {
                    File.SetAttributes(VaultDirectory, attrs | FileAttributes.Hidden);
                }

                return VaultDirectory;
            }
            catch (Exception ex)
            {
                throw new DesktopVaultException($"退避フォルダの作成に失敗しました: {ex.Message}", ex);
            }
        }

        /// <summary>
        /// ファイル・フォルダ・シンボリックリンクがディスク上に存在するか判定します。
        /// </summary>
        public bool ItemExistsOnDisk(string? path)
        {
            if (string.IsNullOrWhiteSpace(path)) return false;
            try
            {
                return File.Exists(path) || Directory.Exists(path) || Path.Exists(path);
            }
            catch
            {
                return false;
            }
        }

        /// <summary>
        /// パスを正規化（絶対パス化、末尾区切り文字除去）します。
        /// </summary>
        public string NormalizePath(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return string.Empty;
            try
            {
                var full = Path.GetFullPath(path);
                var root = Path.GetPathRoot(full);
                if (!string.Equals(full, root, StringComparison.OrdinalIgnoreCase))
                {
                    full = full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                }
                return full;
            }
            catch
            {
                return path.Trim();
            }
        }

        /// <summary>
        /// 指定パスが個人デスクトップ直下の通常ファイル／フォルダかどうかを判定します。
        /// </summary>
        public bool IsDirectChildOfDesktop(string path)
        {
            return IsDirectChildOfDirectory(path, DesktopDirectory);
        }

        /// <summary>
        /// 指定パスが全ユーザー共通デスクトップ（C:\Users\Public\Desktop）直下の項目かどうかを判定します。
        /// </summary>
        public bool IsDirectChildOfCommonDesktop(string path)
        {
            if (string.IsNullOrWhiteSpace(CommonDesktopDirectory))
            {
                return false;
            }

            if (string.Equals(CommonDesktopDirectory, DesktopDirectory, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            return IsDirectChildOfDirectory(path, CommonDesktopDirectory);
        }

        /// <summary>
        /// 全ユーザー共通デスクトップ直下に存在する整理対象（desktop.ini 等を除く）のパス一覧を返します。
        /// </summary>
        public IReadOnlyList<string> GetCommonDesktopItems()
        {
            if (string.IsNullOrWhiteSpace(CommonDesktopDirectory) ||
                string.Equals(CommonDesktopDirectory, DesktopDirectory, StringComparison.OrdinalIgnoreCase) ||
                !Directory.Exists(CommonDesktopDirectory))
            {
                return Array.Empty<string>();
            }

            try
            {
                return Directory.EnumerateFileSystemEntries(CommonDesktopDirectory)
                    .Select(NormalizePath)
                    .Where(IsDirectChildOfCommonDesktop)
                    .OrderBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase)
                    .ToList();
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Failed to enumerate common desktop items: {ex.Message}");
                return Array.Empty<string>();
            }
        }

        private bool IsDirectChildOfDirectory(string path, string targetDirectory)
        {
            if (string.IsNullOrWhiteSpace(path) || string.IsNullOrWhiteSpace(targetDirectory))
            {
                return false;
            }

            var normalized = NormalizePath(path);
            if (string.IsNullOrEmpty(normalized) ||
                string.Equals(normalized, targetDirectory, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            var parent = Path.GetDirectoryName(normalized);
            if (string.IsNullOrEmpty(parent)) return false;

            var normalizedParent = NormalizePath(parent);
            if (!string.Equals(normalizedParent, targetDirectory, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            var fileName = Path.GetFileName(normalized);
            if (string.IsNullOrEmpty(fileName) || IgnoredDesktopEntries.Contains(fileName))
            {
                return false;
            }

            return true;
        }

        /// <summary>
        /// 指定パスが退避フォルダ（.DeskShelfVault）配下かどうかを判定します。
        /// </summary>
        public bool IsInsideVault(string path)
        {
            if (string.IsNullOrWhiteSpace(path) || string.IsNullOrWhiteSpace(VaultDirectory))
            {
                return false;
            }

            var normalized = NormalizePath(path);
            var parent = Path.GetDirectoryName(normalized);
            if (string.IsNullOrEmpty(parent)) return false;

            var normalizedParent = NormalizePath(parent);
            return string.Equals(normalizedParent, VaultDirectory, StringComparison.OrdinalIgnoreCase)
                || normalizedParent.StartsWith(VaultDirectory + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// デスクトップ項目を %USERPROFILE%\.DeskShelfVault\&lt;itemId&gt;\&lt;originalName&gt; へ移動して退避します。
        /// </summary>
        public EvacuatedFileResult EvacuateDesktopItem(string sourcePath, Guid? itemId = null)
        {
            var normalizedSource = NormalizePath(sourcePath);
            var fileName = Path.GetFileName(normalizedSource);
            var id = itemId ?? Guid.NewGuid();

            var vaultRoot = EnsureVaultDirectory();
            var itemContainer = Path.Combine(vaultRoot, id.ToString());

            try
            {
                Directory.CreateDirectory(itemContainer);
            }
            catch (Exception ex)
            {
                throw new DesktopVaultException($"「{fileName}」をデスクトップから退避できませんでした: {ex.Message}", ex);
            }

            var destinationPath = Path.Combine(itemContainer, fileName);
            try
            {
                MovePathSafely(normalizedSource, destinationPath);
                return new EvacuatedFileResult(id, NormalizePath(destinationPath), normalizedSource);
            }
            catch (Exception ex)
            {
                TryDeleteEmptyDirectory(itemContainer);
                throw new DesktopVaultException($"「{fileName}」をデスクトップから退避できませんでした: {ex.Message}", ex);
            }
        }

        /// <summary>
        /// 退避フォルダ内の項目をデスクトップへ復元します。
        /// 同名ファイルが既にある場合は連番を付けて上書きを防ぎます。
        /// </summary>
        public string? RestoreDesktopItem(string vaultPath, string originalDesktopPath)
        {
            var normalizedVaultPath = NormalizePath(vaultPath);
            var fileName = Path.GetFileName(normalizedVaultPath);

            if (!ItemExistsOnDisk(normalizedVaultPath))
            {
                CleanupEmptyContainerIfInsideVault(normalizedVaultPath);
                return null;
            }

            var preferredPath = NormalizePath(originalDesktopPath);
            var destinationDir = Path.GetDirectoryName(preferredPath);
            if (!string.IsNullOrEmpty(destinationDir) && !Directory.Exists(destinationDir))
            {
                Directory.CreateDirectory(destinationDir);
            }

            var restorePath = ComputeUniqueRestorePath(preferredPath, normalizedVaultPath);
            try
            {
                MovePathSafely(normalizedVaultPath, restorePath);
            }
            catch (Exception ex)
            {
                throw new DesktopVaultException($"「{fileName}」をデスクトップに戻せませんでした: {ex.Message}", ex);
            }

            CleanupEmptyContainerIfInsideVault(normalizedVaultPath);
            return restorePath;
        }

        /// <summary>
        /// 全ユーザー共通デスクトップ（Public\Desktop）の複数項目を Vault へ一括退避します。
        /// 通常権限で個人 Vault へコピーして所有権・ACL を個人化した後、元の共通デスクトップ項目を
        /// （権限不足時は 1 回の UAC 昇格でまとめて）削除します。復元先は個人デスクトップになります。
        /// </summary>
        public CommonDesktopBatchEvacuateResult EvacuateCommonDesktopItems(IEnumerable<string> sourcePaths)
        {
            var evacuated = new List<EvacuatedCommonDesktopFileResult>();
            var errors = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var staged = new List<(Guid ItemId, string SourcePath, string VaultPath, string ContainerDir, string RestorePath)>();

            var distinctPaths = sourcePaths
                .Select(NormalizePath)
                .Where(p => !string.IsNullOrWhiteSpace(p))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            if (distinctPaths.Count == 0)
            {
                return new CommonDesktopBatchEvacuateResult(evacuated, errors, WasCancelled: false);
            }

            string vaultRoot;
            try
            {
                vaultRoot = EnsureVaultDirectory();
            }
            catch (Exception ex)
            {
                foreach (var p in distinctPaths)
                {
                    errors[p] = ex.Message;
                }
                return new CommonDesktopBatchEvacuateResult(evacuated, errors, WasCancelled: false);
            }

            // 1. 通常権限で個人 Vault へコピー（ACL を個人ユーザー継承に正規化）
            foreach (var sourcePath in distinctPaths)
            {
                var fileName = Path.GetFileName(sourcePath);
                if (!IsDirectChildOfCommonDesktop(sourcePath) || !ItemExistsOnDisk(sourcePath))
                {
                    errors[sourcePath] = $"「{fileName}」は共通デスクトップに見つかりませんでした。";
                    continue;
                }

                var itemId = Guid.NewGuid();
                var itemContainer = Path.Combine(vaultRoot, itemId.ToString());
                var destinationPath = NormalizePath(Path.Combine(itemContainer, fileName));
                var personalRestorePath = NormalizePath(Path.Combine(DesktopDirectory, fileName));

                try
                {
                    Directory.CreateDirectory(itemContainer);
                    CopyPathForPersonalOwnership(sourcePath, destinationPath);
                    staged.Add((itemId, sourcePath, destinationPath, itemContainer, personalRestorePath));
                }
                catch (Exception ex)
                {
                    RollbackPathQuietly(destinationPath);
                    TryDeleteEmptyDirectory(itemContainer);
                    errors[sourcePath] = $"「{fileName}」を退避フォルダへコピーできませんでした: {ex.Message}";
                }
            }

            // 2. 元ファイルを削除（権限不足分は 1 回の UAC 昇格で一括削除）
            var pendingElevation = new List<(Guid ItemId, string SourcePath, string VaultPath, string ContainerDir, string RestorePath)>();

            foreach (var entry in staged)
            {
                var fileName = Path.GetFileName(entry.SourcePath);
                if (!_forceElevatedDelete)
                {
                    try
                    {
                        DeletePathForcefully(entry.SourcePath);
                        evacuated.Add(new EvacuatedCommonDesktopFileResult(
                            entry.ItemId,
                            entry.VaultPath,
                            entry.RestorePath,
                            entry.SourcePath));
                        continue;
                    }
                    catch (UnauthorizedAccessException)
                    {
                        // 昇格削除へ回す
                    }
                    catch (Exception ex)
                    {
                        RollbackPathQuietly(entry.VaultPath);
                        TryDeleteEmptyDirectory(entry.ContainerDir);
                        errors[entry.SourcePath] = $"「{fileName}」を共通デスクトップから削除できませんでした: {ex.Message}";
                        continue;
                    }
                }

                pendingElevation.Add(entry);
            }

            bool wasCancelled = false;
            if (pendingElevation.Count > 0)
            {
                var outcome = RunElevatedDelete(pendingElevation.Select(e => e.SourcePath).ToList());
                wasCancelled = outcome.WasCancelled;

                foreach (var entry in pendingElevation)
                {
                    var fileName = Path.GetFileName(entry.SourcePath);
                    if (outcome.DeletedPaths.Contains(entry.SourcePath, StringComparer.OrdinalIgnoreCase))
                    {
                        evacuated.Add(new EvacuatedCommonDesktopFileResult(
                            entry.ItemId,
                            entry.VaultPath,
                            entry.RestorePath,
                            entry.SourcePath));
                    }
                    else
                    {
                        RollbackPathQuietly(entry.VaultPath);
                        TryDeleteEmptyDirectory(entry.ContainerDir);
                        if (!wasCancelled)
                        {
                            var detail = outcome.Errors.TryGetValue(entry.SourcePath, out var err)
                                ? err
                                : "共通デスクトップから削除できませんでした。";
                            errors[entry.SourcePath] = $"「{fileName}」を共通デスクトップから退避できませんでした: {detail}";
                        }
                    }
                }
            }

            return new CommonDesktopBatchEvacuateResult(evacuated, errors, wasCancelled);
        }

        /// <summary>
        /// 全ユーザー共通デスクトップ（Public\Desktop）の複数項目を個人デスクトップへ一括移行します。
        /// 移行後は個人所有ファイルとなるため、以後 UAC なしでシェルフへ自由に D&amp;D 退避できます。
        /// </summary>
        public CommonDesktopBatchMigrateResult MigrateCommonDesktopItemsToPersonalDesktop(IEnumerable<string> sourcePaths)
        {
            var migrated = new List<MigratedCommonDesktopFileResult>();
            var errors = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var staged = new List<(string SourcePath, string PersonalDesktopPath)>();

            var distinctPaths = sourcePaths
                .Select(NormalizePath)
                .Where(p => !string.IsNullOrWhiteSpace(p))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            if (distinctPaths.Count == 0)
            {
                return new CommonDesktopBatchMigrateResult(migrated, errors, WasCancelled: false);
            }

            try
            {
                if (!Directory.Exists(DesktopDirectory))
                {
                    Directory.CreateDirectory(DesktopDirectory);
                }
            }
            catch (Exception ex)
            {
                foreach (var p in distinctPaths)
                {
                    errors[p] = $"個人デスクトップフォルダの準備に失敗しました: {ex.Message}";
                }
                return new CommonDesktopBatchMigrateResult(migrated, errors, WasCancelled: false);
            }

            // 1. 通常権限で個人デスクトップへコピー
            foreach (var sourcePath in distinctPaths)
            {
                var fileName = Path.GetFileName(sourcePath);
                if (!IsDirectChildOfCommonDesktop(sourcePath) || !ItemExistsOnDisk(sourcePath))
                {
                    errors[sourcePath] = $"「{fileName}」は共通デスクトップに見つかりませんでした。";
                    continue;
                }

                var preferredDest = NormalizePath(Path.Combine(DesktopDirectory, fileName));
                var uniqueDest = NormalizePath(ComputeUniqueRestorePath(preferredDest, sourcePath));

                try
                {
                    CopyPathForPersonalOwnership(sourcePath, uniqueDest);
                    staged.Add((sourcePath, uniqueDest));
                }
                catch (Exception ex)
                {
                    RollbackPathQuietly(uniqueDest);
                    errors[sourcePath] = $"「{fileName}」を個人デスクトップへコピーできませんでした: {ex.Message}";
                }
            }

            // 2. 元ファイルを削除（権限不足分は 1 回の UAC 昇格で一括削除）
            var pendingElevation = new List<(string SourcePath, string PersonalDesktopPath)>();

            foreach (var entry in staged)
            {
                var fileName = Path.GetFileName(entry.SourcePath);
                if (!_forceElevatedDelete)
                {
                    try
                    {
                        DeletePathForcefully(entry.SourcePath);
                        migrated.Add(new MigratedCommonDesktopFileResult(entry.SourcePath, entry.PersonalDesktopPath));
                        continue;
                    }
                    catch (UnauthorizedAccessException)
                    {
                        // 昇格削除へ回す
                    }
                    catch (Exception ex)
                    {
                        RollbackPathQuietly(entry.PersonalDesktopPath);
                        errors[entry.SourcePath] = $"「{fileName}」を共通デスクトップから削除できませんでした: {ex.Message}";
                        continue;
                    }
                }

                pendingElevation.Add(entry);
            }

            bool wasCancelled = false;
            if (pendingElevation.Count > 0)
            {
                var outcome = RunElevatedDelete(pendingElevation.Select(e => e.SourcePath).ToList());
                wasCancelled = outcome.WasCancelled;

                foreach (var entry in pendingElevation)
                {
                    var fileName = Path.GetFileName(entry.SourcePath);
                    if (outcome.DeletedPaths.Contains(entry.SourcePath, StringComparer.OrdinalIgnoreCase))
                    {
                        migrated.Add(new MigratedCommonDesktopFileResult(entry.SourcePath, entry.PersonalDesktopPath));
                    }
                    else
                    {
                        RollbackPathQuietly(entry.PersonalDesktopPath);
                        if (!wasCancelled)
                        {
                            var detail = outcome.Errors.TryGetValue(entry.SourcePath, out var err)
                                ? err
                                : "共通デスクトップから削除できませんでした。";
                            errors[entry.SourcePath] = $"「{fileName}」を個人デスクトップへ移行できませんでした: {detail}";
                        }
                    }
                }
            }

            return new CommonDesktopBatchMigrateResult(migrated, errors, wasCancelled);
        }

        private ElevatedDeleteOutcome RunElevatedDelete(IReadOnlyList<string> paths)
        {
            if (_elevatedDeleterOverride != null)
            {
                return _elevatedDeleterOverride(paths);
            }
            return ElevatedCommonDesktopCleaner.RunElevatedDelete(paths, this);
        }

        /// <summary>
        /// 退避フォルダをエクスプローラーで開きます。
        /// </summary>
        public void RevealVaultInExplorer()
        {
            try
            {
                var dir = EnsureVaultDirectory();
                Process.Start(new ProcessStartInfo
                {
                    FileName = "explorer.exe",
                    Arguments = $"\"{dir}\"",
                    UseShellExecute = true
                });
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Failed to open vault in Explorer: {ex.Message}");
            }
        }

        private string ComputeUniqueRestorePath(string preferredPath, string sourcePath)
        {
            if (!ItemExistsOnDisk(preferredPath))
            {
                return preferredPath;
            }

            var directory = Path.GetDirectoryName(preferredPath) ?? DesktopDirectory;
            var fileName = Path.GetFileName(preferredPath);
            bool isDirectory = Directory.Exists(sourcePath);

            var ext = isDirectory ? string.Empty : Path.GetExtension(fileName);
            bool hasUsableExtension = !isDirectory && !string.IsNullOrEmpty(ext) && !fileName.StartsWith(".", StringComparison.Ordinal);
            var baseName = hasUsableExtension
                ? Path.GetFileNameWithoutExtension(fileName)
                : fileName;

            int counter = 2;
            while (true)
            {
                var candidateName = hasUsableExtension
                    ? $"{baseName} ({counter}){ext}"
                    : $"{baseName} ({counter})";
                var candidatePath = Path.Combine(directory, candidateName);
                if (!ItemExistsOnDisk(candidatePath))
                {
                    return candidatePath;
                }
                counter++;
            }
        }

        private void CleanupEmptyContainerIfInsideVault(string filePath)
        {
            try
            {
                var containerDir = Path.GetDirectoryName(filePath);
                if (string.IsNullOrEmpty(containerDir)) return;

                var normalizedContainer = NormalizePath(containerDir);
                var containerParent = Path.GetDirectoryName(normalizedContainer);
                if (string.IsNullOrEmpty(containerParent)) return;

                // 安全ガード: .DeskShelfVault 直下の UUID サブフォルダのみ削除対象
                if (!string.Equals(NormalizePath(containerParent), VaultDirectory, StringComparison.OrdinalIgnoreCase))
                {
                    return;
                }

                if (!Directory.Exists(normalizedContainer)) return;

                var entries = Directory.EnumerateFileSystemEntries(normalizedContainer)
                    .Select(Path.GetFileName)
                    .Where(name => !string.IsNullOrEmpty(name))
                    .ToList();

                if (entries.All(name => IgnoredDesktopEntries.Contains(name!)))
                {
                    Directory.Delete(normalizedContainer, recursive: true);
                }
            }
            catch
            {
                // クリーンアップ失敗は無視
            }
        }

        private static void MovePathSafely(string sourcePath, string destinationPath)
        {
            if (Directory.Exists(sourcePath))
            {
                try
                {
                    Directory.Move(sourcePath, destinationPath);
                }
                catch (IOException)
                {
                    // 異なるドライブ（例: D: リダイレクトされたデスクトップ → C: ユーザープロファイル）への移動フォールバック
                    CopyDirectoryRecursive(sourcePath, destinationPath);
                    Directory.Delete(sourcePath, recursive: true);
                }
            }
            else
            {
                try
                {
                    File.Move(sourcePath, destinationPath);
                }
                catch (IOException)
                {
                    File.Copy(sourcePath, destinationPath, overwrite: false);
                    File.Delete(sourcePath);
                }
            }
        }

        internal static void DeletePathForcefully(string targetPath)
        {
            if (!File.Exists(targetPath) && !Directory.Exists(targetPath) && !Path.Exists(targetPath))
            {
                return;
            }

            var attrs = File.GetAttributes(targetPath);
            bool isDirectory = (attrs & FileAttributes.Directory) != 0;
            bool isReparsePoint = (attrs & FileAttributes.ReparsePoint) != 0;

            if (isDirectory)
            {
                if (isReparsePoint)
                {
                    ClearReadOnlyAttribute(targetPath);
                    Directory.Delete(targetPath, recursive: false);
                }
                else
                {
                    ClearReadOnlyAttributesRecursive(targetPath);
                    Directory.Delete(targetPath, recursive: true);
                }
            }
            else
            {
                ClearReadOnlyAttribute(targetPath);
                File.Delete(targetPath);
            }
        }

        private static void CopyPathForPersonalOwnership(string sourcePath, string destinationPath)
        {
            var attrs = File.GetAttributes(sourcePath);
            if ((attrs & FileAttributes.Directory) != 0)
            {
                CopyDirectoryRecursive(sourcePath, destinationPath);
                ClearReadOnlyAttributesRecursive(destinationPath);
            }
            else
            {
                File.Copy(sourcePath, destinationPath, overwrite: false);
                ClearReadOnlyAttribute(destinationPath);
            }
        }

        private static void RollbackPathQuietly(string path)
        {
            try
            {
                DeletePathForcefully(path);
            }
            catch
            {
                // ignore rollback failure
            }
        }

        private static void ClearReadOnlyAttribute(string path)
        {
            try
            {
                var attrs = File.GetAttributes(path);
                if ((attrs & FileAttributes.ReadOnly) != 0)
                {
                    File.SetAttributes(path, attrs & ~FileAttributes.ReadOnly);
                }
            }
            catch
            {
                // ignore if unsupported
            }
        }

        private static void ClearReadOnlyAttributesRecursive(string directoryPath)
        {
            try
            {
                ClearReadOnlyAttribute(directoryPath);
                var attrs = File.GetAttributes(directoryPath);
                if ((attrs & FileAttributes.ReparsePoint) != 0)
                {
                    return;
                }

                foreach (var file in Directory.EnumerateFiles(directoryPath))
                {
                    ClearReadOnlyAttribute(file);
                }

                foreach (var subDir in Directory.EnumerateDirectories(directoryPath))
                {
                    ClearReadOnlyAttributesRecursive(subDir);
                }
            }
            catch
            {
                // ignore; actual delete will report any real permission error
            }
        }

        private static void CopyDirectoryRecursive(string sourceDir, string destinationDir)
        {
            var dir = new DirectoryInfo(sourceDir);
            Directory.CreateDirectory(destinationDir);

            foreach (var file in dir.GetFiles())
            {
                file.CopyTo(Path.Combine(destinationDir, file.Name), overwrite: false);
            }

            foreach (var subDir in dir.GetDirectories())
            {
                if ((subDir.Attributes & FileAttributes.ReparsePoint) != 0)
                {
                    continue;
                }
                CopyDirectoryRecursive(subDir.FullName, Path.Combine(destinationDir, subDir.Name));
            }
        }

        private static void TryDeleteEmptyDirectory(string dir)
        {
            try
            {
                if (Directory.Exists(dir) && !Directory.EnumerateFileSystemEntries(dir).Any())
                {
                    Directory.Delete(dir);
                }
            }
            catch
            {
                // ignore
            }
        }
    }
}
