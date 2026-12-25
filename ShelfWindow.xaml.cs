using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Microsoft.Win32;
using MediaBrush = System.Windows.Media.Brush;
using MediaColor = System.Windows.Media.Color;
using WpfClipboard = System.Windows.Clipboard;
using WpfDataFormats = System.Windows.DataFormats;
using WpfDragDropEffects = System.Windows.DragDropEffects;
using WpfDragEventArgs = System.Windows.DragEventArgs;
using WpfHorizontalAlignment = System.Windows.HorizontalAlignment;
using WpfKeyEventArgs = System.Windows.Input.KeyEventArgs;
using WpfMessageBox = System.Windows.MessageBox;
using WpfTextBox = System.Windows.Controls.TextBox;

namespace DeskShelf
{
    public partial class ShelfWindow : Window
    {
        public static readonly DependencyProperty ItemIconSizeProperty = DependencyProperty.Register(
            nameof(ItemIconSize), typeof(double), typeof(ShelfWindow), new PropertyMetadata(48.0));

        public static readonly DependencyProperty ItemCellWidthProperty = DependencyProperty.Register(
            nameof(ItemCellWidth), typeof(double), typeof(ShelfWindow), new PropertyMetadata(82.0));

        public static readonly DependencyProperty ItemCellHeightProperty = DependencyProperty.Register(
            nameof(ItemCellHeight), typeof(double), typeof(ShelfWindow), new PropertyMetadata(90.0));

        public static readonly DependencyProperty PrimaryTextBrushProperty = DependencyProperty.Register(
            nameof(PrimaryTextBrush), typeof(MediaBrush), typeof(ShelfWindow),
            new PropertyMetadata(new SolidColorBrush(Colors.White)));

        public static readonly DependencyProperty SecondaryTextBrushProperty = DependencyProperty.Register(
            nameof(SecondaryTextBrush), typeof(MediaBrush), typeof(ShelfWindow),
            new PropertyMetadata(new SolidColorBrush(MediaColor.FromArgb(180, 255, 255, 255))));

        public static readonly DependencyProperty ItemHoverBrushProperty = DependencyProperty.Register(
            nameof(ItemHoverBrush), typeof(MediaBrush), typeof(ShelfWindow),
            new PropertyMetadata(new SolidColorBrush(MediaColor.FromArgb(45, 255, 255, 255))));

        public static readonly DependencyProperty BadgeBackgroundBrushProperty = DependencyProperty.Register(
            nameof(BadgeBackgroundBrush), typeof(MediaBrush), typeof(ShelfWindow),
            new PropertyMetadata(new SolidColorBrush(MediaColor.FromArgb(35, 255, 255, 255))));

        public double ItemIconSize
        {
            get => (double)GetValue(ItemIconSizeProperty);
            set => SetValue(ItemIconSizeProperty, value);
        }

        public double ItemCellWidth
        {
            get => (double)GetValue(ItemCellWidthProperty);
            set => SetValue(ItemCellWidthProperty, value);
        }

        public double ItemCellHeight
        {
            get => (double)GetValue(ItemCellHeightProperty);
            set => SetValue(ItemCellHeightProperty, value);
        }

        public MediaBrush PrimaryTextBrush
        {
            get => (MediaBrush)GetValue(PrimaryTextBrushProperty);
            set => SetValue(PrimaryTextBrushProperty, value);
        }

        public MediaBrush SecondaryTextBrush
        {
            get => (MediaBrush)GetValue(SecondaryTextBrushProperty);
            set => SetValue(SecondaryTextBrushProperty, value);
        }

        public MediaBrush ItemHoverBrush
        {
            get => (MediaBrush)GetValue(ItemHoverBrushProperty);
            set => SetValue(ItemHoverBrushProperty, value);
        }

        public MediaBrush BadgeBackgroundBrush
        {
            get => (MediaBrush)GetValue(BadgeBackgroundBrushProperty);
            set => SetValue(BadgeBackgroundBrushProperty, value);
        }

        public Guid ShelfId { get; }
        public bool IsUserInteracting { get; private set; }

        private ShelfModel? _currentShelf;
        private bool _isProgrammaticUpdate;
        private bool _isSyncingPopup;
        private bool _isUpdatingFromPopup;
        private bool _isDropTargeted;
        private HwndSourceHook? _zOrderHook;

        private sealed record ThemeComboOption(ShelfThemeColor Theme, string Label)
        {
            public override string ToString() => Label;
        }

