using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;
using Xunit;

namespace DeskShelf.Tests
{
    public class DisplayLayoutResolverTests
    {
        private readonly DisplayDescriptor _builtinDisplay = new(
            key: "builtin-1552-41054",
            name: "内蔵ディスプレイ",
            frame: new RectDouble(0, 0, 1512, 982),
            visibleFrame: new RectDouble(0, 0, 1512, 934),
            isBuiltin: true,
            isPrimary: true);

        private readonly DisplayDescriptor _subDisplayRight = new(
            key: "ext-4268-41234-DELL_U2723QE",
            name: "DELL U2723QE",
            frame: new RectDouble(1512, 0, 2560, 1440),
            visibleFrame: new RectDouble(1512, 0, 2560, 1400),
            isBuiltin: false,
            isPrimary: false);

        private readonly DisplayDescriptor _subDisplayLeft = new(
            key: "ext-4268-41234-DELL_U2723QE",
            name: "DELL U2723QE",
            frame: new RectDouble(-2560, 0, 2560, 1440),
            visibleFrame: new RectDouble(-2560, 0, 2560, 1400),
            isBuiltin: false,
            isPrimary: false);

        private readonly DisplayDescriptor _thirdDisplay = new(
            key: "virtual-Portable",
            name: "Portable",
            frame: new RectDouble(4072, 0, 1194, 834),
            visibleFrame: new RectDouble(4072, 0, 1194, 794),
            isBuiltin: false,
            isPrimary: false);

        private DisplayConfiguration SingleConfig => new(new[] { _builtinDisplay });
        private DisplayConfiguration DualRightConfig => new(new[] { _builtinDisplay, _subDisplayRight });
        private DisplayConfiguration DualLeftConfig => new(new[] { _builtinDisplay, _subDisplayLeft });
        private DisplayConfiguration TripleConfig => new(new[] { _builtinDisplay, _subDisplayRight, _thirdDisplay });

        [Fact]
        public void UnplugAndReplugSubDisplayRestoresExactPosition()
        {
            var builtinShelfFrame = new RectDouble(1100, 120, 340, 270);
            var subShelfFrame = new RectDouble(3600, 180, 360, 320);

            var builtinShelf = new ShelfModel
            {
                Title = "Main Shelf",
                Frame = builtinShelfFrame.Clone(),
                ExpandedHeight = 270
            };
            builtinShelf.DisplayLayouts[DualRightConfig.Key] =
                DisplayLayoutResolver.MakePlacement(builtinShelfFrame, 270, DualRightConfig)!;

            var subShelf = new ShelfModel
            {
                Title = "Sub Shelf",
                Frame = subShelfFrame.Clone(),
                ExpandedHeight = 320
            };
            subShelf.DisplayLayouts[DualRightConfig.Key] =
                DisplayLayoutResolver.MakePlacement(subShelfFrame, 320, DualRightConfig)!;

            // 1. サブ画面切断 -> 1画面構成
            var detached = DisplayLayoutResolver.Reconcile(new[] { builtinShelf, subShelf }, SingleConfig);
            Assert.Equal(2, detached.Count);

            Assert.False(detached[0].WasAutoParked);
            AssertRectEqual(builtinShelfFrame, detached[0].Frame);

            Assert.True(detached[1].WasAutoParked);
            Assert.True(_builtinDisplay.VisibleFrame.Contains(detached[1].Frame));

            builtinShelf.Frame = detached[0].Frame.Clone();
            subShelf.Frame = detached[1].Frame.Clone();

            // 2. サブ画面再接続 -> 2画面構成へ完全復元
            var restored = DisplayLayoutResolver.Reconcile(new[] { builtinShelf, subShelf }, DualRightConfig);
            Assert.Equal(2, restored.Count);

            Assert.False(restored[0].WasAutoParked);
            Assert.True(restored[0].MatchedSavedPlacement);
            AssertRectEqual(builtinShelfFrame, restored[0].Frame);

            Assert.False(restored[1].WasAutoParked);
            Assert.True(restored[1].MatchedSavedPlacement);
            AssertRectEqual(subShelfFrame, restored[1].Frame);
        }

