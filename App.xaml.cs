using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Forms;
using System.Windows.Threading;
using WpfApplication = System.Windows.Application;
using WpfMessageBox = System.Windows.MessageBox;

namespace DeskShelf
{
    public partial class App : WpfApplication
    {
        private NotifyIcon? _notifyIcon;
        private Icon? _baseTrayIcon;
        private Icon? _currentTrayIcon;

        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);

            DispatcherUnhandledException += OnDispatcherUnhandledException;
            AppDomain.CurrentDomain.UnhandledException += OnDomainUnhandledException;

            try
            {
                InitializeTrayIcon();

                var store = ShelfStore.Instance;
                store.StateChanged += OnAppStateChanged;
                store.Initialize();

                var updater = UpdateChecker.Instance;
                updater.StateChanged += OnAppStateChanged;
                updater.BackgroundUpdateDetected += OnBackgroundUpdateDetected;
                updater.Start();

                RefreshTrayUI();
            }
            catch (Exception ex)
            {
                LogCrash("Startup", ex);
                DisposeTrayIcon();
                WpfMessageBox.Show(
                    $"DeskShelf の起動中にエラーが発生しました:\n{ex.Message}",
                    "DeskShelf エラー",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
                Shutdown(1);
            }
        }

        private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
        {
            LogCrash("DispatcherUnhandledException", e.Exception);
            DisposeTrayIcon();
        }

        private void OnDomainUnhandledException(object sender, UnhandledExceptionEventArgs e)
        {
            if (e.ExceptionObject is Exception ex)
            {
                LogCrash("UnhandledException", ex);
            }
            DisposeTrayIcon();
        }

        private static void LogCrash(string context, Exception ex)
        {
            try
            {
                var logPath = Path.Combine(AppSettings.AppDataDirectory, "crash.log");
                var entry = $"[{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss zzz}] {context}\n{ex}\n\n";
                File.AppendAllText(logPath, entry);
            }
            catch
            {
                // ignore logging errors
            }
        }

        private void DisposeTrayIcon()
        {
            try
            {
                if (_notifyIcon != null)
                {
                    _notifyIcon.Visible = false;
                    _notifyIcon.ContextMenuStrip?.Dispose();
                    _notifyIcon.Dispose();
                    _notifyIcon = null;
                }

                DisposeCustomTrayIcon();
                _baseTrayIcon?.Dispose();
                _baseTrayIcon = null;
            }
            catch
            {
                // ignore cleanup errors
            }
        }

        private void InitializeTrayIcon()
        {
            _baseTrayIcon = LoadEmbeddedAppIcon() ?? CreateFallbackAppIcon();

            _notifyIcon = new NotifyIcon
            {
                Text = "DeskShelf (デスクトップシェルフ)",
                Visible = true,
                Icon = _baseTrayIcon
            };

            _notifyIcon.DoubleClick += (_, _) =>
            {
                ShelfStore.Instance.ToggleAllShelvesVisibility();
            };

            _notifyIcon.BalloonTipClicked += (_, _) =>
            {
                UpdateChecker.Instance.PresentAvailableUpdateDialog();
            };
        }

        private void OnAppStateChanged()
        {
            Dispatcher.BeginInvoke(RefreshTrayUI);
        }

        private void OnBackgroundUpdateDetected(GitHubRelease release)
        {
            Dispatcher.BeginInvoke(() =>
            {
                RefreshTrayUI();
                _notifyIcon?.ShowBalloonTip(
                    6000,
                    "DeskShelf のアップデートがあります",
                    $"v{release.DisplayVersion} が公開されました（現在: v{UpdateChecker.Instance.CurrentVersion}）。クリックして確認できます。",
                    ToolTipIcon.Info);
            });
        }

        private void RefreshTrayUI()
        {
            if (_notifyIcon == null) return;

            UpdateTrayIconBadge();
            UpdateContextMenu();
        }

