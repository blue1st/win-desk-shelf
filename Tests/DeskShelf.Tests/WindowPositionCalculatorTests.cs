using Xunit;

namespace DeskShelf.Tests
{
    public class WindowPositionCalculatorTests
    {
        [Fact]
        public void TrayFlyout_BottomTaskbar_PositionsAboveWorkAreaBottomAndClampsRight()
        {
            var anchor = new TrayAnchorInfo(
                CursorX: 1850,
                CursorY: 1055,
                WorkArea: new RectDouble(0, 0, 1920, 1032),
                MonitorBounds: new RectDouble(0, 0, 1920, 1080));

            var result = WindowPositionCalculator.CalculateTrayFlyoutPosition(anchor, panelWidth: 372, panelHeight: 540, margin: 10);

            Assert.True(result.OpensUpward);
            Assert.Equal(1920 - 372 - 10, result.Left, 3);
            Assert.Equal(1032 - 540 - 10, result.Top, 3);
        }

        [Fact]
        public void TrayFlyout_TopTaskbar_PositionsBelowWorkAreaTop()
        {
            var anchor = new TrayAnchorInfo(
                CursorX: 1400,
                CursorY: 20,
                WorkArea: new RectDouble(0, 48, 1920, 1032),
                MonitorBounds: new RectDouble(0, 0, 1920, 1080));

            var result = WindowPositionCalculator.CalculateTrayFlyoutPosition(anchor, panelWidth: 360, panelHeight: 500, margin: 10);

            Assert.False(result.OpensUpward);
            Assert.Equal(1400 - 180, result.Left, 3);
            Assert.Equal(48 + 10, result.Top, 3);
        }

        [Fact]
        public void TrayFlyout_LeftTaskbar_PositionsRightOfTaskbar()
        {
            var anchor = new TrayAnchorInfo(
                CursorX: 30,
                CursorY: 900,
                WorkArea: new RectDouble(64, 0, 1856, 1080),
                MonitorBounds: new RectDouble(0, 0, 1920, 1080));

            var result = WindowPositionCalculator.CalculateTrayFlyoutPosition(anchor, panelWidth: 360, panelHeight: 500, margin: 10);

            Assert.False(result.OpensUpward);
            Assert.Equal(64 + 10, result.Left, 3);
            Assert.Equal(1080 - 500 - 10, result.Top, 3);
        }

        [Fact]
        public void TrayFlyout_RightTaskbar_PositionsLeftOfTaskbar()
        {
            var anchor = new TrayAnchorInfo(
                CursorX: 1890,
                CursorY: 500,
                WorkArea: new RectDouble(0, 0, 1856, 1080),
                MonitorBounds: new RectDouble(0, 0, 1920, 1080));

            var result = WindowPositionCalculator.CalculateTrayFlyoutPosition(anchor, panelWidth: 360, panelHeight: 500, margin: 10);

            Assert.False(result.OpensUpward);
            Assert.Equal(1856 - 360 - 10, result.Left, 3);
            Assert.Equal(500 - 250, result.Top, 3);
        }

        [Fact]
        public void Popover_FlipsAboveAnchorWhenInsufficientSpaceBelow()
        {
            var anchorRect = new RectDouble(1200, 880, 26, 26);
            var workArea = new RectDouble(0, 0, 1920, 1032);

            var result = WindowPositionCalculator.CalculatePopoverPosition(
                anchorRect,
                workArea,
                panelWidth: 312,
                panelHeight: 380,
                gap: 6,
                margin: 8);

            Assert.True(result.OpensUpward);
            Assert.Equal(anchorRect.Right - 312, result.Left, 3);
            Assert.Equal(anchorRect.Y - 380 - 6, result.Top, 3);
        }

        [Fact]
        public void Popover_OpensBelowAnchorAndClampsWithinLeftEdge()
        {
            var anchorRect = new RectDouble(40, 100, 26, 26);
            var workArea = new RectDouble(0, 0, 1920, 1032);

            var result = WindowPositionCalculator.CalculatePopoverPosition(
                anchorRect,
                workArea,
                panelWidth: 312,
                panelHeight: 380,
                gap: 6,
                margin: 8);

            Assert.False(result.OpensUpward);
            Assert.Equal(8, result.Left, 3);
            Assert.Equal(anchorRect.Bottom + 6, result.Top, 3);
        }
    }
}