        [Fact]
        public void CustomSingleDisplayPositionIsRememberedSeparatelyFromDualConfig()
        {
            var dualFrame = new RectDouble(2000, 200, 340, 280);
            var customSingleFrame = new RectDouble(40, 120, 300, 240);

            var shelf = new ShelfModel
            {
                Title = "Work",
                Frame = dualFrame.Clone(),
                ExpandedHeight = 280
            };
            shelf.DisplayLayouts[DualRightConfig.Key] =
                DisplayLayoutResolver.MakePlacement(dualFrame, 280, DualRightConfig)!;

            // 1画面時にユーザーが別位置へ移動
            shelf.Frame = customSingleFrame.Clone();
            shelf.ExpandedHeight = 240;
            shelf.DisplayLayouts[SingleConfig.Key] =
                DisplayLayoutResolver.MakePlacement(customSingleFrame, 240, SingleConfig)!;

            // 2画面に戻すと dualFrame が復元される
            var restoredDual = DisplayLayoutResolver.Reconcile(new[] { shelf }, DualRightConfig);
            AssertRectEqual(dualFrame, restoredDual[0].Frame);
            Assert.Equal(280, restoredDual[0].ExpandedHeight, 1);

            shelf.Frame = restoredDual[0].Frame.Clone();
            shelf.ExpandedHeight = restoredDual[0].ExpandedHeight;

            // 再び1画面にすると auto-park ではなく customSingleFrame が復元される
            var restoredSingle = DisplayLayoutResolver.Reconcile(new[] { shelf }, SingleConfig);
            Assert.False(restoredSingle[0].WasAutoParked);
            Assert.True(restoredSingle[0].MatchedSavedPlacement);
            AssertRectEqual(customSingleFrame, restoredSingle[0].Frame);
            Assert.Equal(240, restoredSingle[0].ExpandedHeight, 1);
        }

        [Fact]
        public void SubDisplayMovedFromRightToLeftRestoresRelativePositionOnSubDisplay()
        {
            var originalFrame = new RectDouble(1512 + 200, 100, 320, 260);
            var shelf = new ShelfModel
            {
                Title = "Side",
                Frame = originalFrame.Clone(),
                ExpandedHeight = 260
            };
            shelf.DisplayLayouts[DualRightConfig.Key] =
                DisplayLayoutResolver.MakePlacement(originalFrame, 260, DualRightConfig)!;

            Assert.Equal(DualRightConfig.Key, DualLeftConfig.Key);
            var restored = DisplayLayoutResolver.Reconcile(new[] { shelf }, DualLeftConfig);
            Assert.False(restored[0].WasAutoParked);

            var expectedOnLeft = new RectDouble(-2560 + 200, 100, 320, 260);
            AssertRectEqual(expectedOnLeft, restored[0].Frame);
        }

        [Fact]
        public void CollapsedShelfPreservesTopEdgeAndExpandedHeightOnRestore()
        {
            var expandedFrame = new RectDouble(2200, 180, 340, 300);
            var shelf = new ShelfModel
            {
                Title = "Docs",
                Frame = expandedFrame.Clone(),
                IsCollapsed = false,
                ExpandedHeight = 300
            };
            shelf.DisplayLayouts[DualRightConfig.Key] =
                DisplayLayoutResolver.MakePlacement(expandedFrame, 300, DualRightConfig)!;

            // サブ画面切断中に折りたたみ
            shelf.IsCollapsed = true;
            shelf.Frame = new RectDouble(100, 200, 340, DisplayLayoutResolver.CollapsedBarHeight);

            // サブ画面再接続 -> 上端 Y=180 を維持し、高さは折りたたみ状態、展開高さは300を保持
            var restored = DisplayLayoutResolver.Reconcile(new[] { shelf }, DualRightConfig);
            Assert.Equal(2200, restored[0].Frame.X, 1);
            Assert.Equal(180, restored[0].Frame.Y, 1);
            Assert.Equal(DisplayLayoutResolver.CollapsedBarHeight, restored[0].Frame.Height, 1);
            Assert.Equal(300, restored[0].ExpandedHeight, 1);
        }

        [Fact]
        public void MultipleSubDisplayShelvesAvoidStackingWhenAutoParked()
        {
            var subFrame1 = new RectDouble(3500, 120, 320, 240);
            var subFrame2 = new RectDouble(3500, 120, 320, 240);
            var mainFrame = new RectDouble(1172, 120, 320, 240);

            var mainShelf = new ShelfModel { Title = "Main", Frame = mainFrame.Clone(), ExpandedHeight = 240 };
            mainShelf.DisplayLayouts[DualRightConfig.Key] =
                DisplayLayoutResolver.MakePlacement(mainFrame, 240, DualRightConfig)!;

            var sub1 = new ShelfModel { Title = "Sub 1", Frame = subFrame1.Clone(), ExpandedHeight = 240 };
            sub1.DisplayLayouts[DualRightConfig.Key] =
                DisplayLayoutResolver.MakePlacement(subFrame1, 240, DualRightConfig)!;

            var sub2 = new ShelfModel { Title = "Sub 2", Frame = subFrame2.Clone(), ExpandedHeight = 240 };
            sub2.DisplayLayouts[DualRightConfig.Key] =
                DisplayLayoutResolver.MakePlacement(subFrame2, 240, DualRightConfig)!;

            // サブ画面シェルフを先に並べても 2-pass 処理でメイン画面シェルフと重ならないことを検証
            var results = DisplayLayoutResolver.Reconcile(new[] { sub1, sub2, mainShelf }, SingleConfig);

            var parked1 = results[0].Frame;
            var parked2 = results[1].Frame;
            var resolvedMain = results[2].Frame;

            Assert.True(_builtinDisplay.VisibleFrame.Contains(parked1));
            Assert.True(_builtinDisplay.VisibleFrame.Contains(parked2));
            AssertRectEqual(mainFrame, resolvedMain);

            Assert.False(Math.Abs(parked1.X - resolvedMain.X) < 20 && Math.Abs(parked1.Y - resolvedMain.Y) < 20);
            Assert.False(Math.Abs(parked2.X - parked1.X) < 20 && Math.Abs(parked2.Y - parked1.Y) < 20);
        }

