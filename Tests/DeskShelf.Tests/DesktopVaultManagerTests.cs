using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Xunit;

namespace DeskShelf.Tests
{
    public sealed class DesktopVaultManagerTests : IDisposable
    {
        private readonly string _tempRoot;
        private readonly string _desktopDir;
        private readonly string _commonDesktopDir;
        private readonly string _vaultDir;
        private readonly DesktopVaultManager _vault;

        public DesktopVaultManagerTests()
        {
            _tempRoot = Path.Combine(Path.GetTempPath(), "DeskShelfTests_" + Guid.NewGuid().ToString("N"));
            _desktopDir = Path.Combine(_tempRoot, "Desktop");
            _commonDesktopDir = Path.Combine(_tempRoot, "PublicDesktop");
            _vaultDir = Path.Combine(_tempRoot, ".DeskShelfVault");
            Directory.CreateDirectory(_desktopDir);
            Directory.CreateDirectory(_commonDesktopDir);
            _vault = new DesktopVaultManager(_vaultDir, _desktopDir, _commonDesktopDir);
        }

        [Fact]
        public void IsDirectChildOfDesktopDistinguishesDirectAndNestedItems()
        {
            var directFile = Path.Combine(_desktopDir, "memo.txt");
            var desktopIni = Path.Combine(_desktopDir, "desktop.ini");
            var nestedFile = Path.Combine(_desktopDir, "Sub", "child.txt");
            var outsideFile = Path.Combine(_tempRoot, "other.txt");

            Assert.True(_vault.IsDirectChildOfDesktop(directFile));
            Assert.False(_vault.IsDirectChildOfDesktop(desktopIni));
            Assert.False(_vault.IsDirectChildOfDesktop(nestedFile));
            Assert.False(_vault.IsDirectChildOfDesktop(outsideFile));
            Assert.False(_vault.IsDirectChildOfDesktop(_desktopDir));
        }

        [Fact]
        public void EvacuateAndRestoreFileMovesAndCleansUpContainer()
        {
            var srcFile = Path.Combine(_desktopDir, "report.txt");
            File.WriteAllText(srcFile, "hello deskshelf");

            var result = _vault.EvacuateDesktopItem(srcFile);

            Assert.False(File.Exists(srcFile));
            Assert.True(File.Exists(result.VaultPath));
            Assert.True(_vault.IsInsideVault(result.VaultPath));
            Assert.Equal("hello deskshelf", File.ReadAllText(result.VaultPath));

            var restored = _vault.RestoreDesktopItem(result.VaultPath, result.OriginalDesktopPath);

            Assert.Equal(srcFile, restored);
            Assert.True(File.Exists(srcFile));
            Assert.False(File.Exists(result.VaultPath));
            Assert.False(Directory.Exists(Path.GetDirectoryName(result.VaultPath)!));
        }

        [Fact]
        public void RestoreAvoidsOverwritingExistingFileAndFolder()
        {
            var srcFile = Path.Combine(_desktopDir, "note.txt");
            File.WriteAllText(srcFile, "original");

            var evacuated = _vault.EvacuateDesktopItem(srcFile);

            // 退避後に同名ファイルがデスクトップに作られた状況を再現
            File.WriteAllText(srcFile, "new file");

            var restored = _vault.RestoreDesktopItem(evacuated.VaultPath, evacuated.OriginalDesktopPath);

            Assert.NotNull(restored);
            Assert.Equal(Path.Combine(_desktopDir, "note (2).txt"), restored);
            Assert.Equal("new file", File.ReadAllText(srcFile));
            Assert.Equal("original", File.ReadAllText(restored!));
        }

