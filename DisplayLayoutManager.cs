using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace DeskShelf
{
    /// <summary>
    /// 接続中の単一ディスプレイのスナップショット（WPF 論理座標系・上原点）。
    /// </summary>
    public sealed class DisplayDescriptor : IEquatable<DisplayDescriptor>
    {
        /// <summary>再接続をまたいで安定したディスプレイ識別キー。</summary>
        public string Key { get; }
        /// <summary>ユーザー向け表示名（例: "DELL U2723QE", "内蔵ディスプレイ"）。</summary>
        public string Name { get; }
        /// <summary>ディスプレイ全体の論理座標フレーム。</summary>
        public RectDouble Frame { get; }
        /// <summary>タスクバーを除いた作業領域の論理座標フレーム。</summary>
        public RectDouble VisibleFrame { get; }
        /// <summary>内蔵ディスプレイかどうか。</summary>
        public bool IsBuiltin { get; }
        /// <summary>プライマリディスプレイかどうか。</summary>
        public bool IsPrimary { get; }

        public DisplayDescriptor(
            string key,
            string name,
            RectDouble frame,
            RectDouble visibleFrame,
            bool isBuiltin,
            bool isPrimary)
        {
            Key = key;
            Name = name;
            Frame = frame.Clone();
            VisibleFrame = visibleFrame.Clone();
            IsBuiltin = isBuiltin;
            IsPrimary = isPrimary;
        }

        public bool Equals(DisplayDescriptor? other)
        {
            if (other == null) return false;
            return Key == other.Key
                && Name == other.Name
                && Frame.ApproximatelyEquals(other.Frame, 0.01)
                && VisibleFrame.ApproximatelyEquals(other.VisibleFrame, 0.01)
                && IsBuiltin == other.IsBuiltin
                && IsPrimary == other.IsPrimary;
        }

        public override bool Equals(object? obj) => Equals(obj as DisplayDescriptor);

        public override int GetHashCode() => HashCode.Combine(Key, Name, IsBuiltin, IsPrimary);
    }

    /// <summary>
    /// 現在接続されているディスプレイ群の構成スナップショット。
    /// </summary>
    public sealed class DisplayConfiguration
    {
        /// <summary>接続ディスプレイの組み合わせを一意に表す正規化シグネチャ。</summary>
        public string Key { get; }

        /// <summary>決定的な順序にソートされたディスプレイ一覧。</summary>
        public IReadOnlyList<DisplayDescriptor> Displays { get; }

        public DisplayDescriptor? PrimaryDisplay =>
            Displays.FirstOrDefault(d => d.IsPrimary) ?? Displays.FirstOrDefault();

        public string Summary
        {
            get
            {
                if (Displays.Count == 0)
                {
                    return "ディスプレイ未検出";
                }
                var names = string.Join(" + ", Displays.Select(d => d.Name));
                return $"{Displays.Count}画面（{names}）";
            }
        }

        public DisplayConfiguration(IEnumerable<DisplayDescriptor> displays)
        {
            var sorted = displays
                .OrderByDescending(d => d.IsPrimary)
                .ThenBy(d => d.Key, StringComparer.Ordinal)
                .ThenBy(d => d.Frame.X)
                .ThenBy(d => d.Frame.Y)
                .ToList();

            Displays = sorted;
            Key = string.Join("|", sorted.Select(d => d.Key).OrderBy(k => k, StringComparer.Ordinal));
        }

        public DisplayDescriptor? DisplayForKey(string key) =>
            Displays.FirstOrDefault(d => string.Equals(d.Key, key, StringComparison.Ordinal));

        /// <summary>
        /// 指定矩形と最も交差面積が大きいディスプレイ、または交差がない場合は最寄りディスプレイを返します。
        /// </summary>
        public DisplayDescriptor? BestDisplayFor(RectDouble rect)
        {
            if (Displays.Count == 0) return null;

            DisplayDescriptor? bestIntersecting = null;
            double bestArea = 0;

            foreach (var display in Displays)
            {
                var intersection = rect.Intersect(display.Frame);
                if (!intersection.IsEmpty)
                {
                    double area = intersection.Width * intersection.Height;
                    if (bestIntersecting == null || area > bestArea)
                    {
                        bestIntersecting = display;
                        bestArea = area;
                    }
                }
            }

            if (bestIntersecting != null)
            {
                return bestIntersecting;
            }

            double cx = rect.MidX;
            double cy = rect.MidY;
            DisplayDescriptor? nearest = null;
            double nearestDist = double.MaxValue;

            foreach (var display in Displays)
            {
                double dist = SquaredDistance(cx, cy, display.Frame);
                if (nearest == null || dist < nearestDist)
                {
                    nearest = display;
                    nearestDist = dist;
                }
            }

            return nearest;
        }

        /// <summary>
        /// シェルフのヘッダーバーと本体の十分な領域が接続中のディスプレイ内に見えているか判定します。
        /// </summary>
        public bool IsRectSignificantlyVisible(RectDouble rect, double headerHeight = DisplayLayoutResolver.CollapsedBarHeight)
        {
            if (Displays.Count == 0 || rect.Width <= 0 || rect.Height <= 0)
            {
                return false;
            }

            double clampedHeaderHeight = Math.Min(headerHeight, rect.Height);
            // Windows 座標系（上原点）ではヘッダーは rect.Y .. rect.Y + headerHeight
            var headerRect = new RectDouble(rect.X, rect.Y, rect.Width, clampedHeaderHeight);

            double bestHeaderCoverageWidth = 0;
            double totalVisibleArea = 0;

            foreach (var display in Displays)
            {
                var vis = display.VisibleFrame;
                var bodyIntersection = rect.Intersect(vis);
                if (!bodyIntersection.IsEmpty)
                {
                    totalVisibleArea += bodyIntersection.Width * bodyIntersection.Height;
                }

                var headerIntersection = headerRect.Intersect(vis);
                if (!headerIntersection.IsEmpty &&
                    headerIntersection.Height >= Math.Min(20.0, headerRect.Height * 0.6))
                {
                    bestHeaderCoverageWidth = Math.Max(bestHeaderCoverageWidth, headerIntersection.Width);
                }
            }

            double requiredHeaderWidth = Math.Min(110.0, rect.Width * 0.55);
            double totalArea = rect.Width * rect.Height;
            return bestHeaderCoverageWidth >= requiredHeaderWidth && (totalVisibleArea / totalArea) >= 0.45;
        }

        private static double SquaredDistance(double px, double py, RectDouble rect)
        {
            double clampedX = Math.Clamp(px, rect.X, rect.Right);
            double clampedY = Math.Clamp(py, rect.Y, rect.Bottom);
            double dx = px - clampedX;
            double dy = py - clampedY;
            return dx * dx + dy * dy;
        }
    }

    /// <summary>
    /// ライブの Windows ディスプレイ構成を DisplayConfiguration に変換します。
    /// </summary>
    public static class DisplayEnvironment
    {
        public static DisplayConfiguration GetCurrentConfiguration()
        {
            var rawMonitors = Win32Helper.GetConnectedDisplays();
            if (rawMonitors.Count == 0)
            {
                return new DisplayConfiguration(Array.Empty<DisplayDescriptor>());
            }

            var grouped = rawMonitors
                .GroupBy(m => m.BaseKey, StringComparer.Ordinal)
                .ToList();

            var descriptors = new List<DisplayDescriptor>(rawMonitors.Count);
            foreach (var group in grouped)
            {
                var items = group.ToList();
                if (items.Count == 1)
                {
                    var only = items[0];
                    descriptors.Add(new DisplayDescriptor(
                        key: only.BaseKey,
                        name: only.Name,
                        frame: only.Frame,
                        visibleFrame: only.VisibleFrame,
                        isBuiltin: only.IsBuiltin,
                        isPrimary: only.IsPrimary));
                }
                else
                {
                    var ordered = items
                        .OrderBy(i => i.Frame.X)
                        .ThenBy(i => i.Frame.Y)
                        .ThenBy(i => i.DeviceName, StringComparer.OrdinalIgnoreCase)
                        .ToList();

                    for (int i = 0; i < ordered.Count; i++)
                    {
                        var item = ordered[i];
                        descriptors.Add(new DisplayDescriptor(
                            key: $"{item.BaseKey}#{i + 1}",
                            name: $"{item.Name} ({i + 1})",
                            frame: item.Frame,
                            visibleFrame: item.VisibleFrame,
                            isBuiltin: item.IsBuiltin,
                            isPrimary: item.IsPrimary));
                    }
                }
            }

            return new DisplayConfiguration(descriptors);
        }

        public static string MakeBaseKey(
            bool isBuiltin,
            ushort edidVendorId,
            ushort edidProductId,
            string? hardwareId,
            string name,
            string deviceName)
        {
            if (isBuiltin)
            {
                if (edidVendorId != 0 || edidProductId != 0)
                {
                    return $"builtin-{edidVendorId}-{edidProductId}";
                }
                return "builtin-internal";
            }

            if (edidVendorId != 0 || edidProductId != 0)
            {
                var safeName = SanitizeKeyComponent(name);
                return string.IsNullOrEmpty(safeName)
                    ? $"ext-{edidVendorId}-{edidProductId}"
                    : $"ext-{edidVendorId}-{edidProductId}-{safeName}";
            }

            if (!string.IsNullOrWhiteSpace(hardwareId))
            {
                var safeHw = SanitizeKeyComponent(hardwareId);
                if (!string.IsNullOrEmpty(safeHw))
                {
                    return $"ext-{safeHw}";
                }
            }

            var safeDisplayName = SanitizeKeyComponent(name);
            if (!string.IsNullOrEmpty(safeDisplayName))
            {
                return $"virtual-{safeDisplayName}";
            }

            var safeDev = SanitizeKeyComponent(deviceName);
            return string.IsNullOrEmpty(safeDev) ? "display-unknown" : $"display-{safeDev}";
        }

        internal static string SanitizeKeyComponent(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return string.Empty;

            var sb = new StringBuilder(raw.Length);
            foreach (char c in raw)
            {
                if (char.IsLetterOrDigit(c) || c == '-' || c == '_')
                {
                    sb.Append(c);
                }
                else if (c == ' ' || c == '\\' || c == '/')
                {
                    sb.Append('_');
                }
            }
            return sb.ToString().Trim('_');
        }
    }

    public readonly record struct ResolvedShelfLayout(
        Guid ShelfId,
        RectDouble Frame,
        double ExpandedHeight,
        bool WasAutoParked,
        bool MatchedSavedPlacement);

    /// <summary>
    /// マルチディスプレイ構成をまたいでシェルフ配置を解決する純粋ロジックエンジン。
    /// </summary>
    public static class DisplayLayoutResolver
    {
        public const double CollapsedBarHeight = 42.0;
        public const double MinWidth = 220.0;
        public const double MinExpandedHeight = 140.0;
        public const double ParkMargin = 20.0;
        public const double CascadeStep = 28.0;

        /// <summary>
        /// 指定ディスプレイ構成内でのディスプレイ相対配置スナップショットを作成します。
        /// </summary>
        public static ShelfDisplayPlacement? MakePlacement(
            RectDouble frame,
            double expandedHeight,
            DisplayConfiguration config)
        {
            var display = config.BestDisplayFor(frame);
            if (display == null) return null;

            var vis = display.VisibleFrame;
            return new ShelfDisplayPlacement
            {
                Frame = frame.Clone(),
                ExpandedHeight = Math.Max(MinExpandedHeight, expandedHeight),
                DisplayKey = display.Key,
                RelativeX = frame.X - vis.X,
                RelativeTopOffset = frame.Y - vis.Y,
                DisplayVisibleWidth = vis.Width,
                DisplayVisibleHeight = vis.Height
            };
        }

        /// <summary>
        /// 保存済み配置から、指定ディスプレイ上の具体的な論理座標矩形を再構築します。
        /// 折りたたみ状態が異なっていても上端位置と展開時高さを維持します。
        /// </summary>
        public static (RectDouble Frame, double ExpandedHeight) MaterializeFrame(
            ShelfDisplayPlacement placement,
            bool isCollapsed,
            DisplayDescriptor display)
        {
            var vis = display.VisibleFrame;
            double restoredExpandedHeight = Math.Max(MinExpandedHeight, placement.ExpandedHeight);

            double targetWidth = Math.Min(
                Math.Max(MinWidth, placement.Frame.Width),
                Math.Max(MinWidth, vis.Width));

            double desiredHeight = isCollapsed ? CollapsedBarHeight : restoredExpandedHeight;
            double targetHeight = Math.Min(desiredHeight, Math.Max(CollapsedBarHeight, vis.Height));

            double rawX = vis.X + placement.RelativeX;
            double rawTop = vis.Y + placement.RelativeTopOffset;

            double maxX = Math.Max(vis.X, vis.Right - targetWidth);
            double clampedX = Math.Clamp(rawX, vis.X, maxX);

            double maxTop = Math.Max(vis.Y, vis.Bottom - targetHeight);
            double clampedY = Math.Clamp(rawTop, vis.Y, maxTop);

            return (new RectDouble(clampedX, clampedY, targetWidth, targetHeight), restoredExpandedHeight);
        }

        /// <summary>
        /// 2パスで全シェルフをターゲットディスプレイ構成へ適合させます。
        /// Pass 1: 完全一致・部分一致の保存済み配置、または既に画面内に表示されているシェルフを確定。
        /// Pass 2: 切断されたディスプレイにあったシェルフをプライマリ画面内へ重なりを避けて一時退避。
        /// </summary>
        public static List<ResolvedShelfLayout> Reconcile(
            IReadOnlyList<ShelfModel> shelves,
            DisplayConfiguration config)
        {
            if (config.Displays.Count == 0)
            {
                return shelves
                    .Select(s => new ResolvedShelfLayout(
                        s.Id,
                        s.Frame.Clone(),
                        s.ExpandedHeight,
                        WasAutoParked: false,
                        MatchedSavedPlacement: false))
                    .ToList();
            }

            var activeDisplayKeys = new HashSet<string>(config.Displays.Select(d => d.Key), StringComparer.Ordinal);
            var resolvedById = new Dictionary<Guid, ResolvedShelfLayout>(shelves.Count);
            var needsParking = new List<ShelfModel>();
            var occupiedFrames = new List<RectDouble>(shelves.Count);

            // Pass 1: 完全一致、部分一致、または現在可視なシェルフ
            foreach (var shelf in shelves)
            {
                if (shelf.DisplayLayouts.TryGetValue(config.Key, out var exactPlacement))
                {
                    var targetDisplay = config.DisplayForKey(exactPlacement.DisplayKey);
                    if (targetDisplay != null)
                    {
                        var (frame, expH) = MaterializeFrame(exactPlacement, shelf.IsCollapsed, targetDisplay);
                        resolvedById[shelf.Id] = new ResolvedShelfLayout(
                            shelf.Id, frame, expH, WasAutoParked: false, MatchedSavedPlacement: true);
                        occupiedFrames.Add(frame);
                        continue;
                    }

                    var fallbackDisplay = config.BestDisplayFor(exactPlacement.Frame);
                    if (fallbackDisplay != null)
                    {
                        var clamped = ClampFrame(
                            exactPlacement.Frame,
                            shelf.IsCollapsed,
                            exactPlacement.ExpandedHeight,
                            fallbackDisplay.VisibleFrame);
                        resolvedById[shelf.Id] = new ResolvedShelfLayout(
                            shelf.Id,
                            clamped,
                            Math.Max(MinExpandedHeight, exactPlacement.ExpandedHeight),
                            WasAutoParked: false,
                            MatchedSavedPlacement: true);
                        occupiedFrames.Add(clamped);
                        continue;
                    }
                }

                var partialMatch = BestPartialSavedPlacement(shelf, config, activeDisplayKeys);
                if (partialMatch != null)
                {
                    var (frame, expH) = MaterializeFrame(partialMatch.Value.Placement, shelf.IsCollapsed, partialMatch.Value.Display);
                    resolvedById[shelf.Id] = new ResolvedShelfLayout(
                        shelf.Id, frame, expH, WasAutoParked: false, MatchedSavedPlacement: true);
                    occupiedFrames.Add(frame);
                    continue;
                }

                var currentRect = shelf.Frame;
                if (config.IsRectSignificantlyVisible(currentRect))
                {
                    var display = config.BestDisplayFor(currentRect);
                    if (display != null)
                    {
                        var clamped = ClampFrame(currentRect, shelf.IsCollapsed, shelf.ExpandedHeight, display.VisibleFrame);
                        resolvedById[shelf.Id] = new ResolvedShelfLayout(
                            shelf.Id, clamped, shelf.ExpandedHeight, WasAutoParked: false, MatchedSavedPlacement: false);
                        occupiedFrames.Add(clamped);
                        continue;
                    }
                }

                needsParking.Add(shelf);
            }

            // Pass 2: 切断ディスプレイにあったシェルフをアクティブ画面へ自動一時退避
            var parkTarget = config.PrimaryDisplay ?? config.Displays.FirstOrDefault();
            if (parkTarget != null)
            {
                foreach (var shelf in needsParking)
                {
                    var parkedFrame = ComputeParkedFrame(shelf, parkTarget, occupiedFrames);
                    resolvedById[shelf.Id] = new ResolvedShelfLayout(
                        shelf.Id, parkedFrame, shelf.ExpandedHeight, WasAutoParked: true, MatchedSavedPlacement: false);
                    occupiedFrames.Add(parkedFrame);
                }
            }

            var orderedResults = new List<ResolvedShelfLayout>(shelves.Count);
            foreach (var shelf in shelves)
            {
                if (resolvedById.TryGetValue(shelf.Id, out var resolved))
                {
                    orderedResults.Add(resolved);
                }
            }
            return orderedResults;
        }

        /// <summary>
        /// 「メイン画面に移動」用のクリーンな配置矩形を計算します。
        /// </summary>
        public static RectDouble FrameOnDisplay(
            ShelfModel shelf,
            DisplayDescriptor display,
            IReadOnlyList<RectDouble> occupiedFrames)
        {
            var vis = display.VisibleFrame;
            var (width, height) = FittedSize(shelf.Frame, shelf.IsCollapsed, shelf.ExpandedHeight, vis);
            double x = vis.MidX - width / 2.0;
            double y = vis.MidY - height / 2.0;
            var baseRect = ClampOrigin(new RectDouble(x, y, width, height), vis);
            return AvoidOverlap(baseRect, vis, occupiedFrames);
        }

        private static (ShelfDisplayPlacement Placement, DisplayDescriptor Display)? BestPartialSavedPlacement(
            ShelfModel shelf,
            DisplayConfiguration config,
            HashSet<string> activeDisplayKeys)
        {
            ShelfDisplayPlacement? bestPlacement = null;
            DisplayDescriptor? bestDisplay = null;
            int bestOverlapCount = -1;
            bool bestIsExternal = false;
            int bestConfigDisplayCount = -1;

            foreach (var kvp in shelf.DisplayLayouts)
            {
                var savedConfigKey = kvp.Key;
                var placement = kvp.Value;

                if (!activeDisplayKeys.Contains(placement.DisplayKey))
                {
                    continue;
                }

                var display = config.DisplayForKey(placement.DisplayKey);
                if (display == null) continue;

                var savedKeys = savedConfigKey.Split('|', StringSplitOptions.RemoveEmptyEntries);
                int overlapCount = savedKeys.Count(k => activeDisplayKeys.Contains(k));
                bool isExternal = !display.IsBuiltin;
                int configDisplayCount = savedKeys.Length;

                bool isBetter;
                if (bestPlacement == null)
                {
                    isBetter = true;
                }
                else if (overlapCount != bestOverlapCount)
                {
                    isBetter = overlapCount > bestOverlapCount;
                }
                else if (isExternal != bestIsExternal)
                {
                    isBetter = isExternal;
                }
                else if (configDisplayCount != bestConfigDisplayCount)
                {
                    isBetter = configDisplayCount > bestConfigDisplayCount;
                }
                else
                {
                    isBetter = false;
                }

                if (isBetter)
                {
                    bestPlacement = placement;
                    bestDisplay = display;
                    bestOverlapCount = overlapCount;
                    bestIsExternal = isExternal;
                    bestConfigDisplayCount = configDisplayCount;
                }
            }

            if (bestPlacement != null && bestDisplay != null)
            {
                return (bestPlacement, bestDisplay);
            }
            return null;
        }

        private static RectDouble ComputeParkedFrame(
            ShelfModel shelf,
            DisplayDescriptor targetDisplay,
            IReadOnlyList<RectDouble> occupiedFrames)
        {
            var vis = targetDisplay.VisibleFrame;
            var insetVis = (vis.Width > ParkMargin * 2 + MinWidth && vis.Height > ParkMargin * 2 + CollapsedBarHeight)
                ? vis.Inset(ParkMargin, ParkMargin)
                : vis;

            var currentRect = shelf.Frame;
            var (width, height) = FittedSize(currentRect, shelf.IsCollapsed, shelf.ExpandedHeight, vis);

            // 右側サブ画面にあったシェルフは右寄り、左側なら左寄りへ自然に退避
            double x = Math.Clamp(currentRect.X, insetVis.X, Math.Max(insetVis.X, insetVis.Right - width));
            double y = Math.Clamp(currentRect.Y, insetVis.Y, Math.Max(insetVis.Y, insetVis.Bottom - height));

            var baseRect = ClampOrigin(new RectDouble(x, y, width, height), vis);
            return AvoidOverlap(baseRect, vis, occupiedFrames);
        }

        private static RectDouble AvoidOverlap(
            RectDouble baseRect,
            RectDouble vis,
            IReadOnlyList<RectDouble> occupiedFrames)
        {
            bool HasCloseHeaderOverlap(RectDouble rect)
            {
                foreach (var existing in occupiedFrames)
                {
                    if (Math.Abs(existing.X - rect.X) < 22.0 && Math.Abs(existing.Y - rect.Y) < 22.0)
                    {
                        return true;
                    }
                }
                return false;
            }

            if (!HasCloseHeaderOverlap(baseRect))
            {
                return baseRect;
            }

            const int maxAttempts = 24;
            for (int step = 1; step <= maxAttempts; step++)
            {
                double offset = step * CascadeStep;
                (double X, double Y)[] candidates =
                {
                    (baseRect.X - offset, baseRect.Y + offset),
                    (baseRect.X + offset, baseRect.Y + offset),
                    (baseRect.X - offset, baseRect.Y - offset),
                    (baseRect.X + offset, baseRect.Y - offset),
                    (baseRect.X, baseRect.Y + offset),
                    (baseRect.X - offset, baseRect.Y)
                };

                foreach (var (cx, cy) in candidates)
                {
                    var candidate = ClampOrigin(new RectDouble(cx, cy, baseRect.Width, baseRect.Height), vis);
                    if (!HasCloseHeaderOverlap(candidate))
                    {
                        return candidate;
                    }
                }
            }

            return baseRect;
        }

        private static (double Width, double Height) FittedSize(
            RectDouble currentFrame,
            bool isCollapsed,
            double expandedHeight,
            RectDouble vis)
        {
            double width = Math.Min(Math.Max(MinWidth, currentFrame.Width), Math.Max(MinWidth, vis.Width));
            double desiredHeight = isCollapsed
                ? CollapsedBarHeight
                : Math.Max(MinExpandedHeight, currentFrame.Height > CollapsedBarHeight ? currentFrame.Height : expandedHeight);
            double height = Math.Min(desiredHeight, Math.Max(CollapsedBarHeight, vis.Height));
            return (width, height);
        }

        private static RectDouble ClampFrame(
            RectDouble rect,
            bool isCollapsed,
            double expandedHeight,
            RectDouble vis)
        {
            var (width, height) = FittedSize(rect, isCollapsed, expandedHeight, vis);
            // Windows 座標系（上原点）では上端 rect.Y をそのまま維持して高さを反映
            var candidate = new RectDouble(rect.X, rect.Y, width, height);
            return ClampOrigin(candidate, vis);
        }

        private static RectDouble ClampOrigin(RectDouble rect, RectDouble vis)
        {
            double maxX = Math.Max(vis.X, vis.Right - rect.Width);
            double maxY = Math.Max(vis.Y, vis.Bottom - rect.Height);
            double x = Math.Clamp(rect.X, vis.X, maxX);
            double y = Math.Clamp(rect.Y, vis.Y, maxY);
            return new RectDouble(x, y, rect.Width, rect.Height);
        }
    }
}
