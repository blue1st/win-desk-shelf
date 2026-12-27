using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;
using MediaColor = System.Windows.Media.Color;
using WpfButton = System.Windows.Controls.Button;
using WpfCursors = System.Windows.Input.Cursors;
using WpfKeyEventArgs = System.Windows.Input.KeyEventArgs;

namespace DeskShelf
{
    /// <summary>
    /// シェルフのカスタマイズ UI を提供するアクティブ化可能な専用ウィンドウ。
    /// WPF Popup（WS_EX_NOACTIVATE）を使わないため、タイトル入力欄で日本語 IME の切り替えが正常に動作します。
    /// </summary>
    public partial class ShelfCustomizeWindow : Window
    {
        private readonly Guid _shelfId;
        private readonly RectDouble _anchorRect;
        private readonly RectDouble _workArea;
        private readonly Action _onDeleteRequested;
        private readonly Action<bool> _onUpdatingLiveVisualsChanged;

        private readonly Dictionary<ShelfThemeColor, Border> _swatchRings = new();
        private bool _isSyncing;
        private bool _isClosing;

        public ShelfCustomizeWindow(
            Guid shelfId,
            ShelfModel shelf,
            RectDouble anchorRect,
            RectDouble workArea,
            Action onDeleteRequested,
            Action<bool> onUpdatingLiveVisualsChanged)
        {
            InitializeComponent();

            _shelfId = shelfId;
            _anchorRect = anchorRect;
            _workArea = workArea;
            _onDeleteRequested = onDeleteRequested;
            _onUpdatingLiveVisualsChanged = onUpdatingLiveVisualsChanged;

            BuildThemeSwatches();
            SyncFromModel(shelf);

            // 初回表示のチラつきを防ぐため、仮座標に置いて Loaded 後に実サイズで配置
            var initialPos = WindowPositionCalculator.CalculatePopoverPosition(_anchorRect, _workArea, Width, 380);
            Left = initialPos.Left;
            Top = initialPos.Top;
        }

        private void BuildThemeSwatches()
        {
            ThemeSwatchesGrid.Children.Clear();
            _swatchRings.Clear();

            foreach (var theme in Enum.GetValues<ShelfThemeColor>())
            {
                var color = theme.GetColor();
                var ring = new Border
                {
                    Width = 30,
                    Height = 30,
                    CornerRadius = new CornerRadius(15),
                    Padding = new Thickness(2),
                    BorderThickness = new Thickness(2),
                    BorderBrush = System.Windows.Media.Brushes.Transparent,
                    Background = System.Windows.Media.Brushes.Transparent,
                    HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
                    VerticalAlignment = System.Windows.VerticalAlignment.Center
                };

                var circle = new Ellipse
                {
                    Width = 22,
                    Height = 22,
                    Fill = new SolidColorBrush(color),
                    Stroke = theme.IsLight()
                        ? new SolidColorBrush(MediaColor.FromArgb(120, 100, 116, 139))
                        : new SolidColorBrush(MediaColor.FromArgb(80, 255, 255, 255)),
                    StrokeThickness = 1
                };
                ring.Child = circle;

                var swatchButton = new WpfButton
                {
                    Content = ring,
                    Background = System.Windows.Media.Brushes.Transparent,
                    BorderThickness = new Thickness(0),
                    Padding = new Thickness(0),
                    Width = 34,
                    Height = 34,
                    Cursor = WpfCursors.Hand,
                    ToolTip = theme.GetLabel(),
                    Template = CreateTransparentButtonTemplate()
                };

                var capturedTheme = theme;
                swatchButton.Click += (_, _) =>
                {
                    if (_isSyncing) return;
                    UpdateSelectedSwatchVisual(capturedTheme);
                    ShelfStore.Instance.UpdateShelf(_shelfId, s => s.ThemeColor = capturedTheme);
                };

                _swatchRings[theme] = ring;
                ThemeSwatchesGrid.Children.Add(swatchButton);
            }
        }

        private static ControlTemplate CreateTransparentButtonTemplate()
        {
            var template = new ControlTemplate(typeof(WpfButton));
            var presenter = new FrameworkElementFactory(typeof(ContentPresenter));
            presenter.SetValue(HorizontalAlignmentProperty, System.Windows.HorizontalAlignment.Center);
            presenter.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
            template.VisualTree = presenter;
            return template;
        }

        private void UpdateSelectedSwatchVisual(ShelfThemeColor selected)
        {
            SelectedThemeNameText.Text = selected.GetLabel();

            var activeBrush = new SolidColorBrush(MediaColor.FromRgb(129, 140, 248));
            foreach (var kvp in _swatchRings)
            {
                kvp.Value.BorderBrush = kvp.Key == selected
                    ? activeBrush
                    : System.Windows.Media.Brushes.Transparent;
            }
        }

