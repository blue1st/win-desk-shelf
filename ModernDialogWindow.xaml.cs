using System;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using MediaColor = System.Windows.Media.Color;
using WpfKeyEventArgs = System.Windows.Input.KeyEventArgs;

namespace DeskShelf
{
    public enum ModernDialogKind
    {
        Info,
        Question,
        Warning,
        Error,
        Danger,
        Edit,
        Update
    }

    public enum ModernDialogChoice
    {
        Dismissed,
        Primary,
        Secondary
    }

    public sealed record ConfirmWithOptionResult(ModernDialogChoice Choice, bool OptionChecked);

    public sealed record UpdateDialogResult(bool OpenRelease, bool SkipVersion);

    /// <summary>
    /// アプリ全体で統一された Fluent Dark スタイルの確認・通知・入力・アップデートダイアログ。
    /// </summary>
    public partial class ModernDialogWindow : Window
    {
        private const string IconInfo = "M13,9H11V7H13M13,17H11V11H13M12,2A10,10 0 0,0 2,12A10,10 0 0,0 12,22A10,10 0 0,0 22,12A10,10 0 0,0 12,2Z";
        private const string IconQuestion = "M15.07,11.25L14.17,12.17C13.45,12.89 13,13.5 13,15H11V14.5C11,13.39 11.45,12.39 12.17,11.67L13.41,10.41C13.78,10.05 14,9.55 14,9C14,7.89 13.1,7 12,7A2,2 0 0,0 10,9H8A4,4 0 0,1 12,5A4,4 0 0,1 16,9C16,9.88 15.64,10.67 15.07,11.25M13,19H11V17H13M12,2A10,10 0 0,0 2,12A10,10 0 0,0 12,22A10,10 0 0,0 22,12C22,6.47 17.5,2 12,2Z";
        private const string IconWarning = "M13,14H11V10H13M13,18H11V16H13M1,21H23L12,2L1,21Z";
        private const string IconDanger = "M6,19A2,2 0 0,0 8,21H16A2,2 0 0,0 18,19V7H6V19M19,4H15.5L14.5,3H9.5L8.5,4H5V6H19V4Z";
        private const string IconEdit = "M20.71,7.04C21.1,6.65 21.1,6 20.71,5.63L18.37,3.29C18,2.9 17.35,2.9 16.96,3.29L15.12,5.12L18.87,8.87M3,17.25V21H6.75L17.81,9.93L14.06,6.18L3,17.25Z";
        private const string IconUpdate = "M12,2L14.8,8.6L22,9.3L16.5,14L18.2,21L12,17.3L5.8,21L7.5,14L2,9.3L9.2,8.6L12,2Z";

        private bool _isConfirmed;
        private ModernDialogChoice _choice = ModernDialogChoice.Dismissed;
        private bool _focusInputOnLoad;

        private ModernDialogWindow()
        {
            InitializeComponent();
        }

        private void ConfigureKind(ModernDialogKind kind, bool isDangerousPrimary)
        {
            switch (kind)
            {
                case ModernDialogKind.Warning:
                    SetBadge(IconWarning, MediaColor.FromArgb(36, 245, 158, 11), MediaColor.FromArgb(80, 245, 158, 11), MediaColor.FromRgb(252, 211, 77));
                    break;
                case ModernDialogKind.Error:
                    SetBadge(IconWarning, MediaColor.FromArgb(36, 239, 68, 68), MediaColor.FromArgb(80, 248, 113, 113), MediaColor.FromRgb(252, 165, 165));
                    break;
                case ModernDialogKind.Danger:
                    SetBadge(IconDanger, MediaColor.FromArgb(36, 239, 68, 68), MediaColor.FromArgb(80, 248, 113, 113), MediaColor.FromRgb(252, 165, 165));
                    break;
                case ModernDialogKind.Edit:
                    SetBadge(IconEdit, MediaColor.FromArgb(36, 99, 102, 241), MediaColor.FromArgb(78, 129, 140, 248), MediaColor.FromRgb(165, 180, 252));
                    break;
                case ModernDialogKind.Update:
                    SetBadge(IconUpdate, MediaColor.FromArgb(44, 99, 102, 241), MediaColor.FromArgb(92, 129, 140, 248), MediaColor.FromRgb(165, 180, 252));
                    break;
                case ModernDialogKind.Question:
                    SetBadge(IconQuestion, MediaColor.FromArgb(36, 99, 102, 241), MediaColor.FromArgb(78, 129, 140, 248), MediaColor.FromRgb(165, 180, 252));
                    break;
                default:
                    SetBadge(IconInfo, MediaColor.FromArgb(36, 59, 130, 246), MediaColor.FromArgb(78, 96, 165, 250), MediaColor.FromRgb(147, 197, 253));
                    break;
            }

            if (isDangerousPrimary)
            {
                PrimaryButton.Style = (Style)FindResource("ModernDangerButtonStyle");
            }
        }