        public ShelfWindow(Guid shelfId)
        {
            ShelfId = shelfId;
            _isSyncingPopup = true;
            try
            {
                InitializeComponent();

                PopupThemeComboBox.ItemsSource = Enum.GetValues<ShelfThemeColor>()
                    .Select(t => new ThemeComboOption(t, t.GetLabel()))
                    .ToList();
            }
            finally
            {
                _isSyncingPopup = false;
            }

            SourceInitialized += ShelfWindow_SourceInitialized;
            Loaded += ShelfWindow_Loaded;
            Closed += ShelfWindow_Closed;
            LocationChanged += ShelfWindow_LocationOrSizeChanged;
            SizeChanged += ShelfWindow_LocationOrSizeChanged;
        }

        private void ShelfWindow_SourceInitialized(object? sender, EventArgs e)
        {
            Win32Helper.PinToDesktopBottom(this);
            _zOrderHook = Win32Helper.AttachDesktopZOrderHook(this);
            ApplyVisualStyles(_currentShelf);
        }

        private void ShelfWindow_Loaded(object? sender, RoutedEventArgs e)
        {
            var shelf = _currentShelf ?? ShelfStore.Instance.GetShelf(ShelfId);
            if (shelf != null)
            {
                bool prev = _isProgrammaticUpdate;
                _isProgrammaticUpdate = true;
                try
                {
                    ApplyModel(shelf);
                }
                finally
                {
                    _isProgrammaticUpdate = prev;
                }
            }
        }

        private void ShelfWindow_Closed(object? sender, EventArgs e)
        {
            Win32Helper.DetachDesktopZOrderHook(this, _zOrderHook);
            _zOrderHook = null;
        }

        private void ShelfWindow_LocationOrSizeChanged(object? sender, EventArgs e)
        {
            if (_isProgrammaticUpdate || IsUserInteracting) return;

            var store = ShelfStore.Instance;
            if (store.IsDisplayTransitionInProgress || !store.IsCurrentDisplayConfigStable()) return;

            var shelf = store.GetShelf(ShelfId);
            if (shelf != null && shelf.IsLocked)
            {
                var current = new RectDouble(Left, Top, Width, Height);
                if (!current.ApproximatelyEquals(shelf.Frame))
                {
                    ApplyFrameImmediate(shelf.Frame);
                }
            }
        }

        public void UpdateFromModel(ShelfModel shelf, bool isHidden)
        {
            _isProgrammaticUpdate = true;
            try
            {
                ApplyModel(shelf);
                if (isHidden)
                {
                    if (IsVisible)
                    {
                        Hide();
                    }
                }
                else if (!IsVisible)
                {
                    Show();
                    Win32Helper.PinToDesktopBottom(this);
                }
            }
            finally
            {
                _isProgrammaticUpdate = false;
            }
        }

        public void EnforceFrameIfDrifted(ShelfModel shelf, bool isHidden)
        {
            if (IsUserInteracting || _isProgrammaticUpdate) return;

            var current = new RectDouble(Left, Top, Width, Height);
            if (!current.ApproximatelyEquals(shelf.Frame))
            {
                UpdateFromModel(shelf, isHidden);
            }
            else if (!isHidden)
            {
                Win32Helper.PinToDesktopBottom(this);
            }
        }

        private void ApplyFrameImmediate(RectDouble targetRect)
        {
            _isProgrammaticUpdate = true;
            try
            {
                BeginAnimation(LeftProperty, null);
                BeginAnimation(TopProperty, null);
                BeginAnimation(WidthProperty, null);
                BeginAnimation(HeightProperty, null);

                Left = targetRect.X;
                Top = targetRect.Y;
                Width = Math.Max(DisplayLayoutResolver.MinWidth, targetRect.Width);
                Height = Math.Max(DisplayLayoutResolver.CollapsedBarHeight, targetRect.Height);
            }
            finally
            {
                _isProgrammaticUpdate = false;
            }
        }