        private void UpdateTrayIconBadge()
        {
            if (_notifyIcon == null || _baseTrayIcon == null) return;

            bool showBadge = UpdateChecker.Instance.ShouldShowTrayUpdateBadge;
            if (!showBadge)
            {
                _notifyIcon.Icon = _baseTrayIcon;
                DisposeCustomTrayIcon();
                return;
            }

            try
            {
                using var bmp = new Bitmap(16, 16);
                using (var g = Graphics.FromImage(bmp))
                {
                    g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                    g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                    g.DrawIcon(_baseTrayIcon, new Rectangle(0, 0, 16, 16));

                    // 右上にアップデート通知バッジドットを描画
                    using var borderBrush = new SolidBrush(Color.White);
                    using var dotBrush = new SolidBrush(Color.FromArgb(255, 99, 102, 241));
                    g.FillEllipse(borderBrush, 9, 0, 7, 7);
                    g.FillEllipse(dotBrush, 10, 1, 5, 5);
                }

                IntPtr hIcon = bmp.GetHicon();
                var newIcon = (Icon)Icon.FromHandle(hIcon).Clone();
                Win32Helper.DestroyIcon(hIcon);

                var oldIcon = _currentTrayIcon;
                _currentTrayIcon = newIcon;
                _notifyIcon.Icon = newIcon;
                oldIcon?.Dispose();
            }
            catch
            {
                _notifyIcon.Icon = _baseTrayIcon;
            }
        }

        private void DisposeCustomTrayIcon()
        {
            _currentTrayIcon?.Dispose();
            _currentTrayIcon = null;
        }

