using System;
using System.IO;
using Xunit;

namespace DeskShelf.Tests
{
    public sealed class DesktopVaultManagerTests : IDisposable
    {
        private readonly string _tempRoot;
        private readonly string _desktopDir;
        private readonly string _vaultDir;
        private readonly DesktopVaultManager _vault;

        public DesktopVaultManagerTests()
        {
            _tempRoot = Path.Combine(Path.GetTempPath(), "DeskShelfTests_" + Guid.NewGuid().ToString("N"));
            _desktopDir = Path.Combine(_tempRoot, "Desktop");
            _vaultDir = Path.Combine(_tempRoot, ".DeskShelfVault");
            Directory.CreateDirectory(_desktopDir);
            _vault = new DesktopVaultManager(_vaultDir, _desktopDir);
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