        private void ApplyModel(ShelfModel shelf)
        {
            _currentShelf = shelf;

            BeginAnimation(LeftProperty, null);
            BeginAnimation(TopProperty, null);
            BeginAnimation(WidthProperty, null);
            BeginAnimation(HeightProperty, null);

            Left = shelf.Frame.X;
            Top = shelf.Frame.Y;
            Width = Math.Max(DisplayLayoutResolver.MinWidth, shelf.Frame.Width);
            Height = Math.Max(DisplayLayoutResolver.CollapsedBarHeight, shelf.Frame.Height);

            TitleTextBlock.Text = shelf.Title;
            if (TitleEditBox.Visibility != Visibility.Visible)
            {
                TitleEditBox.Text = shelf.Title;
            }

            ItemCountText.Text = shelf.Items.Count.ToString();

            LockIconText.Text = shelf.IsLocked ? "🔒" : "🔓";
            LockIconText.Foreground = shelf.IsLocked
                ? new SolidColorBrush(MediaColor.FromRgb(255, 152, 0))
                : SecondaryTextBrush;

            CollapseIconText.Text = shelf.IsCollapsed ? "▸" : "▾";
            HeaderBorder.Cursor = shelf.IsLocked ? System.Windows.Input.Cursors.Arrow : System.Windows.Input.Cursors.SizeAll;
            ResizeHandlesGrid.Visibility = shelf.IsLocked || shelf.IsCollapsed ? Visibility.Collapsed : Visibility.Visible;

            double iconSize = Math.Clamp(shelf.IconSize, 32, 72);
            ItemIconSize = iconSize;
            ItemCellWidth = Math.Max(76, iconSize + 34);
            ItemCellHeight = iconSize + 44;

            ApplyVisualStyles(shelf);

            if (!_isUpdatingFromPopup)
            {
                foreach (var item in shelf.Items)
                {
                    if (item.CachedIcon == null)
                    {
                        item.CachedIcon = Win32Helper.GetIconForPath(item.Path);
                    }
                }

                ItemsListControl.ItemsSource = null;
                ItemsListControl.ItemsSource = shelf.Items;
            }

            EmptyGuideBorder.Visibility = (shelf.Items.Count == 0 && !shelf.IsCollapsed)
                ? Visibility.Visible
                : Visibility.Collapsed;

            ContentAreaGrid.Visibility = shelf.IsCollapsed ? Visibility.Collapsed : Visibility.Visible;

            if (CustomizePopup.IsOpen && !_isUpdatingFromPopup)
            {
                SyncCustomizePopup(shelf);
            }
        }

        private void ApplyVisualStyles(ShelfModel? shelf = null)
        {
            shelf ??= _currentShelf ?? ShelfStore.Instance.GetShelf(ShelfId);
            if (shelf == null) return;

            var baseColor = shelf.ThemeColor.GetColor();
            bool isLight = shelf.ThemeColor.IsLight();

            byte alpha = (byte)Math.Clamp(shelf.Opacity * 255, 38, 245);
            CardBorder.Background = new SolidColorBrush(MediaColor.FromArgb(alpha, baseColor.R, baseColor.G, baseColor.B));

            PrimaryTextBrush = isLight
                ? new SolidColorBrush(MediaColor.FromArgb(225, 24, 26, 32))
                : new SolidColorBrush(MediaColor.FromArgb(245, 255, 255, 255));

            SecondaryTextBrush = isLight
                ? new SolidColorBrush(MediaColor.FromArgb(165, 32, 36, 44))
                : new SolidColorBrush(MediaColor.FromArgb(185, 255, 255, 255));

            ItemHoverBrush = isLight
                ? new SolidColorBrush(MediaColor.FromArgb(28, 0, 0, 0))
                : new SolidColorBrush(MediaColor.FromArgb(44, 255, 255, 255));

            BadgeBackgroundBrush = isLight
                ? new SolidColorBrush(MediaColor.FromArgb(24, 0, 0, 0))
                : new SolidColorBrush(MediaColor.FromArgb(34, 255, 255, 255));

            HeaderBorder.Background = isLight
                ? new SolidColorBrush(MediaColor.FromArgb(18, 0, 0, 0))
                : new SolidColorBrush(MediaColor.FromArgb(34, 0, 0, 0));

            HeaderBorder.BorderBrush = isLight
                ? new SolidColorBrush(MediaColor.FromArgb(30, 0, 0, 0))
                : new SolidColorBrush(MediaColor.FromArgb(30, 255, 255, 255));

            if (!shelf.IsLocked)
            {
                LockIconText.Foreground = SecondaryTextBrush;
            }

            UpdateBorderHighlight(isLight);

            var hwnd = new WindowInteropHelper(this).Handle;
            if (hwnd != IntPtr.Zero)
            {
                Win32Helper.EnableAcrylicBlur(hwnd, baseColor, shelf.Opacity);
            }
        }

        private void UpdateBorderHighlight(bool isLight)
        {
            if (_isDropTargeted)
            {
                CardBorder.BorderBrush = new SolidColorBrush(MediaColor.FromRgb(74, 158, 255));
                CardBorder.BorderThickness = new Thickness(2.5);
            }
            else
            {
                CardBorder.BorderBrush = isLight
                    ? new SolidColorBrush(MediaColor.FromArgb(55, 0, 0, 0))
                    : new SolidColorBrush(MediaColor.FromArgb(50, 255, 255, 255));
                CardBorder.BorderThickness = new Thickness(1);
            }
        }

