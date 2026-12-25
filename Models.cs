using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json.Serialization;
using System.Windows.Media;
using MediaColor = System.Windows.Media.Color;

namespace DeskShelf
{
    public class ShelfItem
    {
        public Guid Id { get; set; } = Guid.NewGuid();
        public string Path { get; set; } = string.Empty;
        public string? CustomLabel { get; set; }

        /// <summary>
        /// デスクトップ直下から退避フォルダ（%USERPROFILE%\.DeskShelfVault）へ退避された項目の元のパス。
        /// </summary>
        public string? OriginalDesktopPath { get; set; }

        [JsonIgnore]
        public bool IsEvacuatedDesktopItem => !string.IsNullOrWhiteSpace(OriginalDesktopPath);

        [JsonIgnore]
        public string DisplayName
        {
            get
            {
                if (!string.IsNullOrWhiteSpace(CustomLabel))
                {
                    return CustomLabel;
                }

                if (string.IsNullOrEmpty(Path)) return "(不明)";

                try
                {
                    if (File.Exists(Path))
                    {
                        var name = System.IO.Path.GetFileNameWithoutExtension(Path);
                        return string.IsNullOrEmpty(name) ? System.IO.Path.GetFileName(Path) : name;
                    }
                    if (Directory.Exists(Path))
                    {
                        var dirInfo = new DirectoryInfo(Path);
                        return dirInfo.Name;
                    }
                }
                catch
                {
                    // fallback
                }

                var trimmed = Path.TrimEnd(System.IO.Path.DirectorySeparatorChar, System.IO.Path.AltDirectorySeparatorChar);
                var fallbackName = System.IO.Path.GetFileName(trimmed);
                return string.IsNullOrEmpty(fallbackName) ? Path : fallbackName;
            }
        }

        [JsonIgnore]
        public bool Exists => DesktopVaultManager.Instance.ItemExistsOnDisk(Path);

        [JsonIgnore]
        public bool IsMissing => !Exists;

        [JsonIgnore]
        public double IconOpacity => Exists ? 1.0 : 0.45;

        [JsonIgnore]
        public string ToolTipText => IsEvacuatedDesktopItem
            ? $"{DisplayName}\nデスクトップから退避中（外すとデスクトップに戻ります）\n{Path}"
            : Path;

        [JsonIgnore]
        public ImageSource? CachedIcon { get; set; }
    }

    public enum ShelfThemeColor
    {
        Charcoal,
        Midnight,
        Ocean,
        Forest,
        Wine,
        Frost
    }

    public static class ThemeColorExtensions
    {
        public static string GetLabel(this ShelfThemeColor color) => color switch
        {
            ShelfThemeColor.Charcoal => "ダークグレー",
            ShelfThemeColor.Midnight => "ミッドナイト",
            ShelfThemeColor.Ocean => "オーシャンブルー",
            ShelfThemeColor.Forest => "フォレストグリーン",
            ShelfThemeColor.Wine => "ワインレッド",
            ShelfThemeColor.Frost => "フロストホワイト",
            _ => "ダークグレー"
        };

        public static MediaColor GetColor(this ShelfThemeColor color) => color switch
        {
            ShelfThemeColor.Charcoal => MediaColor.FromRgb(28, 30, 36),
            ShelfThemeColor.Midnight => MediaColor.FromRgb(20, 28, 56),
            ShelfThemeColor.Ocean => MediaColor.FromRgb(18, 56, 82),
            ShelfThemeColor.Forest => MediaColor.FromRgb(23, 59, 41),
            ShelfThemeColor.Wine => MediaColor.FromRgb(66, 23, 38),
            ShelfThemeColor.Frost => MediaColor.FromRgb(235, 240, 248),
            _ => MediaColor.FromRgb(28, 30, 36)
        };

        public static bool IsLight(this ShelfThemeColor color) => color == ShelfThemeColor.Frost;
    }

    public class RectDouble
    {
        public double X { get; set; }
        public double Y { get; set; }
        public double Width { get; set; }
        public double Height { get; set; }

        [JsonIgnore]
        public double Right => X + Width;

        [JsonIgnore]
        public double Bottom => Y + Height;

        [JsonIgnore]
        public double MidX => X + Width / 2.0;

        [JsonIgnore]
        public double MidY => Y + Height / 2.0;

        [JsonIgnore]
        public bool IsEmpty => Width <= 0 || Height <= 0;

        public RectDouble() { }

        public RectDouble(double x, double y, double width, double height)
        {
            X = x;
            Y = y;
            Width = width;
            Height = height;
        }

        public RectDouble Clone() => new RectDouble(X, Y, Width, Height);