        public void SyncFromModel(ShelfModel shelf)
        {
            _isSyncing = true;
            try
            {
                if (!TitleTextBox.IsKeyboardFocused)
                {
                    TitleTextBox.Text = shelf.Title;
                }

                UpdateSelectedSwatchVisual(shelf.ThemeColor);

                OpacitySlider.Value = Math.Clamp(shelf.Opacity, 0.15, 0.95);
                OpacityValueText.Text = $"{(int)Math.Round(shelf.Opacity * 100)}%";

                IconSizeSlider.Value = Math.Clamp(shelf.IconSize, 32, 72);
                IconSizeValueText.Text = $"{(int)Math.Round(shelf.IconSize)} px";

                LockToggleCheckBox.IsChecked = shelf.IsLocked;
            }
            finally
            {
                _isSyncing = false;
            }
        }

        private void Window_Loaded(object sender, RoutedEventArgs e)
        {
            UpdateLayout();
            double actualHeight = ActualHeight > 0 ? ActualHeight : 380;
            double actualWidth = ActualWidth > 0 ? ActualWidth : Width;
            var placed = WindowPositionCalculator.CalculatePopoverPosition(_anchorRect, _workArea, actualWidth, actualHeight);
            Left = placed.Left;
            Top = placed.Top;

            AnimateEntrance(placed.OpensUpward);

            Win32Helper.ActivateWindowForInput(this);
            Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
            {
                if (_isClosing || !IsLoaded) return;
                Win32Helper.ActivateWindowForInput(this);
            });
        }

        private void AnimateEntrance(bool opensUpward)
        {
            RootCard.Opacity = 0;
            CardTranslate.Y = opensUpward ? 6 : -6;

            var duration = TimeSpan.FromMilliseconds(130);
            var easing = new CubicEase { EasingMode = EasingMode.EaseOut };

            RootCard.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, duration) { EasingFunction = easing });
            CardTranslate.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(CardTranslate.Y, 0, duration) { EasingFunction = easing });
        }

        private void Window_Deactivated(object sender, EventArgs e)
        {
            CommitTitleIfChanged();
            SafeClose();
        }

        private void Window_PreviewKeyDown(object sender, WpfKeyEventArgs e)
        {
            if (e.Key == Key.Escape && e.ImeProcessedKey == Key.None)
            {
                CommitTitleIfChanged();
                SafeClose();
                e.Handled = true;
            }
        }

        private void TitleTextBox_LostFocus(object sender, RoutedEventArgs e)
        {
            CommitTitleIfChanged();
        }

        private void TitleTextBox_KeyDown(object sender, WpfKeyEventArgs e)
        {
            if (e.Key == Key.Enter && e.ImeProcessedKey == Key.None)
            {
                CommitTitleIfChanged();
                Keyboard.ClearFocus();
                e.Handled = true;
            }
        }

        private void CommitTitleIfChanged()
        {
            if (_isSyncing || !IsLoaded) return;
            var trimmed = TitleTextBox.Text.Trim();
            if (string.IsNullOrEmpty(trimmed)) return;

            var current = ShelfStore.Instance.GetShelf(_shelfId);
            if (current != null && !string.Equals(current.Title, trimmed, StringComparison.Ordinal))
            {
                ShelfStore.Instance.UpdateShelf(_shelfId, s => s.Title = trimmed);
            }
        }

        private void OpacitySlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (_isSyncing || !IsLoaded) return;
            double val = Math.Round(e.NewValue, 2);
            OpacityValueText.Text = $"{(int)Math.Round(val * 100)}%";

            _onUpdatingLiveVisualsChanged(true);
            try
            {
                ShelfStore.Instance.UpdateShelf(_shelfId, s => s.Opacity = val, notifyTray: false);
            }
            finally
            {
                _onUpdatingLiveVisualsChanged(false);
            }
        }

        private void IconSizeSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (_isSyncing || !IsLoaded) return;
            double val = Math.Round(e.NewValue);
            IconSizeValueText.Text = $"{(int)val} px";

            _onUpdatingLiveVisualsChanged(true);
            try
            {
                ShelfStore.Instance.UpdateShelf(_shelfId, s => s.IconSize = val, notifyTray: false);
            }
            finally
            {
                _onUpdatingLiveVisualsChanged(false);
            }
        }

        private void LockToggleCheckBox_Click(object sender, RoutedEventArgs e)
        {
            if (_isSyncing || !IsLoaded) return;
            bool locked = LockToggleCheckBox.IsChecked == true;
            ShelfStore.Instance.UpdateShelf(_shelfId, s => s.IsLocked = locked);
        }

        private void DeleteButton_Click(object sender, RoutedEventArgs e)
        {
            SafeClose();
            _onDeleteRequested();
        }

        private void CloseButton_Click(object sender, RoutedEventArgs e)
        {
            CommitTitleIfChanged();
            SafeClose();
        }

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
