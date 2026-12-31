using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;
using MediaBrush = System.Windows.Media.Brush;
using MediaBrushes = System.Windows.Media.Brushes;
using MediaColor = System.Windows.Media.Color;
using WpfButton = System.Windows.Controls.Button;
using WpfCursors = System.Windows.Input.Cursors;
using WpfHorizontalAlignment = System.Windows.HorizontalAlignment;
using WpfKeyEventArgs = System.Windows.Input.KeyEventArgs;
using WpfOrientation = System.Windows.Controls.Orientation;
using WpfPath = System.Windows.Shapes.Path;

namespace DeskShelf
{
    /// <summary>
    /// タスクトレイアイコンのクリックで表示される Windows 11 Fluent スタイルのモダンフライアウト UI。
    /// </summary>
    public partial class TrayFlyoutWindow : Window
    {
        private readonly TrayAnchorInfo _anchor;
        private readonly Action<int> _onRestoreVaultRequested;
        private readonly Action _onExitRequested;
        private bool _isClosing;
        private bool _isRefreshing;

        // アイコンベクターデータ（Fluent / Material 統一スタイル）
        private const string IconEyeOpen = "M12,5C7,5 2.7,8.1 1,12C2.7,15.9 7,19 12,19C17,19 21.3,15.9 23,12C21.3,8.1 17,5 12,5M12,16A4,4 0 1,1 16,12A4,4 0 0,1 12,16Z";
        private const string IconEyeOff = "M2,5.27L3.28,4L20,20.72L18.73,22L15.65,18.92C14.5,19.3 13.28,19.5 12,19.5C7,19.5 2.73,16.39 1,12C1.69,10.24 2.79,8.69 4.19,7.46L2,5.27M12,9A3,3 0 0,1 15,12C15,12.35 14.94,12.69 14.83,13L11,9.17C11.31,9.06 11.65,9 12,9M12,4.5C17,4.5 21.27,7.61 23,12C22.18,14.08 20.79,15.88 19,17.19L17.58,15.76C18.94,14.82 20.06,13.54 20.82,12C19.17,8.64 15.76,6.5 12,6.5C10.91,6.5 9.84,6.68 8.84,7L7.3,5.47C8.74,4.85 10.33,4.5 12,4.5Z";
        private const string IconLocked = "M12,17A2,2 0 0,0 14,15C14,13.89 13.1,13 12,13A2,2 0 0,0 10,15A2,2 0 0,0 12,17M18,8A2,2 0 0,1 20,10V20A2,2 0 0,1 18,22H6A2,2 0 0,1 4,20V10C4,8.89 4.9,8 6,8H7V6A5,5 0 0,1 12,1A5,5 0 0,1 17,6V8H18M12,3A3,3 0 0,0 9,6V8H15V6A3,3 0 0,0 12,3Z";
        private const string IconUnlocked = "M18,8A2,2 0 0,1 20,10V20A2,2 0 0,1 18,22H6C4.89,22 4,21.1 4,20V10A2,2 0 0,1 6,8H15V6A3,3 0 0,0 12,3A3,3 0 0,0 9,6H7A5,5 0 0,1 12,1A5,5 0 0,1 17,6V8H18M12,17A2,2 0 0,0 14,15A2,2 0 0,0 12,13A2,2 0 0,0 10,15A2,2 0 0,0 12,17Z";
        private const string IconChevronDown = "M7.41,8.58L12,13.17L16.59,8.58L18,10L12,16L6,10L7.41,8.58Z";
        private const string IconChevronUp = "M7.41,15.41L12,10.83L16.59,15.41L18,14L12,8L6,14L7.41,15.41Z";
        private const string IconBringToMain = "M21,16H3V4H21M21,2H3C1.89,2 1,2.89 1,4V16A2,2 0 0,0 3,18H10V20H8V22H16V20H14V18H21A2,2 0 0,0 23,16V4C23,2.89 22.1,2 21,2M11,7V10H8L12,14L16,10H13V7H11Z";
        private const string IconTrash = "M6,19A2,2 0 0,0 8,21H16A2,2 0 0,0 18,19V7H6V19M19,4H15.5L14.5,3H9.5L8.5,4H5V6H19V4Z";

