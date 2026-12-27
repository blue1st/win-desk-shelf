using System;

namespace DeskShelf
{
    public sealed record PopupPlacementResult(double Left, double Top, bool OpensUpward);

    /// <summary>
    /// タスクトレイフライアウトおよびシェルフポップオーバーの表示位置を計算する純粋ロジック。
    /// </summary>
    public static class WindowPositionCalculator
    {
        /// <summary>
        /// タスクトレイアイコン付近にフライアウトパネルを表示するための最適座標を計算します。
        /// タスクバー位置（下・上・左・右）をモニター全体枠と作業領域の差分から推定します。
        /// </summary>
        public static PopupPlacementResult CalculateTrayFlyoutPosition(
            TrayAnchorInfo anchor,
            double panelWidth,
            double panelHeight,
            double margin = 10.0)
        {
            var work = anchor.WorkArea;
            var monitor = anchor.MonitorBounds;

            double width = Math.Max(1.0, panelWidth);
            double height = Math.Max(1.0, panelHeight);

            double bottomGap = monitor.Bottom - work.Bottom;
            double topGap = work.Y - monitor.Y;
            double leftGap = work.X - monitor.X;
            double rightGap = monitor.Right - work.Right;

            // デフォルトはタスクバー下配置（Windows 標準）
            double rawLeft;
            double rawTop;
            bool opensUpward;

            if (bottomGap >= topGap && bottomGap >= leftGap && bottomGap >= rightGap)
            {
                // タスクバーが下（またはギャップなし）
                rawLeft = anchor.CursorX - width / 2.0;
                rawTop = work.Bottom - height - margin;
                opensUpward = true;
            }
            else if (topGap >= bottomGap && topGap >= leftGap && topGap >= rightGap)
            {
                // タスクバーが上
                rawLeft = anchor.CursorX - width / 2.0;
                rawTop = work.Y + margin;
                opensUpward = false;
            }
            else if (leftGap >= rightGap)
            {
                // タスクバーが左
                rawLeft = work.X + margin;
                rawTop = anchor.CursorY - height / 2.0;
                opensUpward = false;
            }
            else
            {
                // タスクバーが右
                rawLeft = work.Right - width - margin;
                rawTop = anchor.CursorY - height / 2.0;
                opensUpward = false;
            }

            double minLeft = work.X + margin;
            double maxLeft = Math.Max(minLeft, work.Right - width - margin);
            double minTop = work.Y + margin;
            double maxTop = Math.Max(minTop, work.Bottom - height - margin);

            double clampedLeft = Math.Clamp(rawLeft, minLeft, maxLeft);
            double clampedTop = Math.Clamp(rawTop, minTop, maxTop);

            return new PopupPlacementResult(clampedLeft, clampedTop, opensUpward);
        }

        /// <summary>
        /// アンカー要素（設定ボタンなど）の直下に右端揃えでポップオーバーを配置する座標を計算します。
        /// 下方に十分な空間がない場合は自動的に上側へ反転します。
        /// </summary>
        public static PopupPlacementResult CalculatePopoverPosition(
            RectDouble anchorRect,
            RectDouble workArea,
            double panelWidth,
            double panelHeight,
            double gap = 6.0,
            double margin = 8.0)
        {
            double width = Math.Max(1.0, panelWidth);
            double height = Math.Max(1.0, panelHeight);

            double rawLeft = anchorRect.Right - width;
            double belowTop = anchorRect.Bottom + gap;
            double aboveTop = anchorRect.Y - height - gap;

            bool fitsBelow = (belowTop + height) <= (workArea.Bottom - margin);
            bool fitsAbove = aboveTop >= (workArea.Y + margin);

            double rawTop;
            bool opensUpward;
            if (fitsBelow || !fitsAbove)
            {
                rawTop = belowTop;
                opensUpward = false;
            }
            else
            {
                rawTop = aboveTop;
                opensUpward = true;
            }

            double minLeft = workArea.X + margin;
            double maxLeft = Math.Max(minLeft, workArea.Right - width - margin);
            double minTop = workArea.Y + margin;
            double maxTop = Math.Max(minTop, workArea.Bottom - height - margin);

            return new PopupPlacementResult(
                Math.Clamp(rawLeft, minLeft, maxLeft),
                Math.Clamp(rawTop, minTop, maxTop),
                opensUpward);
        }
    }
}
