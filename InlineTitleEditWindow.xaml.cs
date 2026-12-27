using System;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using MediaColor = System.Windows.Media.Color;
using WpfKeyEventArgs = System.Windows.Input.KeyEventArgs;

namespace DeskShelf
{
    /// <summary>
    /// シェルフヘッダー上のタイトル領域に重ねて表示するインライン編集用ウィンドウ。
    /// 通常のアクティブ化可能なトップレベルウィンドウとして開くことで、
    /// 最背面（HWND_BOTTOM）固定や Popup（WS_EX_NOACTIVATE）に起因する日本語 IME 切替不可を解消します。
    /// </summary>
    public partial class InlineTitleEditWindow : Window
    {
        private readonly Action<string> _onCommit;
        private readonly Action _onCancel;
        private bool _isCompleted;

        public InlineTitleEditWindow(
            string initialTitle,
            bool isLightTheme,
            RectDouble anchorRect,
            Action<string> onCommit,
            Action onCancel)
        {
            InitializeComponent();

            _onCommit = onCommit;
            _onCancel = onCancel;

            TitleTextBox.Text = initialTitle;
            ApplyTheme(isLightTheme);

            double editHeight = Math.Max(28, anchorRect.Height + 6);
            double editWidth = Math.Max(140, anchorRect.Width + 8);
            Left = anchorRect.X - 4;
            Top = anchorRect.Y + (anchorRect.Height - editHeight) / 2.0;
            Width = editWidth;
            Height = editHeight;
        }

        private void ApplyTheme(bool isLightTheme)
        {
            if (isLightTheme)
            {
                InputFrameBorder.Background = new SolidColorBrush(MediaColor.FromArgb(250, 255, 255, 255));
                TitleTextBox.Foreground = new SolidColorBrush(MediaColor.FromRgb(24, 26, 32));
                TitleTextBox.CaretBrush = new SolidColorBrush(MediaColor.FromRgb(24, 26, 32));
            }
            else
            {
                InputFrameBorder.Background = new SolidColorBrush(MediaColor.FromArgb(250, 26, 30, 39));
                TitleTextBox.Foreground = new SolidColorBrush(MediaColor.FromRgb(248, 250, 252));
                TitleTextBox.CaretBrush = new SolidColorBrush(MediaColor.FromRgb(248, 250, 252));
            }
        }

        private void Window_Loaded(object sender, RoutedEventArgs e)
        {
            Win32Helper.ActivateWindowForInput(this);

            Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
            {
                if (_isCompleted || !IsLoaded) return;
                Win32Helper.ActivateWindowForInput(this);
                TitleTextBox.Focus();
                Keyboard.Focus(TitleTextBox);
                TitleTextBox.SelectAll();
            });
        }

        private void TitleTextBox_KeyDown(object sender, WpfKeyEventArgs e)
        {
            if (e.Key == Key.Enter && e.ImeProcessedKey == Key.None)
            {
                CommitAndClose();
                e.Handled = true;
            }
            else if (e.Key == Key.Escape && e.ImeProcessedKey == Key.None)
            {
                CancelAndClose();
                e.Handled = true;
            }
        }

        private void Window_Deactivated(object sender, EventArgs e)
        {
            CommitAndClose();
        }

        private void CommitAndClose()
        {
            if (_isCompleted) return;
            _isCompleted = true;

            var trimmed = TitleTextBox.Text.Trim();
            if (string.IsNullOrEmpty(trimmed))
            {
                trimmed = "シェルフ";
            }

            _onCommit(trimmed);
            SafeClose();
        }

        private void CancelAndClose()
        {
            if (_isCompleted) return;
            _isCompleted = true;

            _onCancel();
            SafeClose();
        }

        public void DismissWithoutCommit()
        {
            CancelAndClose();
        }

        private void SafeClose()
        {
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
