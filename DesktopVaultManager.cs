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

        private DesktopVaultManager()
            : this(
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), VaultFolderName),
                Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory))
        {
        }

        internal DesktopVaultManager(string vaultDirectory, string desktopDirectory)
        {
            VaultDirectory = NormalizePath(vaultDirectory);
            DesktopDirectory = NormalizePath(desktopDirectory);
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
        /// 指定パスがデスクトップ直下の通常ファイル／フォルダかどうかを判定します。
        /// </summary>
        public bool IsDirectChildOfDesktop(string path)
        {
            if (string.IsNullOrWhiteSpace(path) || string.IsNullOrWhiteSpace(DesktopDirectory))
            {
                return false;
            }

            var normalized = NormalizePath(path);
            if (string.IsNullOrEmpty(normalized) ||
                string.Equals(normalized, DesktopDirectory, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            var parent = Path.GetDirectoryName(normalized);
            if (string.IsNullOrEmpty(parent)) return false;

            var normalizedParent = NormalizePath(parent);
            if (!string.Equals(normalizedParent, DesktopDirectory, StringComparison.OrdinalIgnoreCase))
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