        public TrayFlyoutWindow(
            TrayAnchorInfo anchor,
            Action<int> onRestoreVaultRequested,
            Action onExitRequested)
        {
            InitializeComponent();

            _anchor = anchor;
            _onRestoreVaultRequested = onRestoreVaultRequested;
            _onExitRequested = onExitRequested;

            MaxHeight = Math.Max(360, _anchor.WorkArea.Height * 0.84);

            RefreshState();

            var rough = WindowPositionCalculator.CalculateTrayFlyoutPosition(_anchor, Width, 540);
            Left = rough.Left;
            Top = rough.Top;
        }

        private void Window_Loaded(object sender, RoutedEventArgs e)
        {
            RepositionToAnchor(animate: true);

            Win32Helper.ActivateWindowForInput(this);
            Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
            {
                if (_isClosing || !IsLoaded) return;
                Win32Helper.ActivateWindowForInput(this);
            });
        }

        private void RepositionToAnchor(bool animate)
        {
            UpdateLayout();
            double actualWidth = ActualWidth > 0 ? ActualWidth : Width;
            double actualHeight = Math.Min(MaxHeight, ActualHeight > 0 ? ActualHeight : 540);

            var placed = WindowPositionCalculator.CalculateTrayFlyoutPosition(_anchor, actualWidth, actualHeight);
            Left = placed.Left;
            Top = placed.Top;

            if (animate)
            {
                RootCard.Opacity = 0;
                CardTranslate.Y = placed.OpensUpward ? 10 : -10;

                var duration = TimeSpan.FromMilliseconds(145);
                var easing = new CubicEase { EasingMode = EasingMode.EaseOut };

                RootCard.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, duration) { EasingFunction = easing });
                CardTranslate.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(CardTranslate.Y, 0, duration) { EasingFunction = easing });
            }
        }

        public void RefreshState()
        {
            if (_isClosing) return;

            _isRefreshing = true;
            try
            {
                var store = ShelfStore.Instance;
                var updater = UpdateChecker.Instance;

                VersionText.Text = $"v{updater.CurrentVersion}";

                // 表示状態ピル
                if (store.AllShelvesHidden)
                {
                    VisibilityStatusBadge.Background = new SolidColorBrush(MediaColor.FromArgb(36, 148, 163, 184));
                    VisibilityStatusBadge.BorderBrush = new SolidColorBrush(MediaColor.FromArgb(72, 148, 163, 184));
                    VisibilityStatusDot.Fill = new SolidColorBrush(MediaColor.FromRgb(148, 163, 184));
                    VisibilityStatusText.Text = "非表示中";
                    VisibilityStatusText.Foreground = new SolidColorBrush(MediaColor.FromRgb(203, 213, 225));
                }
                else
                {
                    VisibilityStatusBadge.Background = new SolidColorBrush(MediaColor.FromArgb(28, 16, 185, 129));
                    VisibilityStatusBadge.BorderBrush = new SolidColorBrush(MediaColor.FromArgb(68, 16, 185, 129));
                    VisibilityStatusDot.Fill = new SolidColorBrush(MediaColor.FromRgb(52, 211, 153));
                    VisibilityStatusText.Text = "表示中";
                    VisibilityStatusText.Foreground = new SolidColorBrush(MediaColor.FromRgb(110, 231, 183));
                }

                // アップデートバナー
                if (updater.AvailableUpdate != null)
                {
                    UpdateBannerButton.Visibility = Visibility.Visible;
                    UpdateBannerTitle.Text = $"アップデートがあります (v{updater.AvailableUpdate.DisplayVersion})";
                    UpdateBannerSubtitle.Text = $"現在 v{updater.CurrentVersion} ・ クリックして確認";
                }
                else
                {
                    UpdateBannerButton.Visibility = Visibility.Collapsed;
                }

                // クイックトグル: 非表示 / 表示
                if (store.AllShelvesHidden)
                {
                    ToggleVisibilityText.Text = "すべて表示";
                    ToggleVisibilityIcon.Data = Geometry.Parse(IconEyeOpen);
                    ToggleVisibilityIcon.Fill = new SolidColorBrush(MediaColor.FromRgb(165, 180, 252));
                    ToggleVisibilityButton.Background = new SolidColorBrush(MediaColor.FromArgb(46, 99, 102, 241));
                    ToggleVisibilityButton.BorderBrush = new SolidColorBrush(MediaColor.FromArgb(90, 129, 140, 248));
                }
                else
                {
                    ToggleVisibilityText.Text = "すべて非表示";
                    ToggleVisibilityIcon.Data = Geometry.Parse(IconEyeOff);
                    ToggleVisibilityIcon.Fill = new SolidColorBrush(MediaColor.FromRgb(203, 213, 225));
                    ToggleVisibilityButton.Background = new SolidColorBrush(MediaColor.FromArgb(20, 255, 255, 255));
                    ToggleVisibilityButton.BorderBrush = new SolidColorBrush(MediaColor.FromArgb(30, 255, 255, 255));
                }

                // クイックトグル: すべてロック / 解除
                bool allLocked = store.Shelves.Count > 0 && store.Shelves.All(x => x.IsLocked);
                ToggleLockAllButton.IsEnabled = store.Shelves.Count > 0;
                if (allLocked)
                {
                    ToggleLockAllText.Text = "ロック解除";
                    ToggleLockAllIcon.Data = Geometry.Parse(IconUnlocked);
                    ToggleLockAllIcon.Fill = new SolidColorBrush(MediaColor.FromRgb(251, 191, 36));
                    ToggleLockAllButton.Background = new SolidColorBrush(MediaColor.FromArgb(38, 245, 158, 11));
                    ToggleLockAllButton.BorderBrush = new SolidColorBrush(MediaColor.FromArgb(80, 245, 158, 11));
                }
                else
                {
                    ToggleLockAllText.Text = "すべてロック";
                    ToggleLockAllIcon.Data = Geometry.Parse(IconLocked);
                    ToggleLockAllIcon.Fill = new SolidColorBrush(MediaColor.FromRgb(203, 213, 225));
                    ToggleLockAllButton.Background = new SolidColorBrush(MediaColor.FromArgb(20, 255, 255, 255));
                    ToggleLockAllButton.BorderBrush = new SolidColorBrush(MediaColor.FromArgb(30, 255, 255, 255));
                }

                // シェルフ一覧
                RebuildShelvesList(store);

                // ディスプレイ配置
                DisplaySummaryText.Text = $"現在: {store.CurrentDisplayConfig.Summary}";
                if (store.AutoParkedShelfIds.Count > 0)
                {
                    AutoParkedBanner.Visibility = Visibility.Visible;
                    AutoParkedBannerText.Text = $"サブ画面のシェルフ {store.AutoParkedShelfIds.Count} 件を一時退避中";
                }
                else
                {
                    AutoParkedBanner.Visibility = Visibility.Collapsed;
                }

                RestoreLayoutButton.IsEnabled = store.HasSavedLayoutForCurrentDisplays;
                SaveLayoutButton.IsEnabled = store.Shelves.Count > 0;
                AutoRestoreLayoutToggle.IsChecked = store.AutoRestoreDisplayLayouts;

                // デスクトップ退避（Vault）
                int evacuatedCount = store.EvacuatedDesktopItemCount;
                EvacuatedCountText.Text = $"{evacuatedCount} 件";
                RestoreVaultButton.IsEnabled = evacuatedCount > 0;
                RestoreVaultButton.Content = evacuatedCount > 0
                    ? $"すべて戻す ({evacuatedCount})"
                    : "退避項目なし";

                int commonDesktopCount = store.CommonDesktopItemCount;
                if (commonDesktopCount > 0)
                {
                    OrganizeCommonDesktopButton.Visibility = Visibility.Visible;
                    OrganizeCommonDesktopText.Text = $"共通デスクトップを整理 ({commonDesktopCount} 件)...";
                }
                else
                {
                    OrganizeCommonDesktopButton.Visibility = Visibility.Collapsed;
                }

                // 設定
                StartupToggle.IsChecked = Win32Helper.IsStartupEnabled();
                AutoUpdateToggle.IsChecked = updater.AutoCheckEnabled;

                CheckUpdateNowButton.IsEnabled = !updater.IsChecking;
                CheckUpdateNowText.Text = updater.IsChecking
                    ? "アップデートを確認中..."
                    : "今すぐアップデートを確認...";
            }
            finally
            {
                _isRefreshing = false;
            }

            if (IsLoaded && !_isClosing)
            {
                Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
                {
                    if (!_isClosing && IsLoaded)
                    {
                        RepositionToAnchor(animate: false);
                    }
                });
            }
        }

        private void RebuildShelvesList(ShelfStore store)
        {
            ShelvesListPanel.Children.Clear();
            ShelfCountText.Text = store.Shelves.Count.ToString();

            if (store.Shelves.Count == 0)
            {
                ShelvesSectionCard.Visibility = Visibility.Collapsed;
                return;
            }

            ShelvesSectionCard.Visibility = Visibility.Visible;

            for (int i = 0; i < store.Shelves.Count; i++)
            {
                var shelf = store.Shelves[i];
                bool isAutoParked = store.AutoParkedShelfIds.Contains(shelf.Id);
                ShelvesListPanel.Children.Add(CreateShelfRow(shelf, isAutoParked, isLast: i == store.Shelves.Count - 1));
            }
        }

        private Border CreateShelfRow(ShelfModel shelf, bool isAutoParked, bool isLast)
        {
            var rowBorder = new Border
            {
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(8, 6, 6, 6),
                Margin = new Thickness(0, 0, 0, isLast ? 0 : 4),
                Background = new SolidColorBrush(MediaColor.FromArgb(12, 255, 255, 255))
            };

            rowBorder.MouseEnter += (_, _) =>
            {
                rowBorder.Background = new SolidColorBrush(MediaColor.FromArgb(26, 255, 255, 255));
            };
            rowBorder.MouseLeave += (_, _) =>
            {
                rowBorder.Background = new SolidColorBrush(MediaColor.FromArgb(12, 255, 255, 255));
            };

            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            // テーマカラードット
            var dot = new Ellipse
            {
                Width = 10,
                Height = 10,
                Fill = new SolidColorBrush(shelf.ThemeColor.GetColor()),
                Stroke = shelf.ThemeColor.IsLight()
                    ? new SolidColorBrush(MediaColor.FromArgb(160, 148, 163, 184))
                    : new SolidColorBrush(MediaColor.FromArgb(90, 255, 255, 255)),
                StrokeThickness = 1,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 8, 0)
            };
            Grid.SetColumn(dot, 0);
            grid.Children.Add(dot);

            // タイトル＋サブメタ
            var textStack = new StackPanel
            {
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 6, 0)
            };

            var titleBlock = new TextBlock
            {
                Text = shelf.Title,
                FontSize = 12,
                FontWeight = FontWeights.Medium,
                Foreground = new SolidColorBrush(MediaColor.FromRgb(241, 245, 249)),
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            textStack.Children.Add(titleBlock);

            var metaParts = new System.Collections.Generic.List<string>
            {
                $"{shelf.Items.Count} 項目"
            };
            if (shelf.IsCollapsed) metaParts.Add("折りたたみ中");
            if (isAutoParked) metaParts.Add("一時退避中");

            var metaBlock = new TextBlock
            {
                Text = string.Join(" ・ ", metaParts),
                FontSize = 10,
                Foreground = isAutoParked
                    ? new SolidColorBrush(MediaColor.FromRgb(252, 211, 77))
                    : new SolidColorBrush(MediaColor.FromArgb(145, 255, 255, 255)),
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            textStack.Children.Add(metaBlock);

            Grid.SetColumn(textStack, 1);
            grid.Children.Add(textStack);

            // 右側ミニアクション群
            var actionsPanel = new StackPanel
            {
                Orientation = WpfOrientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center
            };

            var targetId = shelf.Id;

            // 折りたたみ / 展開
            actionsPanel.Children.Add(CreateMiniIconButton(
                pathData: shelf.IsCollapsed ? IconChevronDown : IconChevronUp,
                tooltip: shelf.IsCollapsed ? "展開する" : "折りたたむ",
                normalForeground: new SolidColorBrush(MediaColor.FromArgb(180, 255, 255, 255)),
                hoverBackground: new SolidColorBrush(MediaColor.FromArgb(34, 255, 255, 255)),
                hoverForeground: MediaBrushes.White,
                onClick: () => ShelfStore.Instance.ToggleCollapse(targetId)));

            // ロック / 解除
            actionsPanel.Children.Add(CreateMiniIconButton(
                pathData: shelf.IsLocked ? IconLocked : IconUnlocked,
                tooltip: shelf.IsLocked ? "ロック解除" : "位置をロック",
                normalForeground: shelf.IsLocked
                    ? new SolidColorBrush(MediaColor.FromRgb(251, 191, 36))
                    : new SolidColorBrush(MediaColor.FromArgb(180, 255, 255, 255)),
                hoverBackground: shelf.IsLocked
                    ? new SolidColorBrush(MediaColor.FromArgb(40, 245, 158, 11))
                    : new SolidColorBrush(MediaColor.FromArgb(34, 255, 255, 255)),
                hoverForeground: shelf.IsLocked
                    ? new SolidColorBrush(MediaColor.FromRgb(253, 224, 71))
                    : MediaBrushes.White,
                onClick: () => ShelfStore.Instance.UpdateShelf(targetId, m => m.IsLocked = !m.IsLocked)));

            // メイン画面に移動
            actionsPanel.Children.Add(CreateMiniIconButton(
                pathData: IconBringToMain,
                tooltip: "メイン画面に移動",
                normalForeground: new SolidColorBrush(MediaColor.FromArgb(180, 255, 255, 255)),
                hoverBackground: new SolidColorBrush(MediaColor.FromArgb(34, 255, 255, 255)),
                hoverForeground: MediaBrushes.White,
                onClick: () => ShelfStore.Instance.BringShelfToMainScreen(targetId)));

            // 削除
            actionsPanel.Children.Add(CreateMiniIconButton(
                pathData: IconTrash,
                tooltip: "このシェルフを削除",
                normalForeground: new SolidColorBrush(MediaColor.FromArgb(165, 248, 113, 113)),
                hoverBackground: new SolidColorBrush(MediaColor.FromArgb(40, 239, 68, 68)),
                hoverForeground: new SolidColorBrush(MediaColor.FromRgb(252, 165, 165)),
                onClick: () => ConfirmAndDeleteShelf(targetId)));

            Grid.SetColumn(actionsPanel, 2);
            grid.Children.Add(actionsPanel);

            rowBorder.Child = grid;
            return rowBorder;
        }

        private static WpfButton CreateMiniIconButton(
            string pathData,
            string tooltip,
            MediaBrush normalForeground,
            MediaBrush hoverBackground,
            MediaBrush hoverForeground,
            Action onClick)
        {
            var icon = new WpfPath
            {
                Data = Geometry.Parse(pathData),
                Width = 11.5,
                Height = 11.5,
                Stretch = Stretch.Uniform,
                Fill = normalForeground
            };

            var surface = new Border
            {
                Width = 24,
                Height = 24,
                CornerRadius = new CornerRadius(6),
                Background = MediaBrushes.Transparent,
                Child = icon
            };

            var button = new WpfButton
            {
                Content = surface,
                ToolTip = tooltip,
                Background = MediaBrushes.Transparent,
                BorderThickness = new Thickness(0),
                Padding = new Thickness(0),
                Margin = new Thickness(1, 0, 1, 0),
                Cursor = WpfCursors.Hand,
                Template = CreateBareButtonTemplate()
            };

            button.MouseEnter += (_, _) =>
            {
                surface.Background = hoverBackground;
                icon.Fill = hoverForeground;
            };
            button.MouseLeave += (_, _) =>
            {
                surface.Background = MediaBrushes.Transparent;
                icon.Fill = normalForeground;
            };
            button.Click += (_, _) => onClick();

            return button;
        }

        private static ControlTemplate CreateBareButtonTemplate()
        {
            var template = new ControlTemplate(typeof(WpfButton));
            var presenter = new FrameworkElementFactory(typeof(ContentPresenter));
            presenter.SetValue(HorizontalAlignmentProperty, WpfHorizontalAlignment.Center);
            presenter.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
            template.VisualTree = presenter;
            return template;
        }

        private void ConfirmAndDeleteShelf(Guid shelfId)
        {
            var shelf = ShelfStore.Instance.GetShelf(shelfId);
            if (shelf == null) return;

            SafeClose();

            bool hasEvacuated = shelf.Items.Any(i => i.IsEvacuatedDesktopItem);
            string note = hasEvacuated
                ? "デスクトップから退避中の項目は自動でデスクトップへ戻されます。"
                : "登録されたファイル本体は削除されません。";

            bool confirmed = ModernDialogWindow.Confirm(
                title: "シェルフを削除しますか？",
                message: $"シェルフ「{shelf.Title}」を削除します。\n{note}",
                confirmText: "削除する",
                cancelText: "キャンセル",
                kind: ModernDialogKind.Danger,
                isDangerous: true);

            if (confirmed)
            {
                ShelfStore.Instance.DeleteShelf(shelfId);
            }
        }

        #region UI Event Handlers

        private void Window_Deactivated(object sender, EventArgs e)
        {
            SafeClose();
        }

        private void Window_PreviewKeyDown(object sender, WpfKeyEventArgs e)
        {
            if (e.Key == Key.Escape)
            {
                SafeClose();
                e.Handled = true;
            }
        }

        private void UpdateBannerButton_Click(object sender, RoutedEventArgs e)
        {
            SafeClose();
            UpdateChecker.Instance.PresentAvailableUpdateDialog();
        }

        private void CreateShelfButton_Click(object sender, RoutedEventArgs e)
        {
            ShelfStore.Instance.CreateNewShelf();
            SafeClose();
        }

        private void ToggleVisibilityButton_Click(object sender, RoutedEventArgs e)
        {
            ShelfStore.Instance.ToggleAllShelvesVisibility();
        }

        private void ToggleLockAllButton_Click(object sender, RoutedEventArgs e)
        {
            var store = ShelfStore.Instance;
            bool allLocked = store.Shelves.Count > 0 && store.Shelves.All(x => x.IsLocked);
            store.SetAllShelvesLocked(!allLocked);
        }

        private void RestoreLayoutButton_Click(object sender, RoutedEventArgs e)
        {
            ShelfStore.Instance.RestoreSavedLayoutForCurrentDisplays(animated: true);
        }

        private void SaveLayoutButton_Click(object sender, RoutedEventArgs e)
        {
            ShelfStore.Instance.SaveCurrentLayoutForCurrentDisplays();
        }

        private void AutoRestoreLayoutToggle_Click(object sender, RoutedEventArgs e)
        {
            if (_isRefreshing) return;
            ShelfStore.Instance.AutoRestoreDisplayLayouts = AutoRestoreLayoutToggle.IsChecked == true;
        }

        private void RestoreVaultButton_Click(object sender, RoutedEventArgs e)
        {
            int count = ShelfStore.Instance.EvacuatedDesktopItemCount;
            if (count <= 0) return;
            SafeClose();
            _onRestoreVaultRequested(count);
        }

        private void OpenVaultFolderButton_Click(object sender, RoutedEventArgs e)
        {
            SafeClose();
            DesktopVaultManager.Instance.RevealVaultInExplorer();
        }

        private void OrganizeCommonDesktopButton_Click(object sender, RoutedEventArgs e)
        {
            SafeClose();
            CommonDesktopMigrateWindow.ShowForStore();
        }

        private void StartupToggle_Click(object sender, RoutedEventArgs e)
        {
            if (_isRefreshing) return;
            bool enable = StartupToggle.IsChecked == true;
            Win32Helper.SetStartupEnabled(enable);
            StartupToggle.IsChecked = Win32Helper.IsStartupEnabled();
        }

        private void AutoUpdateToggle_Click(object sender, RoutedEventArgs e)
        {
            if (_isRefreshing) return;
            UpdateChecker.Instance.AutoCheckEnabled = AutoUpdateToggle.IsChecked == true;
        }

        private void CheckUpdateNowButton_Click(object sender, RoutedEventArgs e)
        {
            SafeClose();
            UpdateChecker.Instance.CheckNowManually();
        }

        private void ExitButton_Click(object sender, RoutedEventArgs e)
        {
            SafeClose();
            _onExitRequested();
        }

        #endregion

        public void SafeClose()
        {
            if (_isClosing) return;
            _isClosing = true;
            try
            {
                Close();
            }
            catch
            {
                // 既に閉じている場合は無視
            }
        }
    }
}
