using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using MediaBrushes = System.Windows.Media.Brushes;
using MediaColor = System.Windows.Media.Color;
using WpfCheckBox = System.Windows.Controls.CheckBox;
using WpfCursors = System.Windows.Input.Cursors;
using WpfImage = System.Windows.Controls.Image;
using WpfKeyEventArgs = System.Windows.Input.KeyEventArgs;

namespace DeskShelf
{
    /// <summary>
    /// 全ユーザー共通デスクトップ（C:\Users\Public\Desktop）の項目を
    /// 1 回の管理者確認（UAC）で個人デスクトップ移行またはシェルフへ一括退避するダイアログ。
    /// </summary>
    public partial class CommonDesktopMigrateWindow : Window
    {
        private sealed class EntryRow
        {
            public string FullPath { get; }
            public string DisplayName { get; }
            public string KindLabel { get; }
            public WpfCheckBox CheckBox { get; }

            public EntryRow(string fullPath, string displayName, string kindLabel, WpfCheckBox checkBox)
            {
                FullPath = fullPath;
                DisplayName = displayName;
                KindLabel = kindLabel;
                CheckBox = checkBox;
            }
        }

        private readonly List<EntryRow> _rows = new();
        private Guid? _selectedShelfId;
        private bool _createNewShelf;
        private bool _isExecuting;

        private CommonDesktopMigrateWindow(Guid? initialTargetShelfId)
        {
            InitializeComponent();

            InitializeTargetShelf(initialTargetShelfId);
            if (initialTargetShelfId.HasValue)
            {
                ImportToShelfRadio.IsChecked = true;
            }
            else
            {
                MoveToPersonalRadio.IsChecked = true;
            }

            LoadCommonDesktopItems();
            UpdateModeUI();
            UpdateSelectionUI();
        }

        public static void ShowForStore()
        {
            var dialog = new CommonDesktopMigrateWindow(initialTargetShelfId: null);
            dialog.ShowDialog();
        }

        public static void ShowForShelf(Guid shelfId)
        {
            var dialog = new CommonDesktopMigrateWindow(initialTargetShelfId: shelfId);
            dialog.ShowDialog();
        }

        private void InitializeTargetShelf(Guid? preferredShelfId)
        {
            var store = ShelfStore.Instance;
            if (preferredShelfId.HasValue && store.GetShelf(preferredShelfId.Value) != null)
            {
                _selectedShelfId = preferredShelfId.Value;
                _createNewShelf = false;
            }
            else if (store.Shelves.Count > 0)
            {
                _selectedShelfId = store.Shelves[0].Id;
                _createNewShelf = false;
            }
            else
            {
                _selectedShelfId = null;
                _createNewShelf = true;
            }

            UpdateTargetShelfDisplay();
        }

        private void LoadCommonDesktopItems()
        {
            _rows.Clear();
            ItemsListPanel.Children.Clear();

            var items = ShelfStore.Instance.GetCommonDesktopItems();
            if (items.Count == 0)
            {
                ItemsScrollViewer.Visibility = Visibility.Collapsed;
                EmptyStateText.Visibility = Visibility.Visible;
                SelectAllButton.IsEnabled = false;
                DeselectAllButton.IsEnabled = false;
                return;
            }

            ItemsScrollViewer.Visibility = Visibility.Visible;
            EmptyStateText.Visibility = Visibility.Collapsed;
            SelectAllButton.IsEnabled = true;
            DeselectAllButton.IsEnabled = true;

            for (int i = 0; i < items.Count; i++)
            {
                var path = items[i];
                var row = CreateEntryRow(path, isLast: i == items.Count - 1, out var visualRow);
                _rows.Add(row);
                ItemsListPanel.Children.Add(visualRow);
            }
        }

        private EntryRow CreateEntryRow(string fullPath, bool isLast, out Border container)
        {
            bool isDir = Directory.Exists(fullPath);
            string displayName = isDir
                ? new DirectoryInfo(fullPath).Name
                : (string.IsNullOrEmpty(Path.GetFileNameWithoutExtension(fullPath))
                    ? Path.GetFileName(fullPath)
                    : Path.GetFileNameWithoutExtension(fullPath));

            string kindLabel;
            if (isDir)
            {
                kindLabel = "フォルダ";
            }
            else
            {
                var ext = Path.GetExtension(fullPath);
                kindLabel = ext.ToLowerInvariant() switch
                {
                    ".lnk" => "ショートカット",
                    ".url" => "Web リンク",
                    "" => "ファイル",
                    _ => ext.TrimStart('.').ToUpperInvariant()
                };
            }

            var checkBox = new WpfCheckBox
            {
                Style = (Style)FindResource("ItemCheckBoxStyle"),
                IsChecked = true,
                Margin = new Thickness(0, 0, 10, 0)
            };
            checkBox.Checked += (_, _) => UpdateSelectionUI();
            checkBox.Unchecked += (_, _) => UpdateSelectionUI();

            var iconImage = new WpfImage
            {
                Width = 20,
                Height = 20,
                Source = Win32Helper.GetIconForPath(fullPath),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 9, 0)
            };