        public bool ApproximatelyEquals(RectDouble? other, double tolerance = 0.5)
        {
            if (other == null) return false;
            return Math.Abs(X - other.X) < tolerance
                && Math.Abs(Y - other.Y) < tolerance
                && Math.Abs(Width - other.Width) < tolerance
                && Math.Abs(Height - other.Height) < tolerance;
        }

        public RectDouble Intersect(RectDouble other)
        {
            double left = Math.Max(X, other.X);
            double top = Math.Max(Y, other.Y);
            double right = Math.Min(Right, other.Right);
            double bottom = Math.Min(Bottom, other.Bottom);

            if (right <= left || bottom <= top)
            {
                return new RectDouble(0, 0, 0, 0);
            }

            return new RectDouble(left, top, right - left, bottom - top);
        }

        public bool Contains(RectDouble other, double tolerance = 0.5)
        {
            return other.X >= X - tolerance
                && other.Y >= Y - tolerance
                && other.Right <= Right + tolerance
                && other.Bottom <= Bottom + tolerance;
        }

        public bool ContainsPoint(double px, double py)
        {
            return px >= X && px <= Right && py >= Y && py <= Bottom;
        }

        public RectDouble Inset(double dx, double dy)
        {
            return new RectDouble(X + dx, Y + dy, Math.Max(0, Width - dx * 2), Math.Max(0, Height - dy * 2));
        }
    }

    public class ShelfDisplayPlacement
    {
        /// <summary>
        /// 保存時点の仮想スクリーン論理座標 (WPF DIPs)。
        /// </summary>
        public RectDouble Frame { get; set; } = new RectDouble();

        /// <summary>
        /// 保存時点の展開時高さ（折りたたみ状態が変わっても上端と展開高さを復元するために保持）。
        /// </summary>
        public double ExpandedHeight { get; set; } = 260;

        /// <summary>
        /// このシェルフが属していたディスプレイの安定識別キー。
        /// </summary>
        public string DisplayKey { get; set; } = string.Empty;

        /// <summary>
        /// ディスプレイの作業領域左端 (VisibleFrame.X) からの水平オフセット。
        /// </summary>
        public double RelativeX { get; set; }

        /// <summary>
        /// ディスプレイの作業領域上端 (VisibleFrame.Y) からシェルフ上端 (Frame.Y) までの下方向オフセット。
        /// </summary>
        public double RelativeTopOffset { get; set; }

        /// <summary>
        /// 保存時点のディスプレイ作業領域サイズ。
        /// </summary>
        public double DisplayVisibleWidth { get; set; }
        public double DisplayVisibleHeight { get; set; }

        public ShelfDisplayPlacement Clone() => new ShelfDisplayPlacement
        {
            Frame = Frame.Clone(),
            ExpandedHeight = ExpandedHeight,
            DisplayKey = DisplayKey,
            RelativeX = RelativeX,
            RelativeTopOffset = RelativeTopOffset,
            DisplayVisibleWidth = DisplayVisibleWidth,
            DisplayVisibleHeight = DisplayVisibleHeight
        };
    }

    public class ShelfModel
    {
        public Guid Id { get; set; } = Guid.NewGuid();
        public string Title { get; set; } = "新規シェルフ";
        public RectDouble Frame { get; set; } = new RectDouble(100, 100, 320, 260);
        public bool IsLocked { get; set; } = false;
        public bool IsCollapsed { get; set; } = false;
        public double ExpandedHeight { get; set; } = 260;
        public double Opacity { get; set; } = 0.72;
        public ShelfThemeColor ThemeColor { get; set; } = ShelfThemeColor.Charcoal;
        public double IconSize { get; set; } = 48;
        public List<ShelfItem> Items { get; set; } = new List<ShelfItem>();

        /// <summary>
        /// ディスプレイ構成シグネチャごとの保存済み配置。
        /// </summary>
        public Dictionary<string, ShelfDisplayPlacement> DisplayLayouts { get; set; } = new Dictionary<string, ShelfDisplayPlacement>();

        /// <summary>
        /// 最後に明示的に配置を保存したディスプレイ構成シグネチャ。
        /// </summary>
        public string? LastDisplayConfigKey { get; set; }

        public void EnsureInitialized()
        {
            if (Id == Guid.Empty) Id = Guid.NewGuid();
            Title ??= "シェルフ";
            Frame ??= new RectDouble(100, 100, 320, 260);
            Items ??= new List<ShelfItem>();
            DisplayLayouts ??= new Dictionary<string, ShelfDisplayPlacement>();
            if (ExpandedHeight < 120) ExpandedHeight = Math.Max(140, Frame.Height);
            if (Opacity < 0.15 || Opacity > 0.95) Opacity = Math.Clamp(Opacity, 0.15, 0.95);
            if (IconSize < 32 || IconSize > 72) IconSize = Math.Clamp(IconSize, 32, 72);
        }
    }
}