        public void AnimateFrame(RectDouble targetRect, ShelfModel shelf)
        {
            _isProgrammaticUpdate = true;

            double targetLeft = targetRect.X;
            double targetTop = targetRect.Y;
            double targetWidth = Math.Max(DisplayLayoutResolver.MinWidth, targetRect.Width);
            double targetHeight = Math.Max(DisplayLayoutResolver.CollapsedBarHeight, targetRect.Height);

            var duration = TimeSpan.FromMilliseconds(180);
            var easing = new CubicEase { EasingMode = EasingMode.EaseInOut };

            var leftAnim = new DoubleAnimation { To = targetLeft, Duration = duration, EasingFunction = easing };
            var topAnim = new DoubleAnimation { To = targetTop, Duration = duration, EasingFunction = easing };
            var widthAnim = new DoubleAnimation { To = targetWidth, Duration = duration, EasingFunction = easing };
            var heightAnim = new DoubleAnimation { To = targetHeight, Duration = duration, EasingFunction = easing };

            heightAnim.Completed += (_, _) =>
            {
                // アニメーションクロックを解除して以後のドラッグ・リサイズを妨げないようにする
                BeginAnimation(LeftProperty, null);
                BeginAnimation(TopProperty, null);
                BeginAnimation(WidthProperty, null);
                BeginAnimation(HeightProperty, null);

                Left = targetLeft;
                Top = targetTop;
                Width = targetWidth;
                Height = targetHeight;

                var latest = ShelfStore.Instance.GetShelf(ShelfId) ?? shelf;
                ApplyModel(latest);
                _isProgrammaticUpdate = false;
            };

            BeginAnimation(LeftProperty, leftAnim);
            BeginAnimation(TopProperty, topAnim);
            BeginAnimation(WidthProperty, widthAnim);
            BeginAnimation(HeightProperty, heightAnim);
        }

        #region Header Events & Window Dragging

        private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (TitleEditBox.Visibility == Visibility.Visible) return;

            if (e.ClickCount == 2)
            {
                ShelfStore.Instance.ToggleCollapse(ShelfId);
                e.Handled = true;
                return;
            }

            var shelf = ShelfStore.Instance.GetShelf(ShelfId);
            if (shelf == null || shelf.IsLocked) return;

            if (e.LeftButton == MouseButtonState.Pressed)
            {
                IsUserInteracting = true;
                try
                {
                    DragMove();
                    SnapToScreenEdges();
                    SaveCurrentPosition();
                }
                catch
                {
                    // DragMove 中断時は無視
                }
                finally
                {
                    IsUserInteracting = false;
                }
            }
        }

        private void SnapToScreenEdges()
        {
            const double snapDistance = 12.0;

            var currentRect = new RectDouble(Left, Top, Width, Height);
            var config = ShelfStore.Instance.CurrentDisplayConfig;
            var targetDisplay = config.BestDisplayFor(currentRect);
            var vis = targetDisplay?.VisibleFrame ?? new RectDouble(
                SystemParameters.VirtualScreenLeft,
                SystemParameters.VirtualScreenTop,
                SystemParameters.VirtualScreenWidth,
                SystemParameters.VirtualScreenHeight);

            if (Math.Abs(Left - vis.X) < snapDistance)
            {
                Left = vis.X;
            }
            else if (Math.Abs((Left + Width) - vis.Right) < snapDistance)
            {
                Left = vis.Right - Width;
            }

            if (Math.Abs(Top - vis.Y) < snapDistance)
            {
                Top = vis.Y;
            }
            else if (Math.Abs((Top + Height) - vis.Bottom) < snapDistance)
            {
                Top = vis.Bottom - Height;
            }
        }

        private void SaveCurrentPosition()
        {
            if (_isProgrammaticUpdate) return;
            ShelfStore.Instance.UpdateShelfFrameFromWindow(ShelfId, new RectDouble(Left, Top, Width, Height));
        }

        #endregion

        #region Title Inline Edit

        private void BeginTitleInlineEdit()
        {
            var shelf = ShelfStore.Instance.GetShelf(ShelfId);
            if (shelf == null) return;

            TitleEditBox.Text = shelf.Title;
            TitleTextBlock.Visibility = Visibility.Collapsed;
            TitleEditBox.Visibility = Visibility.Visible;
            TitleEditBox.Focus();
            TitleEditBox.SelectAll();
        }

        private void TitleEditBox_LostFocus(object sender, RoutedEventArgs e)
        {
            FinishTitleEdit();
        }

        private void TitleEditBox_KeyDown(object sender, WpfKeyEventArgs e)
        {
            if (e.Key == Key.Enter)
            {
                FinishTitleEdit();
                e.Handled = true;
            }
            else if (e.Key == Key.Escape)
            {
                var shelf = ShelfStore.Instance.GetShelf(ShelfId);
                TitleEditBox.Text = shelf?.Title ?? string.Empty;
                TitleEditBox.Visibility = Visibility.Collapsed;
                TitleTextBlock.Visibility = Visibility.Visible;
                e.Handled = true;
            }
        }

