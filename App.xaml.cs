using System;
using System.Drawing;
using System.IO;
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
        private TrayFlyoutWindow? _trayFlyout;
        private DateTimeOffset _lastTrayFlyoutClosedUtc = DateTimeOffset.MinValue;

        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);

            if (ElevatedCommonDesktopCleaner.TryHandleCommandLineArgs(e.Args, out int exitCode))
            {
                Shutdown(exitCode);
                return;
            }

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
                CloseTrayFlyout();

                if (_notifyIcon != null)
                {
                    _notifyIcon.MouseUp -= OnNotifyIconMouseUp;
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
                Text = "DeskShelf (クリックで操作パネルを開く)",
                Visible = true,
                Icon = _baseTrayIcon
            };

            _notifyIcon.MouseUp += OnNotifyIconMouseUp;

            _notifyIcon.BalloonTipClicked += (_, _) =>
            {
                UpdateChecker.Instance.PresentAvailableUpdateDialog();
            };
        }

        private void OnNotifyIconMouseUp(object? sender, System.Windows.Forms.MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left || e.Button == MouseButtons.Right)
            {
                Dispatcher.BeginInvoke(ToggleTrayFlyout);
            }
            else if (e.Button == MouseButtons.Middle)
            {
                Dispatcher.BeginInvoke(() => ShelfStore.Instance.ToggleAllShelvesVisibility());
            }
        }

        private void ToggleTrayFlyout()
        {
            if (_trayFlyout != null)
            {
                CloseTrayFlyout();
                return;
            }

            // アイコン再クリックによる Deactivated 直後の再オープンを防止
            if ((DateTimeOffset.UtcNow - _lastTrayFlyoutClosedUtc).TotalMilliseconds < 320)
            {
                return;
            }

            var anchor = Win32Helper.GetTrayAnchorInfo();
            var flyout = new TrayFlyoutWindow(
                anchor: anchor,
                onRestoreVaultRequested: ConfirmRestoreAllDesktopItems,
                onExitRequested: () => Shutdown());

            flyout.Closed += (_, _) =>
            {
                if (ReferenceEquals(_trayFlyout, flyout))
                {
                    _trayFlyout = null;
                    _lastTrayFlyoutClosedUtc = DateTimeOffset.UtcNow;
                }
            };

            _trayFlyout = flyout;
            flyout.Show();
        }

        private void CloseTrayFlyout()
        {
            if (_trayFlyout == null) return;
            var flyout = _trayFlyout;
            _trayFlyout = null;
            _lastTrayFlyoutClosedUtc = DateTimeOffset.UtcNow;
            flyout.SafeClose();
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
            _trayFlyout?.RefreshState();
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

        private static void ConfirmRestoreAllDesktopItems(int count)
        {
            bool confirmed = ModernDialogWindow.Confirm(
                title: "退避中のデスクトップ項目を元に戻しますか？",
                message: $"{count} 件の項目を退避フォルダ（%USERPROFILE%\\{DesktopVaultManager.VaultFolderName}）からデスクトップへ戻し、シェルフの管理下から外します。",
                confirmText: "すべて戻す",
                cancelText: "キャンセル",
                kind: ModernDialogKind.Question,
                isDangerous: false);

            if (confirmed)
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