            var nameText = new TextBlock
            {
                Text = displayName,
                FontSize = 12,
                Foreground = new SolidColorBrush(MediaColor.FromRgb(241, 245, 249)),
                TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center
            };

            var badge = new Border
            {
                Background = new SolidColorBrush(MediaColor.FromArgb(24, 255, 255, 255)),
                CornerRadius = new CornerRadius(5),
                Padding = new Thickness(6, 2, 6, 2),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(8, 0, 0, 0),
                Child = new TextBlock
                {
                    Text = kindLabel,
                    FontSize = 10,
                    Foreground = new SolidColorBrush(MediaColor.FromArgb(165, 255, 255, 255))
                }
            };

            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            Grid.SetColumn(checkBox, 0);
            Grid.SetColumn(iconImage, 1);
            Grid.SetColumn(nameText, 2);
            Grid.SetColumn(badge, 3);

            grid.Children.Add(checkBox);
            grid.Children.Add(iconImage);
            grid.Children.Add(nameText);
            grid.Children.Add(badge);

            var rowBorder = new Border
            {
                CornerRadius = new CornerRadius(7),
                Padding = new Thickness(8, 6, 8, 6),
                Margin = new Thickness(0, 0, 0, isLast ? 0 : 2),
                Background = MediaBrushes.Transparent,
                Cursor = WpfCursors.Hand,
                ToolTip = fullPath,
                Child = grid
            };

            rowBorder.MouseEnter += (_, _) =>
            {
                rowBorder.Background = new SolidColorBrush(MediaColor.FromArgb(22, 255, 255, 255));
            };
            rowBorder.MouseLeave += (_, _) =>
            {
                rowBorder.Background = MediaBrushes.Transparent;
            };
            rowBorder.MouseLeftButtonUp += (_, e) =>
            {
                if (e.OriginalSource is DependencyObject dep && IsDescendantOf(dep, checkBox))
                {
                    return;
                }
                checkBox.IsChecked = !(checkBox.IsChecked == true);
            };

            container = rowBorder;
            return new EntryRow(fullPath, displayName, kindLabel, checkBox);
        }

        private static bool IsDescendantOf(DependencyObject source, DependencyObject ancestor)
        {
            DependencyObject? current = source;
            while (current != null)
            {
                if (ReferenceEquals(current, ancestor)) return true;
                current = VisualTreeHelper.GetParent(current);
            }
            return false;
        }

        private void UpdateTargetShelfDisplay()
        {
            if (_createNewShelf)
            {
                TargetShelfDot.Fill = new SolidColorBrush(MediaColor.FromRgb(99, 102, 241));
                TargetShelfNameText.Text = "＋ 新しいシェルフを作成して取り込む";
                return;
            }

            var shelf = _selectedShelfId.HasValue
                ? ShelfStore.Instance.GetShelf(_selectedShelfId.Value)
                : ShelfStore.Instance.Shelves.FirstOrDefault();

            if (shelf != null)
            {
                _selectedShelfId = shelf.Id;
                TargetShelfDot.Fill = new SolidColorBrush(shelf.ThemeColor.GetColor());
                TargetShelfNameText.Text = $"{shelf.Title} ({shelf.Items.Count} 項目)";
            }
            else
            {
                _createNewShelf = true;
                TargetShelfDot.Fill = new SolidColorBrush(MediaColor.FromRgb(99, 102, 241));
                TargetShelfNameText.Text = "＋ 新しいシェルフを作成して取り込む";
            }
        }

        private void UpdateModeUI()
        {
            if (TargetShelfPanel == null || ImportToShelfRadio == null) return;
            TargetShelfPanel.Visibility = ImportToShelfRadio.IsChecked == true
                ? Visibility.Visible
                : Visibility.Collapsed;
            UpdateSelectionUI();
        }

        private void UpdateSelectionUI()
        {
            if (SelectionSummaryText == null || ExecuteButton == null) return;

            int total = _rows.Count;
            int selected = _rows.Count(r => r.CheckBox.IsChecked == true);

            SelectionSummaryText.Text = $"対象項目 ({selected} / {total} 件選択)";

            bool isShelfMode = ImportToShelfRadio?.IsChecked == true;
            ExecuteButton.IsEnabled = !_isExecuting && selected > 0;
            ExecuteButton.Content = isShelfMode
                ? (selected > 0 ? $"{selected} 件を取り込む" : "シェルフに取り込む")
                : (selected > 0 ? $"{selected} 件を個人へ移行" : "個人デスクトップへ移行");
        }