        [Fact]
        public void AddingThirdDisplayUsesPartialMatchToRestoreSubDisplayShelf()
        {
            var subFrame = new RectDouble(2400, 160, 340, 280);
            var singleFrame = new RectDouble(100, 200, 340, 280);

            var shelf = new ShelfModel
            {
                Title = "Sub Shelf",
                Frame = singleFrame.Clone(),
                ExpandedHeight = 280
            };
            shelf.DisplayLayouts[DualRightConfig.Key] =
                DisplayLayoutResolver.MakePlacement(subFrame, 280, DualRightConfig)!;
            shelf.DisplayLayouts[SingleConfig.Key] =
                DisplayLayoutResolver.MakePlacement(singleFrame, 280, SingleConfig)!;

            var resolved = DisplayLayoutResolver.Reconcile(new[] { shelf }, TripleConfig);
            Assert.False(resolved[0].WasAutoParked);
            Assert.True(resolved[0].MatchedSavedPlacement);
            AssertRectEqual(subFrame, resolved[0].Frame);
        }

        [Fact]
        public void OversizedShelfClampsOnSmallScreenAndRestoresFullSizeOnSubDisplay()
        {
            var tallSubFrame = new RectDouble(2000, 80, 400, 1100);
            var shelf = new ShelfModel
            {
                Title = "Tall",
                Frame = tallSubFrame.Clone(),
                ExpandedHeight = 1100
            };
            shelf.DisplayLayouts[DualRightConfig.Key] =
                DisplayLayoutResolver.MakePlacement(tallSubFrame, 1100, DualRightConfig)!;

            var parked = DisplayLayoutResolver.Reconcile(new[] { shelf }, SingleConfig);
            Assert.True(parked[0].WasAutoParked);
            Assert.True(parked[0].Frame.Height <= _builtinDisplay.VisibleFrame.Height + 0.5);
            Assert.Equal(1100, parked[0].ExpandedHeight, 1);

            shelf.Frame = parked[0].Frame.Clone();
            shelf.ExpandedHeight = parked[0].ExpandedHeight;

            var restored = DisplayLayoutResolver.Reconcile(new[] { shelf }, DualRightConfig);
            AssertRectEqual(tallSubFrame, restored[0].Frame);
        }

        [Fact]
        public void LegacyShelfJsonDecodesCleanlyWithNumericAndStringEnums()
        {
            const string legacyJson = """
            [
              {
                "Id": "11111111-1111-1111-1111-111111111111",
                "Title": "既存シェルフ",
                "Frame": { "X": 1000, "Y": 100, "Width": 340, "Height": 270 },
                "IsLocked": true,
                "IsCollapsed": false,
                "ExpandedHeight": 270,
                "Opacity": 0.72,
                "ThemeColor": 1,
                "IconSize": 48,
                "Items": []
              }
            ]
            """;

            var options = new JsonSerializerOptions
            {
                PropertyNameCaseInsensitive = true,
                Converters = { new JsonStringEnumConverter() }
            };

            var decoded = JsonSerializer.Deserialize<List<ShelfModel>>(legacyJson, options);
            Assert.NotNull(decoded);
            Assert.Single(decoded!);
            decoded![0].EnsureInitialized();
            Assert.Equal("既存シェルフ", decoded[0].Title);
            Assert.True(decoded[0].IsLocked);
            Assert.Equal(ShelfThemeColor.Midnight, decoded[0].ThemeColor);
            Assert.Empty(decoded[0].DisplayLayouts);
            Assert.Null(decoded[0].LastDisplayConfigKey);
        }

        private static void AssertRectEqual(RectDouble expected, RectDouble actual)
        {
            Assert.Equal(expected.X, actual.X, 1);
            Assert.Equal(expected.Y, actual.Y, 1);
            Assert.Equal(expected.Width, actual.Width, 1);
            Assert.Equal(expected.Height, actual.Height, 1);
        }
    }
}