        [Fact]
        public void EvacuateAndRestoreDirectoryWorksCleanly()
        {
            var srcFolder = Path.Combine(_desktopDir, "Project.v1");
            Directory.CreateDirectory(srcFolder);
            File.WriteAllText(Path.Combine(srcFolder, "a.txt"), "data");

            var evacuated = _vault.EvacuateDesktopItem(srcFolder);
            Assert.False(Directory.Exists(srcFolder));
            Assert.True(Directory.Exists(evacuated.VaultPath));

            // 同名フォルダを先に作成して衝突回避（ドット付きフォルダ名を拡張子扱いしないことも確認）
            Directory.CreateDirectory(srcFolder);
            var restored = _vault.RestoreDesktopItem(evacuated.VaultPath, evacuated.OriginalDesktopPath);

            Assert.Equal(Path.Combine(_desktopDir, "Project.v1 (2)"), restored);
            Assert.True(File.Exists(Path.Combine(restored!, "a.txt")));
        }

        [Fact]
        public void IsDirectChildOfCommonDesktopDistinguishesCommonPersonalAndNestedItems()
        {
            var commonShortcut = Path.Combine(_commonDesktopDir, "Chrome.lnk");
            var commonDesktopIni = Path.Combine(_commonDesktopDir, "desktop.ini");
            var commonNested = Path.Combine(_commonDesktopDir, "Sub", "child.lnk");
            var personalFile = Path.Combine(_desktopDir, "memo.txt");

            Assert.True(_vault.IsDirectChildOfCommonDesktop(commonShortcut));
            Assert.False(_vault.IsDirectChildOfCommonDesktop(commonDesktopIni));
            Assert.False(_vault.IsDirectChildOfCommonDesktop(commonNested));
            Assert.False(_vault.IsDirectChildOfCommonDesktop(personalFile));
            Assert.False(_vault.IsDirectChildOfCommonDesktop(_commonDesktopDir));

            // 個人と共通が同一フォルダの場合は共通デスクトップ扱いしない
            var sameDirVault = new DesktopVaultManager(_vaultDir, _desktopDir, _desktopDir);
            Assert.False(sameDirVault.IsDirectChildOfCommonDesktop(personalFile));
        }

        [Fact]
        public void GetCommonDesktopItemsReturnsSortedEntriesExcludingIgnoredFiles()
        {
            File.WriteAllText(Path.Combine(_commonDesktopDir, "Zoom.lnk"), "z");
            File.WriteAllText(Path.Combine(_commonDesktopDir, "Chrome.lnk"), "c");
            File.WriteAllText(Path.Combine(_commonDesktopDir, "desktop.ini"), "ignored");
            Directory.CreateDirectory(Path.Combine(_commonDesktopDir, "AppFolder"));

            var items = _vault.GetCommonDesktopItems();

            Assert.Equal(3, items.Count);
            Assert.Equal("AppFolder", Path.GetFileName(items[0]));
            Assert.Equal("Chrome.lnk", Path.GetFileName(items[1]));
            Assert.Equal("Zoom.lnk", Path.GetFileName(items[2]));
        }

        [Fact]
        public void EvacuateCommonDesktopItemsUsesSingleElevatedBatchAndRestoresToPersonalDesktop()
        {
            var file1 = Path.Combine(_commonDesktopDir, "Chrome.lnk");
            var file2 = Path.Combine(_commonDesktopDir, "Steam.lnk");
            File.WriteAllText(file1, "chrome-link");
            File.WriteAllText(file2, "steam-link");
            File.SetAttributes(file1, FileAttributes.ReadOnly);

            int elevationCallCount = 0;
            var vault = new DesktopVaultManager(
                _vaultDir,
                _desktopDir,
                _commonDesktopDir,
                elevatedDeleterOverride: paths =>
                {
                    elevationCallCount++;
                    var deleted = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    foreach (var p in paths)
                    {
                        DesktopVaultManager.DeletePathForcefully(p);
                        deleted.Add(p);
                    }
                    return new ElevatedDeleteOutcome(deleted, new Dictionary<string, string>(), WasCancelled: false);
                },
                forceElevatedDelete: true);

            var result = vault.EvacuateCommonDesktopItems(new[] { file1, file2 });

            Assert.Equal(1, elevationCallCount);
            Assert.False(result.WasCancelled);
            Assert.Empty(result.Errors);
            Assert.Equal(2, result.Evacuated.Count);
            Assert.False(File.Exists(file1));
            Assert.False(File.Exists(file2));

            var chromeEntry = result.Evacuated.Single(e => Path.GetFileName(e.VaultPath) == "Chrome.lnk");
            Assert.Equal(Path.Combine(_desktopDir, "Chrome.lnk"), chromeEntry.PersonalDesktopRestorePath);
            Assert.True(File.Exists(chromeEntry.VaultPath));
            Assert.Equal(0, (int)(File.GetAttributes(chromeEntry.VaultPath) & FileAttributes.ReadOnly));

            // シェルフから外したときは個人デスクトップへ復元される（UAC 不要）
            var restored = vault.RestoreDesktopItem(chromeEntry.VaultPath, chromeEntry.PersonalDesktopRestorePath);
            Assert.Equal(Path.Combine(_desktopDir, "Chrome.lnk"), restored);
            Assert.True(File.Exists(Path.Combine(_desktopDir, "Chrome.lnk")));
            Assert.False(File.Exists(chromeEntry.VaultPath));
        }