        private void UpdateContextMenu()
        {
            if (_notifyIcon == null) return;

            var store = ShelfStore.Instance;
            var updater = UpdateChecker.Instance;
            var contextMenu = new ContextMenuStrip();

            // 利用可能なアップデート通知（最上部）
            if (updater.AvailableUpdate != null)
            {
                var updateBannerItem = new ToolStripMenuItem(
                    $"アップデートがあります (v{updater.AvailableUpdate.DisplayVersion})",
                    null,
                    (_, _) => updater.PresentAvailableUpdateDialog())
                {
                    Font = new Font(contextMenu.Font, System.Drawing.FontStyle.Bold)
                };
                contextMenu.Items.Add(updateBannerItem);
                contextMenu.Items.Add(new ToolStripSeparator());
            }

            // 新規シェルフ
            contextMenu.Items.Add(new ToolStripMenuItem("新規シェルフを作成", null, (_, _) =>
            {
                store.CreateNewShelf();
            }));

            // 一時非表示 / 表示
            contextMenu.Items.Add(new ToolStripMenuItem(
                store.AllShelvesHidden ? "すべてのシェルフを表示する" : "すべてのシェルフを一時非表示",
                null,
                (_, _) => store.ToggleAllShelvesVisibility()));

            contextMenu.Items.Add(new ToolStripSeparator());

            // すべてロック / 解除
            bool allLocked = store.Shelves.Count > 0 && store.Shelves.All(x => x.IsLocked);
            contextMenu.Items.Add(new ToolStripMenuItem(
                allLocked ? "すべてのシェルフのロックを解除" : "すべてのシェルフを位置ロック",
                null,
                (_, _) => store.SetAllShelvesLocked(!allLocked)));

            // シェルフ一覧サブメニュー
            if (store.Shelves.Count > 0)
            {
                contextMenu.Items.Add(new ToolStripSeparator());
                var shelvesMenu = new ToolStripMenuItem($"シェルフ一覧 ({store.Shelves.Count})");
                foreach (var shelf in store.Shelves)
                {
                    bool isAutoParked = store.AutoParkedShelfIds.Contains(shelf.Id);
                    string menuTitle = isAutoParked ? $"{shelf.Title}（一時退避中）" : shelf.Title;
                    var item = new ToolStripMenuItem(menuTitle);
                    var targetId = shelf.Id;

                    item.DropDownItems.Add(new ToolStripMenuItem(
                        shelf.IsLocked ? "ロック解除" : "位置をロック",
                        null,
                        (_, _) => store.UpdateShelf(targetId, m => m.IsLocked = !m.IsLocked)));

                    item.DropDownItems.Add(new ToolStripMenuItem(
                        shelf.IsCollapsed ? "展開する" : "折りたたむ",
                        null,
                        (_, _) => store.ToggleCollapse(targetId)));

                    item.DropDownItems.Add(new ToolStripMenuItem(
                        "メイン画面に移動",
                        null,
                        (_, _) => store.BringShelfToMainScreen(targetId)));

                    item.DropDownItems.Add(new ToolStripSeparator());

                    item.DropDownItems.Add(new ToolStripMenuItem(
                        "削除",
                        null,
                        (_, _) => store.DeleteShelf(targetId)));

                    shelvesMenu.DropDownItems.Add(item);
                }
                contextMenu.Items.Add(shelvesMenu);
            }

            contextMenu.Items.Add(new ToolStripSeparator());

            // ディスプレイ配置サブメニュー
            var displayMenu = new ToolStripMenuItem("ディスプレイ配置");
            displayMenu.DropDownItems.Add(new ToolStripMenuItem($"現在: {store.CurrentDisplayConfig.Summary}")
            {
                Enabled = false
            });

            if (store.AutoParkedShelfIds.Count > 0)
            {
                displayMenu.DropDownItems.Add(new ToolStripMenuItem(
                    $"サブ画面のシェルフ {store.AutoParkedShelfIds.Count} 件を一時退避中")
                {
                    Enabled = false
                });
            }

            displayMenu.DropDownItems.Add(new ToolStripSeparator());

            var restoreLayoutItem = new ToolStripMenuItem("保存済みの配置に復元", null, (_, _) =>
            {
                store.RestoreSavedLayoutForCurrentDisplays(animated: true);
            })
            {
                Enabled = store.HasSavedLayoutForCurrentDisplays
            };
            displayMenu.DropDownItems.Add(restoreLayoutItem);

            var saveLayoutItem = new ToolStripMenuItem("現在の配置をこの構成に記憶", null, (_, _) =>
            {
                store.SaveCurrentLayoutForCurrentDisplays();
            })
            {
                Enabled = store.Shelves.Count > 0
            };
            displayMenu.DropDownItems.Add(saveLayoutItem);

            displayMenu.DropDownItems.Add(new ToolStripSeparator());

            var autoRestoreItem = new ToolStripMenuItem("ディスプレイ変更時に位置を自動復元")
            {
                Checked = store.AutoRestoreDisplayLayouts
            };
            autoRestoreItem.Click += (_, _) =>
            {
                store.AutoRestoreDisplayLayouts = !store.AutoRestoreDisplayLayouts;
            };
            displayMenu.DropDownItems.Add(autoRestoreItem);

            contextMenu.Items.Add(displayMenu);

            contextMenu.Items.Add(new ToolStripSeparator());

            // デスクトップ項目退避（Vault）メニュー
            int evacuatedCount = store.EvacuatedDesktopItemCount;
            var restoreVaultItem = new ToolStripMenuItem(
                evacuatedCount > 0
                    ? $"退避中のデスクトップ項目をすべて戻す ({evacuatedCount})"
                    : "退避中のデスクトップ項目はありません",
                null,
                (_, _) => ConfirmRestoreAllDesktopItems(evacuatedCount))
            {
                Enabled = evacuatedCount > 0
            };
            contextMenu.Items.Add(restoreVaultItem);

            contextMenu.Items.Add(new ToolStripMenuItem(
                "退避フォルダをエクスプローラーで表示",
                null,
                (_, _) => DesktopVaultManager.Instance.RevealVaultInExplorer()));

            contextMenu.Items.Add(new ToolStripSeparator());

            // スタートアップ自動起動
            var startupItem = new ToolStripMenuItem("Windows 起動時に自動起動（常駐）")
            {
                Checked = Win32Helper.IsStartupEnabled()
            };
            startupItem.Click += (_, _) =>
            {
                bool newState = !startupItem.Checked;
                Win32Helper.SetStartupEnabled(newState);
                startupItem.Checked = newState;
            };
            contextMenu.Items.Add(startupItem);

            // アップデート設定
            var autoUpdateItem = new ToolStripMenuItem("アップデートを自動でチェック（1日ごと）")
            {
                Checked = updater.AutoCheckEnabled
            };
            autoUpdateItem.Click += (_, _) =>
            {
                updater.AutoCheckEnabled = !updater.AutoCheckEnabled;
            };
            contextMenu.Items.Add(autoUpdateItem);

            var checkNowItem = new ToolStripMenuItem(
                updater.IsChecking ? "アップデートを確認中..." : "今すぐアップデートを確認...",
                null,
                (_, _) => updater.CheckNowManually())
            {
                Enabled = !updater.IsChecking
            };
            contextMenu.Items.Add(checkNowItem);

            contextMenu.Items.Add(new ToolStripMenuItem($"バージョン v{updater.CurrentVersion}")
            {
                Enabled = false
            });

            contextMenu.Items.Add(new ToolStripSeparator());

            // 終了
            contextMenu.Items.Add(new ToolStripMenuItem("DeskShelf を終了", null, (_, _) => Shutdown()));

            var oldMenu = _notifyIcon.ContextMenuStrip;
            _notifyIcon.ContextMenuStrip = contextMenu;
            oldMenu?.Dispose();
        }