        private void FinishTitleEdit()
        {
            if (TitleEditBox.Visibility != Visibility.Visible) return;

            var newTitle = TitleEditBox.Text.Trim();
            if (string.IsNullOrEmpty(newTitle)) newTitle = "シェルフ";

            TitleEditBox.Visibility = Visibility.Collapsed;
            TitleTextBlock.Visibility = Visibility.Visible;
            ShelfStore.Instance.UpdateShelf(ShelfId, s => s.Title = newTitle);
        }

        #endregion

        #region Header Controls & Customize Popover

        private void CollapseButton_Click(object sender, RoutedEventArgs e)
        {
            ShelfStore.Instance.ToggleCollapse(ShelfId);
        }

        private void LockButton_Click(object sender, RoutedEventArgs e)
        {
            ShelfStore.Instance.UpdateShelf(ShelfId, s => s.IsLocked = !s.IsLocked);
        }

        private void AddButton_Click(object sender, RoutedEventArgs e)
        {
            var menu = new ContextMenu();
            var addFiles = new MenuItem { Header = "ファイルを追加..." };
            addFiles.Click += (_, _) => PromptAddFiles();
            var addFolder = new MenuItem { Header = "フォルダを追加..." };
            addFolder.Click += (_, _) => PromptAddFolder();

            menu.Items.Add(addFiles);
            menu.Items.Add(addFolder);
            menu.PlacementTarget = AddButton;
            menu.IsOpen = true;
        }

        private void EmptyAddButton_Click(object sender, RoutedEventArgs e)
        {
            PromptAddFiles();
        }

        private void CustomizeButton_Click(object sender, RoutedEventArgs e)
        {
            var shelf = ShelfStore.Instance.GetShelf(ShelfId);
            if (shelf == null) return;

            if (CustomizePopup.IsOpen)
            {
                CustomizePopup.IsOpen = false;
                return;
            }

            SyncCustomizePopup(shelf);
            CustomizePopup.IsOpen = true;
        }

        private void SyncCustomizePopup(ShelfModel shelf)
        {
            _isSyncingPopup = true;
            try
            {
                PopupTitleTextBox.Text = shelf.Title;

                if (PopupThemeComboBox.ItemsSource is IEnumerable<ThemeComboOption> options)
                {
                    PopupThemeComboBox.SelectedItem = options.FirstOrDefault(o => o.Theme == shelf.ThemeColor);
                }

                PopupOpacitySlider.Value = Math.Clamp(shelf.Opacity, 0.15, 0.95);
                PopupOpacityValueText.Text = $"{(int)Math.Round(shelf.Opacity * 100)}%";

                PopupIconSizeSlider.Value = Math.Clamp(shelf.IconSize, 32, 72);
                PopupIconSizeValueText.Text = $"{(int)Math.Round(shelf.IconSize)} px";

                PopupLockCheckBox.IsChecked = shelf.IsLocked;
            }
            finally
            {
                _isSyncingPopup = false;
            }
        }

        private void PopupTitleTextBox_LostFocus(object sender, RoutedEventArgs e)
        {
            CommitPopupTitle();
        }

        private void PopupTitleTextBox_KeyDown(object sender, WpfKeyEventArgs e)
        {
            if (e.Key == Key.Enter)
            {
                CommitPopupTitle();
                e.Handled = true;
            }
        }

        private void CommitPopupTitle()
        {
            if (_isSyncingPopup || !IsLoaded) return;
            var trimmed = PopupTitleTextBox.Text.Trim();
            if (string.IsNullOrEmpty(trimmed)) return;
            ShelfStore.Instance.UpdateShelf(ShelfId, s => s.Title = trimmed);
        }