        [Fact]
        public void EvacuateCommonDesktopItemsRollsBackCopiesOnCancelAndPartialFailure()
        {
            var file1 = Path.Combine(_commonDesktopDir, "AppA.lnk");
            var file2 = Path.Combine(_commonDesktopDir, "AppB.lnk");
            File.WriteAllText(file1, "a");
            File.WriteAllText(file2, "b");

            // 1) UAC キャンセル時: すべてロールバック
            var cancelVault = new DesktopVaultManager(
                _vaultDir,
                _desktopDir,
                _commonDesktopDir,
                elevatedDeleterOverride: _ => new ElevatedDeleteOutcome(
                    Array.Empty<string>(),
                    new Dictionary<string, string>(),
                    WasCancelled: true),
                forceElevatedDelete: true);

            var cancelResult = cancelVault.EvacuateCommonDesktopItems(new[] { file1, file2 });
            Assert.True(cancelResult.WasCancelled);
            Assert.Empty(cancelResult.Evacuated);
            Assert.Empty(cancelResult.Errors);
            Assert.True(File.Exists(file1));
            Assert.True(File.Exists(file2));
            Assert.Empty(Directory.EnumerateFileSystemEntries(_vaultDir));

            // 2) 部分失敗時: 成功分のみ退避、失敗分はロールバック
            var partialVault = new DesktopVaultManager(
                _vaultDir,
                _desktopDir,
                _commonDesktopDir,
                elevatedDeleterOverride: paths =>
                {
                    DesktopVaultManager.DeletePathForcefully(file1);
                    return new ElevatedDeleteOutcome(
                        new[] { file1 },
                        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                        {
                            [file2] = "ファイルが使用中です"
                        },
                        WasCancelled: false);
                },
                forceElevatedDelete: true);

            var partialResult = partialVault.EvacuateCommonDesktopItems(new[] { file1, file2 });
            Assert.False(partialResult.WasCancelled);
            Assert.Single(partialResult.Evacuated);
            Assert.Single(partialResult.Errors);
            Assert.False(File.Exists(file1));
            Assert.True(File.Exists(file2));
            Assert.Single(Directory.EnumerateDirectories(_vaultDir));
        }