        private static void ConfirmRestoreAllDesktopItems(int count)
        {
            var res = WpfMessageBox.Show(
                $"{count} 件の項目を退避フォルダ（%USERPROFILE%\\{DesktopVaultManager.VaultFolderName}）からデスクトップへ戻し、シェルフの管理下から外します。\n\n実行しますか？",
                "退避中のデスクトップ項目をすべて元に戻しますか？",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question);

            if (res == MessageBoxResult.Yes)
            {
                ShelfStore.Instance.RestoreAllEvacuatedDesktopItems();
            }
        }

        private static Icon? LoadEmbeddedAppIcon()
        {
            try
            {
                var asm = Assembly.GetExecutingAssembly();
                using var stream = asm.GetManifestResourceStream("DeskShelf.Assets.AppIcon.ico");
                if (stream != null)
                {
                    return new Icon(stream, new System.Drawing.Size(16, 16));
                }
            }
            catch
            {
                // fallback
            }
            return null;
        }

        private static Icon CreateFallbackAppIcon()
        {
            using var bmp = new Bitmap(16, 16);
            using (var g = Graphics.FromImage(bmp))
            {
                g.Clear(Color.Transparent);
                using var brush = new SolidBrush(Color.FromArgb(50, 130, 220));
                g.FillRectangle(brush, 1, 1, 6, 6);
                g.FillRectangle(brush, 9, 1, 6, 6);
                g.FillRectangle(brush, 1, 9, 6, 6);
                g.FillRectangle(brush, 9, 9, 6, 6);
            }

            IntPtr hIcon = bmp.GetHicon();
            try
            {
                return (Icon)Icon.FromHandle(hIcon).Clone();
            }
            finally
            {
                Win32Helper.DestroyIcon(hIcon);
            }
        }

        protected override void OnExit(ExitEventArgs e)
        {
            DispatcherUnhandledException -= OnDispatcherUnhandledException;
            AppDomain.CurrentDomain.UnhandledException -= OnDomainUnhandledException;

            if (ShelfStore.HasInstance)
            {
                ShelfStore.Instance.StateChanged -= OnAppStateChanged;
                ShelfStore.Instance.Dispose();
            }

            if (UpdateChecker.HasInstance)
            {
                UpdateChecker.Instance.StateChanged -= OnAppStateChanged;
                UpdateChecker.Instance.BackgroundUpdateDetected -= OnBackgroundUpdateDetected;
                UpdateChecker.Instance.Dispose();
            }

            DisposeTrayIcon();

            base.OnExit(e);
        }
    }
}