        private void SetBadge(string pathData, MediaColor bg, MediaColor border, MediaColor iconColor)
        {
            IconPath.Data = Geometry.Parse(pathData);
            IconBadge.Background = new SolidColorBrush(bg);
            IconBadge.BorderBrush = new SolidColorBrush(border);
            IconPath.Fill = new SolidColorBrush(iconColor);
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
                if (!IsLoaded) return;
                Win32Helper.ActivateWindowForInput(this);
                if (_focusInputOnLoad)
                {
                    InputTextBox.Focus();
                    Keyboard.Focus(InputTextBox);
                    InputTextBox.SelectAll();
                }
            });
        }

        private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (e.LeftButton == MouseButtonState.Pressed)
            {
                try
                {
                    DragMove();
                }
                catch
                {
                    // ignore
                }
            }
        }

        private void Window_PreviewKeyDown(object sender, WpfKeyEventArgs e)
        {
            if (e.Key == Key.Escape && e.ImeProcessedKey == Key.None)
            {
                _isConfirmed = false;
                _choice = ModernDialogChoice.Dismissed;
                Close();
                e.Handled = true;
            }
            else if (e.Key == Key.Enter && e.ImeProcessedKey == Key.None && !_focusInputOnLoad)
            {
                _isConfirmed = true;
                _choice = ModernDialogChoice.Primary;
                Close();
                e.Handled = true;
            }
        }

        private void InputTextBox_KeyDown(object sender, WpfKeyEventArgs e)
        {
            if (e.Key == Key.Enter && e.ImeProcessedKey == Key.None)
            {
                _isConfirmed = true;
                _choice = ModernDialogChoice.Primary;
                Close();
                e.Handled = true;
            }
        }

        private void PrimaryButton_Click(object sender, RoutedEventArgs e)
        {
            _isConfirmed = true;
            _choice = ModernDialogChoice.Primary;
            Close();
        }

        private void CancelButton_Click(object sender, RoutedEventArgs e)
        {
            _isConfirmed = false;
            _choice = ReferenceEquals(sender, SecondaryButton)
                ? ModernDialogChoice.Secondary
                : ModernDialogChoice.Dismissed;
            Close();
        }

        public static bool Confirm(
            string title,
            string message,
            string confirmText = "実行する",
            string cancelText = "キャンセル",
            ModernDialogKind kind = ModernDialogKind.Question,
            bool isDangerous = false)
        {
            var dialog = new ModernDialogWindow();
            dialog.Title = title;
            dialog.TitleText.Text = title;
            dialog.MessageText.Text = message;
            dialog.MessageText.Visibility = Visibility.Visible;
            dialog.PrimaryButton.Content = confirmText;
            dialog.SecondaryButton.Content = cancelText;
            dialog.ConfigureKind(kind, isDangerous);
            dialog.ShowDialog();
            return dialog._isConfirmed;
        }

        public static ConfirmWithOptionResult ConfirmWithOption(
            string title,
            string message,
            string optionLabel,
            bool initialOptionChecked = false,
            string primaryText = "実行する",
            string secondaryText = "キャンセル",
            ModernDialogKind kind = ModernDialogKind.Question,
            bool isDangerous = false)
        {
            var dialog = new ModernDialogWindow { Width = 472 };
            dialog.Title = title;
            dialog.TitleText.Text = title;
            dialog.MessageText.Text = message;
            dialog.MessageText.Visibility = Visibility.Visible;
            dialog.OptionToggleCheckBox.Content = optionLabel;
            dialog.OptionToggleCheckBox.IsChecked = initialOptionChecked;
            dialog.OptionToggleContainer.Visibility = Visibility.Visible;
            dialog.PrimaryButton.Content = primaryText;
            dialog.SecondaryButton.Content = secondaryText;
            dialog.ConfigureKind(kind, isDangerous);
            dialog.ShowDialog();
            return new ConfirmWithOptionResult(
                Choice: dialog._choice,
                OptionChecked: dialog.OptionToggleCheckBox.IsChecked == true);
        }

        public static void Alert(
            string title,
            string message,
            ModernDialogKind kind = ModernDialogKind.Info,
            string okText = "OK")
        {
            var dialog = new ModernDialogWindow();
            dialog.Title = title;
            dialog.TitleText.Text = title;
            dialog.MessageText.Text = message;
            dialog.MessageText.Visibility = Visibility.Visible;
            dialog.SecondaryButton.Visibility = Visibility.Collapsed;
            dialog.PrimaryButton.Content = okText;
            dialog.ConfigureKind(kind, isDangerousPrimary: false);
            dialog.ShowDialog();
        }

        public static string? PromptText(
            string title,
            string message,
            string initialValue,
            string confirmText = "保存",
            string cancelText = "キャンセル")
        {
            var dialog = new ModernDialogWindow
            {
                Width = 408,
                _focusInputOnLoad = true
            };
            dialog.Title = title;
            dialog.TitleText.Text = title;
            dialog.MessageText.Text = message;
            dialog.MessageText.Visibility = Visibility.Visible;
            dialog.InputTextBox.Text = initialValue;
            dialog.InputTextBox.Visibility = Visibility.Visible;
            dialog.PrimaryButton.Content = confirmText;
            dialog.SecondaryButton.Content = cancelText;
            dialog.ConfigureKind(ModernDialogKind.Edit, isDangerousPrimary: false);
            dialog.ShowDialog();
            return dialog._isConfirmed ? dialog.InputTextBox.Text : null;
        }

        public static UpdateDialogResult ShowUpdateAvailable(
            string currentVersion,
            GitHubRelease release,
            string? trimmedNotes,
            bool isCurrentlySkipped)
        {
            var dialog = new ModernDialogWindow
            {
                Width = 480
            };
            dialog.Title = "DeskShelf アップデート";
            dialog.TitleText.Text = $"DeskShelf v{release.DisplayVersion} が利用可能です";
            dialog.SubtitleText.Text = "新しいリリースが GitHub で公開されています";
            dialog.SubtitleText.Visibility = Visibility.Visible;

            dialog.CurrentVersionPillText.Text = $"現在 v{currentVersion}";
            dialog.NextVersionPillText.Text = $"最新 v{release.DisplayVersion}";
            dialog.VersionTransitionBox.Visibility = Visibility.Visible;

            if (!string.IsNullOrWhiteSpace(trimmedNotes))
            {
                dialog.NotesTextBlock.Text = trimmedNotes;
                dialog.NotesContainer.Visibility = Visibility.Visible;
            }

            dialog.OptionToggleCheckBox.Content = $"v{release.DisplayVersion} の自動通知をスキップ";
            dialog.OptionToggleCheckBox.IsChecked = isCurrentlySkipped;
            dialog.OptionToggleContainer.Visibility = Visibility.Visible;

            dialog.PrimaryButton.Content = "GitHub Release を開く";
            dialog.SecondaryButton.Content = "後で";
            dialog.ConfigureKind(ModernDialogKind.Update, isDangerousPrimary: false);
            dialog.ShowDialog();

            return new UpdateDialogResult(
                OpenRelease: dialog._isConfirmed,
                SkipVersion: dialog.OptionToggleCheckBox.IsChecked == true);
        }
    }
}