        [Fact]
        public void MigrateCommonDesktopItemsToPersonalDesktopHandlesConflictsAndRollback()
        {
            var commonFile = Path.Combine(_commonDesktopDir, "Edge.lnk");
            var existingPersonal = Path.Combine(_desktopDir, "Edge.lnk");
            File.WriteAllText(commonFile, "from-public");
            File.WriteAllText(existingPersonal, "already-personal");

            // キャンセル時: 既存個人ファイルを傷つけず、一時コピーも掃除される
            var cancelVault = new DesktopVaultManager(
                _vaultDir,
                _desktopDir,
                _commonDesktopDir,
                elevatedDeleterOverride: _ => new ElevatedDeleteOutcome(
                    Array.Empty<string>(),
                    new Dictionary<string, string>(),
                    WasCancelled: true),
                forceElevatedDelete: true);

            var cancelResult = cancelVault.MigrateCommonDesktopItemsToPersonalDesktop(new[] { commonFile });
            Assert.True(cancelResult.WasCancelled);
            Assert.Empty(cancelResult.Migrated);
            Assert.True(File.Exists(commonFile));
            Assert.Equal("already-personal", File.ReadAllText(existingPersonal));
            Assert.False(File.Exists(Path.Combine(_desktopDir, "Edge (2).lnk")));

            // 成功時: 衝突回避リネームで個人デスクトップへ移行
            var successVault = new DesktopVaultManager(
                _vaultDir,
                _desktopDir,
                _commonDesktopDir,
                elevatedDeleterOverride: paths =>
                {
                    foreach (var p in paths) DesktopVaultManager.DeletePathForcefully(p);
                    return new ElevatedDeleteOutcome(paths, new Dictionary<string, string>(), WasCancelled: false);
                },
                forceElevatedDelete: true);

            var result = successVault.MigrateCommonDesktopItemsToPersonalDesktop(new[] { commonFile });
            Assert.False(result.WasCancelled);
            Assert.Empty(result.Errors);
            Assert.Single(result.Migrated);
            Assert.Equal(Path.Combine(_desktopDir, "Edge (2).lnk"), result.Migrated[0].PersonalDesktopPath);
            Assert.False(File.Exists(commonFile));
            Assert.Equal("already-personal", File.ReadAllText(existingPersonal));
            Assert.Equal("from-public", File.ReadAllText(Path.Combine(_desktopDir, "Edge (2).lnk")));
        }

        [Fact]
        public void ElevatedCleanerDeletesOnlyDirectChildrenOfCommonDesktop()
        {
            var allowedFile = Path.Combine(_commonDesktopDir, "Allowed.lnk");
            var personalFile = Path.Combine(_desktopDir, "Protected.txt");
            var nestedDir = Path.Combine(_commonDesktopDir, "Nested");
            Directory.CreateDirectory(nestedDir);
            var nestedFile = Path.Combine(nestedDir, "Inside.lnk");

            File.WriteAllText(allowedFile, "ok");
            File.WriteAllText(personalFile, "keep");
            File.WriteAllText(nestedFile, "keep-nested");

            var manifestPath = Path.Combine(_tempRoot, "manifest.json");
            var resultPath = Path.Combine(_tempRoot, "result.json");
            File.WriteAllText(manifestPath, JsonSerializer.Serialize(new ElevatedDeleteManifest
            {
                Paths = new List<string> { allowedFile, personalFile, nestedFile }
            }));

            int exitCode = ElevatedCommonDesktopCleaner.ExecuteFromManifest(manifestPath, resultPath, _vault);

            Assert.Equal(1, exitCode);
            Assert.False(File.Exists(allowedFile));
            Assert.True(File.Exists(personalFile));
            Assert.True(File.Exists(nestedFile));

            var payload = JsonSerializer.Deserialize<ElevatedDeleteResultPayload>(File.ReadAllText(resultPath));
            Assert.NotNull(payload);
            Assert.Equal(3, payload!.Results.Count);
            Assert.True(payload.Results.Single(r => r.Path == _vault.NormalizePath(allowedFile)).Deleted);
            Assert.False(payload.Results.Single(r => r.Path == _vault.NormalizePath(personalFile)).Deleted);
            Assert.False(payload.Results.Single(r => r.Path == _vault.NormalizePath(nestedFile)).Deleted);
        }

        public void Dispose()
        {
            try
            {
                if (Directory.Exists(_tempRoot))
                {
                    Directory.Delete(_tempRoot, recursive: true);
                }
            }
            catch
            {
                // ignore cleanup errors
            }
        }
    }
}