        private void PopupThemeComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_isSyncingPopup || !IsLoaded || !CustomizePopup.IsOpen) return;
            if (PopupThemeComboBox.SelectedItem is ThemeComboOption option)
            {
                ShelfStore.Instance.UpdateShelf(ShelfId, s => s.ThemeColor = option.Theme);
            }
        }

        private void PopupOpacitySlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (_isSyncingPopup || !IsLoaded || !CustomizePopup.IsOpen) return;
            double val = Math.Round(e.NewValue, 2);
            PopupOpacityValueText.Text = $"{(int)Math.Round(val * 100)}%";
            _isUpdatingFromPopup = true;
            try
            {
                ShelfStore.Instance.UpdateShelf(ShelfId, s => s.Opacity = val, notifyTray: false);
            }
            finally
            {
                _isUpdatingFromPopup = false;
            }
        }

        private void PopupIconSizeSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (_isSyncingPopup || !IsLoaded || !CustomizePopup.IsOpen) return;
            double val = Math.Round(e.NewValue);
            PopupIconSizeValueText.Text = $"{(int)val} px";
            _isUpdatingFromPopup = true;
            try
            {
                ShelfStore.Instance.UpdateShelf(ShelfId, s => s.IconSize = val, notifyTray: false);
            }
            finally
            {
                _isUpdatingFromPopup = false;
            }
        }

        private void PopupLockCheckBox_Click(object sender, RoutedEventArgs e)
        {
            if (_isSyncingPopup || !IsLoaded || !CustomizePopup.IsOpen) return;
            bool locked = PopupLockCheckBox.IsChecked == true;
            ShelfStore.Instance.UpdateShelf(ShelfId, s => s.IsLocked = locked);
        }

        private void PopupDeleteButton_Click(object sender, RoutedEventArgs e)
        {
            CustomizePopup.IsOpen = false;
            ConfirmDeleteShelf();
        }

        private void PopupCloseButton_Click(object sender, RoutedEventArgs e)
        {
            CommitPopupTitle();
            CustomizePopup.IsOpen = false;
        }

        private void CardBorder_MouseRightButtonUp(object sender, MouseButtonEventArgs e)
        {
            // アイテムセル上の右クリックはアイテム側の ContextMenu に任せる
            if (e.OriginalSource is DependencyObject dep)
            {
                DependencyObject? current = dep;
                while (current != null && current != CardBorder)
                {
                    if (current is FrameworkElement fe && fe.Tag is ShelfItem)
                    {
                        return;
                    }
                    current = VisualTreeHelper.GetParent(current);
                }
            }

            ShowShelfContextMenu();
            e.Handled = true;
        }

        private void ShowShelfContextMenu()
        {
            var shelf = ShelfStore.Instance.GetShelf(ShelfId);
            if (shelf == null) return;

            var menu = new ContextMenu();

            var addFilesItem = new MenuItem { Header = "ファイルを追加..." };
            addFilesItem.Click += (_, _) => PromptAddFiles();
            menu.Items.Add(addFilesItem);

            var addFolderItem = new MenuItem { Header = "フォルダを追加..." };
            addFolderItem.Click += (_, _) => PromptAddFolder();
            menu.Items.Add(addFolderItem);

            menu.Items.Add(new Separator());

            var lockItem = new MenuItem { Header = shelf.IsLocked ? "位置ロックを解除" : "位置を固定（ロック）" };
            lockItem.Click += (_, _) => ShelfStore.Instance.UpdateShelf(ShelfId, m => m.IsLocked = !m.IsLocked);
            menu.Items.Add(lockItem);

            var collapseItem = new MenuItem { Header = shelf.IsCollapsed ? "シェルフを展開する" : "シェルフを折りたたむ" };
            collapseItem.Click += (_, _) => ShelfStore.Instance.ToggleCollapse(ShelfId);
            menu.Items.Add(collapseItem);

            var renameItem = new MenuItem { Header = "タイトルを変更..." };
            renameItem.Click += (_, _) => BeginTitleInlineEdit();
            menu.Items.Add(renameItem);

            var customizeItem = new MenuItem { Header = "シェルフのカスタマイズ..." };
            customizeItem.Click += (_, _) =>
            {
                SyncCustomizePopup(shelf);
                CustomizePopup.IsOpen = true;
            };
            menu.Items.Add(customizeItem);

            menu.Items.Add(new Separator());

            var newShelfItem = new MenuItem { Header = "新規シェルフを作成" };
            newShelfItem.Click += (_, _) => ShelfStore.Instance.CreateNewShelf();
            menu.Items.Add(newShelfItem);

            menu.Items.Add(new Separator());

            var deleteItem = new MenuItem
            {
                Header = "このシェルフを削除",
                Foreground = new SolidColorBrush(MediaColor.FromRgb(220, 50, 50))
            };
            deleteItem.Click += (_, _) => ConfirmDeleteShelf();
            menu.Items.Add(deleteItem);

            menu.IsOpen = true;
        }

        private void ConfirmDeleteShelf()
        {
            var shelf = ShelfStore.Instance.GetShelf(ShelfId);
            if (shelf == null) return;

            bool hasEvacuated = shelf.Items.Any(i => i.IsEvacuatedDesktopItem);
            string note = hasEvacuated
                ? "（デスクトップから退避中の項目は自動でデスクトップへ戻されます）"
                : "（登録されたファイル本体は削除されません）";

            var res = WpfMessageBox.Show(
                $"シェルフ「{shelf.Title}」を削除しますか？\n{note}",
                "DeskShelf",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question);

            if (res == MessageBoxResult.Yes)
            {
                ShelfStore.Instance.DeleteShelf(ShelfId);
            }
        }

        private void PromptAddFiles()
        {
            var dialog = new Microsoft.Win32.OpenFileDialog
            {
                Multiselect = true,
                Title = "シェルフに追加するファイルを選択"
            };
            if (dialog.ShowDialog() == true && dialog.FileNames.Length > 0)
            {
                ShelfStore.Instance.AddItems(ShelfId, dialog.FileNames);
            }
        }

        private void PromptAddFolder()
        {
            var dialog = new OpenFolderDialog
            {
                Multiselect = true,
                Title = "シェルフに追加するフォルダを選択"
            };
            if (dialog.ShowDialog() == true && dialog.FolderNames.Length > 0)
            {
                ShelfStore.Instance.AddItems(ShelfId, dialog.FolderNames);
            }
        }

        #endregion

        #region Multi-Edge Resizing

        private void ResizeThumb_DragStarted(object sender, DragStartedEventArgs e)
        {
            IsUserInteracting = true;
        }

        private void ResizeThumb_DragCompleted(object sender, DragCompletedEventArgs e)
        {
            IsUserInteracting = false;
            SaveCurrentPosition();
        }

        private void RightResizeThumb_DragDelta(object sender, DragDeltaEventArgs e)
        {
            var shelf = ShelfStore.Instance.GetShelf(ShelfId);
            if (shelf == null || shelf.IsLocked || shelf.IsCollapsed) return;

            Width = Math.Max(DisplayLayoutResolver.MinWidth, Width + e.HorizontalChange);
        }

        private void BottomResizeThumb_DragDelta(object sender, DragDeltaEventArgs e)
        {
            var shelf = ShelfStore.Instance.GetShelf(ShelfId);
            if (shelf == null || shelf.IsLocked || shelf.IsCollapsed) return;

            Height = Math.Max(DisplayLayoutResolver.MinExpandedHeight, Height + e.VerticalChange);
        }

        private void BottomRightResizeThumb_DragDelta(object sender, DragDeltaEventArgs e)
        {
            var shelf = ShelfStore.Instance.GetShelf(ShelfId);
            if (shelf == null || shelf.IsLocked || shelf.IsCollapsed) return;

            Width = Math.Max(DisplayLayoutResolver.MinWidth, Width + e.HorizontalChange);
            Height = Math.Max(DisplayLayoutResolver.MinExpandedHeight, Height + e.VerticalChange);
        }

        private void BottomLeftResizeThumb_DragDelta(object sender, DragDeltaEventArgs e)
        {
            var shelf = ShelfStore.Instance.GetShelf(ShelfId);
            if (shelf == null || shelf.IsLocked || shelf.IsCollapsed) return;

            double proposedWidth = Math.Max(DisplayLayoutResolver.MinWidth, Width - e.HorizontalChange);
            double widthDelta = proposedWidth - Width;
            Left -= widthDelta;
            Width = proposedWidth;

            Height = Math.Max(DisplayLayoutResolver.MinExpandedHeight, Height + e.VerticalChange);
        }

        #endregion

        #region Drag & Drop Items

        private void Shelf_DragEnter(object sender, WpfDragEventArgs e)
        {
            if (e.Data.GetDataPresent(WpfDataFormats.FileDrop))
            {
                _isDropTargeted = true;
                var shelf = ShelfStore.Instance.GetShelf(ShelfId);
                UpdateBorderHighlight(shelf?.ThemeColor.IsLight() ?? false);
            }
        }

        private void Shelf_DragOver(object sender, WpfDragEventArgs e)
        {
            if (e.Data.GetDataPresent(WpfDataFormats.FileDrop))
            {
                e.Effects = WpfDragDropEffects.Copy;
            }
            else
            {
                e.Effects = WpfDragDropEffects.None;
            }
            e.Handled = true;
        }

        private void Shelf_DragLeave(object sender, WpfDragEventArgs e)
        {
            _isDropTargeted = false;
            var shelf = ShelfStore.Instance.GetShelf(ShelfId);
            UpdateBorderHighlight(shelf?.ThemeColor.IsLight() ?? false);
        }

        private void Shelf_Drop(object sender, WpfDragEventArgs e)
        {
            _isDropTargeted = false;
            var shelf = ShelfStore.Instance.GetShelf(ShelfId);
            UpdateBorderHighlight(shelf?.ThemeColor.IsLight() ?? false);

            if (e.Data.GetDataPresent(WpfDataFormats.FileDrop))
            {
                if (e.Data.GetData(WpfDataFormats.FileDrop) is string[] files && files.Length > 0)
                {
                    ShelfStore.Instance.AddItems(ShelfId, files);
                }
            }
            e.Handled = true;
        }

        #endregion

        #region Item Actions & Context Menu

        private void Item_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ClickCount == 2 && sender is FrameworkElement element && element.Tag is ShelfItem item)
            {
                OpenOrPromptMissingItem(item);
                e.Handled = true;
            }
        }

        private void OpenOrPromptMissingItem(ShelfItem item)
        {
            if (item.Exists)
            {
                Win32Helper.OpenPath(item.Path);
            }
            else
            {
                var res = WpfMessageBox.Show(
                    $"「{item.DisplayName}」({item.Path}) は移動または削除された可能性があります。\nシェルフから登録解除しますか？",
                    "項目が見つかりません",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Warning);

                if (res == MessageBoxResult.Yes)
                {
                    ShelfStore.Instance.RemoveItem(ShelfId, item.Id);
                }
            }
        }

        private void ItemContextMenu_Opened(object sender, RoutedEventArgs e)
        {
            if (sender is ContextMenu menu &&
                menu.PlacementTarget is FrameworkElement element &&
                element.Tag is ShelfItem item)
            {
                var removeMenuItem = menu.Items.OfType<MenuItem>().LastOrDefault();
                if (removeMenuItem != null)
                {
                    removeMenuItem.Header = item.IsEvacuatedDesktopItem
                        ? "シェルフから外す（デスクトップに戻す）"
                        : "シェルフから登録解除";
                }
            }
        }

        private static ShelfItem? GetContextMenuItem(object sender)
        {
            if (sender is MenuItem menuItem && menuItem.Parent is ContextMenu contextMenu)
            {
                if (contextMenu.PlacementTarget is FrameworkElement element && element.Tag is ShelfItem item)
                {
                    return item;
                }
            }
            return null;
        }

        private void OnItemOpenClick(object sender, RoutedEventArgs e)
        {
            var item = GetContextMenuItem(sender);
            if (item != null) OpenOrPromptMissingItem(item);
        }

        private void OnItemShowInExplorerClick(object sender, RoutedEventArgs e)
        {
            var item = GetContextMenuItem(sender);
            if (item != null) Win32Helper.ShowInExplorer(item.Path);
        }

        private void OnItemCopyPathClick(object sender, RoutedEventArgs e)
        {
            var item = GetContextMenuItem(sender);
            if (item != null && !string.IsNullOrEmpty(item.Path))
            {
                try
                {
                    WpfClipboard.SetText(item.Path);
                }
                catch
                {
                    // クリップボードロック時は無視
                }
            }
        }

        private void OnItemRenameClick(object sender, RoutedEventArgs e)
        {
            var item = GetContextMenuItem(sender);
            if (item == null) return;

            var inputWindow = new Window
            {
                Title = "表示名の変更",
                Width = 340,
                SizeToContent = SizeToContent.Height,
                WindowStartupLocation = WindowStartupLocation.CenterScreen,
                ResizeMode = ResizeMode.NoResize,
                WindowStyle = WindowStyle.ToolWindow,
                Topmost = true
            };

            var stack = new StackPanel { Margin = new Thickness(16) };
            stack.Children.Add(new TextBlock
            {
                Text = "シェルフ上の表示名を入力してください（空欄で元の名前に戻す）:",
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 8)
            });
            var textBox = new WpfTextBox
            {
                Text = item.CustomLabel ?? item.DisplayName,
                Margin = new Thickness(0, 0, 0, 12),
                Padding = new Thickness(4, 3, 4, 3)
            };
            stack.Children.Add(textBox);

            var okButton = new System.Windows.Controls.Button
            {
                Content = "OK",
                Width = 80,
                Padding = new Thickness(8, 4, 8, 4),
                HorizontalAlignment = WpfHorizontalAlignment.Right,
                IsDefault = true
            };
            okButton.Click += (_, _) =>
            {
                var newName = textBox.Text.Trim();
                ShelfStore.Instance.UpdateShelf(ShelfId, shelf =>
                {
                    var target = shelf.Items.Find(i => i.Id == item.Id);
                    if (target != null)
                    {
                        target.CustomLabel = string.IsNullOrEmpty(newName) ? null : newName;
                    }
                });
                inputWindow.Close();
            };
            stack.Children.Add(okButton);
            inputWindow.Content = stack;
            inputWindow.Loaded += (_, _) =>
            {
                textBox.Focus();
                textBox.SelectAll();
            };
            inputWindow.ShowDialog();
        }

        private void OnItemRemoveClick(object sender, RoutedEventArgs e)
        {
            var item = GetContextMenuItem(sender);
            if (item == null) return;

            ShelfStore.Instance.RemoveItem(ShelfId, item.Id);
        }

        #endregion
    }
}