        private void ShowStatus(string message)
        {
            StatusBannerText.Text = message;
            StatusBanner.Visibility = Visibility.Visible;
        }

        private void HideStatus()
        {
            StatusBanner.Visibility = Visibility.Collapsed;
        }

        private void Window_Loaded(object sender, RoutedEventArgs e)
        {
            RootCard.Opacity = 0;
            CardTranslate.Y = 8;

            var duration = TimeSpan.FromMilliseconds(140);
            var easing = new CubicEase { EasingMode = EasingMode.EaseOut };
            RootCard.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, duration) { EasingFunction = easing });
            CardTranslate.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(8, 0, duration) { EasingFunction = easing });

            Win32Helper.ActivateWindowForInput(this);
            Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
            {
                if (IsLoaded)
                {
                    Win32Helper.ActivateWindowForInput(this);
                }
            });
        }

        private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (e.LeftButton == MouseButtonState.Pressed)
            {
                try { DragMove(); } catch { }
            }
        }

        private void Window_PreviewKeyDown(object sender, WpfKeyEventArgs e)
        {
            if (e.Key == Key.Escape && !_isExecuting)
            {
                Close();
                e.Handled = true;
            }
        }

        private void SelectAllButton_Click(object sender, RoutedEventArgs e)
        {
            foreach (var row in _rows)
            {
                row.CheckBox.IsChecked = true;
            }
            UpdateSelectionUI();
        }

        private void DeselectAllButton_Click(object sender, RoutedEventArgs e)
        {
            foreach (var row in _rows)
            {
                row.CheckBox.IsChecked = false;
            }
            UpdateSelectionUI();
        }

        private void ModeRadio_Checked(object sender, RoutedEventArgs e)
        {
            UpdateModeUI();
        }

        private void TargetShelfButton_Click(object sender, RoutedEventArgs e)
        {
            var menu = new ContextMenu();
            var shelves = ShelfStore.Instance.Shelves;

            foreach (var shelf in shelves)
            {
                var targetId = shelf.Id;
                var item = new MenuItem
                {
                    Header = $"{shelf.Title} ({shelf.Items.Count} 項目)"
                };
                item.Click += (_, _) =>
                {
                    _selectedShelfId = targetId;
                    _createNewShelf = false;
                    UpdateTargetShelfDisplay();
                };
                menu.Items.Add(item);
            }

            if (shelves.Count > 0)
            {
                menu.Items.Add(new Separator());
            }

            var createNewItem = new MenuItem { Header = "＋ 新しいシェルフを作成して取り込む" };
            createNewItem.Click += (_, _) =>
            {
                _selectedShelfId = null;
                _createNewShelf = true;
                UpdateTargetShelfDisplay();
            };
            menu.Items.Add(createNewItem);

            menu.PlacementTarget = TargetShelfButton;
            menu.IsOpen = true;
        }

        private void ExecuteButton_Click(object sender, RoutedEventArgs e)
        {
            if (_isExecuting) return;

            var selectedPaths = _rows
                .Where(r => r.CheckBox.IsChecked == true)
                .Select(r => r.FullPath)
                .ToList();

            if (selectedPaths.Count == 0) return;

            _isExecuting = true;
            HideStatus();
            UpdateSelectionUI();

            try
            {
                if (ImportToShelfRadio.IsChecked == true)
                {
                    var result = ShelfStore.Instance.EvacuateCommonDesktopItemsToShelf(
                        targetShelfId: _selectedShelfId,
                        paths: selectedPaths,
                        createNewShelf: _createNewShelf,
                        newShelfTitle: "アプリ・ショートカット");

                    if (result.WasCancelled)
                    {
                        ShowStatus("管理者権限の確認（UAC）がキャンセルされました。元の項目は変更されていません。");
                        return;
                    }

                    if (result.Evacuated.Count > 0 && result.Errors.Count == 0)
                    {
                        Close();
                        return;
                    }
                }
                else
                {
                    var result = ShelfStore.Instance.MigrateCommonDesktopItemsToPersonalDesktop(selectedPaths);
                    if (result.WasCancelled)
                    {
                        ShowStatus("管理者権限の確認（UAC）がキャンセルされました。元の項目は変更されていません。");
                        return;
                    }

                    if (result.Migrated.Count > 0 && result.Errors.Count == 0)
                    {
                        Close();
                        return;
                    }
                }

                // 部分成功またはエラー時は残存項目を再読み込みして一覧を更新
                LoadCommonDesktopItems();
                UpdateTargetShelfDisplay();
            }
            finally
            {
                _isExecuting = false;
                UpdateSelectionUI();
            }
        }

        private void CancelButton_Click(object sender, RoutedEventArgs e)
        {
            if (_isExecuting) return;
            Close();
        }
    }
}
