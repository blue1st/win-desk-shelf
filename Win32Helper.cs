using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using WpfMessageBox = System.Windows.MessageBox;

namespace DeskShelf
{
    public sealed record RawDisplayInfo(
        string BaseKey,
        string Name,
        RectDouble Frame,
        RectDouble VisibleFrame,
        bool IsBuiltin,
        bool IsPrimary,
        string DeviceName);

    public static class Win32Helper
    {
        #region Window Styles & Positioning

        public const int GWL_EXSTYLE = -20;
        public const int WS_EX_TOOLWINDOW = 0x00000080;
        public const int WS_EX_NOACTIVATE = 0x08000000;

        public const int WM_WINDOWPOSCHANGING = 0x0046;

        public static readonly IntPtr HWND_BOTTOM = new IntPtr(1);
        public static readonly IntPtr HWND_TOPMOST = new IntPtr(-1);
        public static readonly IntPtr HWND_NOTOPMOST = new IntPtr(-2);

        public const uint SWP_NOSIZE = 0x0001;
        public const uint SWP_NOMOVE = 0x0002;
        public const uint SWP_NOZORDER = 0x0004;
        public const uint SWP_NOACTIVATE = 0x0010;
        public const uint SWP_SHOWWINDOW = 0x0040;

        [StructLayout(LayoutKind.Sequential)]
        private struct WINDOWPOS
        {
            public IntPtr hwnd;
            public IntPtr hwndInsertAfter;
            public int x;
            public int y;
            public int cx;
            public int cy;
            public uint flags;
        }

        [DllImport("user32.dll", SetLastError = true)]
        public static extern int GetWindowLong(IntPtr hWnd, int nIndex);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);

        [DllImport("user32.dll")]
        private static extern uint GetDpiForSystem();

        /// <summary>
        /// ウィンドウをデスクトップ直上（最背面）に配置し、Alt+Tab に表示されないように設定します。
        /// </summary>
        public static void PinToDesktopBottom(Window window)
        {
            var hwnd = new WindowInteropHelper(window).Handle;
            if (hwnd == IntPtr.Zero) return;

            int exStyle = GetWindowLong(hwnd, GWL_EXSTYLE);
            SetWindowLong(hwnd, GWL_EXSTYLE, exStyle | WS_EX_TOOLWINDOW);

            SetWindowPos(hwnd, HWND_BOTTOM, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
        }

        /// <summary>
        /// ウィンドウをクリックしても通常ウィンドウの背面に留まり続けるよう WndProc フックを登録します。
        /// </summary>
        public static HwndSourceHook? AttachDesktopZOrderHook(Window window)
        {
            var hwnd = new WindowInteropHelper(window).Handle;
            if (hwnd == IntPtr.Zero) return null;

            var source = HwndSource.FromHwnd(hwnd);
            if (source == null) return null;

            HwndSourceHook hook = DesktopZOrderWndProc;
            source.AddHook(hook);
            return hook;
        }

        public static void DetachDesktopZOrderHook(Window window, HwndSourceHook? hook)
        {
            if (hook == null) return;
            var hwnd = new WindowInteropHelper(window).Handle;
            if (hwnd == IntPtr.Zero) return;
            HwndSource.FromHwnd(hwnd)?.RemoveHook(hook);
        }

        private static IntPtr DesktopZOrderWndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == WM_WINDOWPOSCHANGING && lParam != IntPtr.Zero)
            {
                var wp = Marshal.PtrToStructure<WINDOWPOS>(lParam);
                if ((wp.flags & SWP_NOZORDER) == 0)
                {
                    wp.hwndInsertAfter = HWND_BOTTOM;
                    Marshal.StructureToPtr(wp, lParam, false);
                }
            }
            return IntPtr.Zero;
        }

        /// <summary>
        /// システム DPI スケール（96 DPI = 1.0）を取得します。
        /// </summary>
        public static double GetSystemDpiScale()
        {
            try
            {
                uint dpi = GetDpiForSystem();
                if (dpi >= 96)
                {
                    return dpi / 96.0;
                }
            }
            catch
            {
                // 古い OS 向けフォールバック
            }
            return 1.0;
        }

        #endregion

        #region Display Enumeration & Hardware Identification

        private const uint QDC_ONLY_ACTIVE_PATHS = 0x00000002;
        private const int ERROR_SUCCESS = 0;
        private const int ERROR_INSUFFICIENT_BUFFER = 122;

        private const uint DISPLAYCONFIG_DEVICE_INFO_GET_SOURCE_NAME = 1;
        private const uint DISPLAYCONFIG_DEVICE_INFO_GET_TARGET_NAME = 2;

        private const uint DISPLAYCONFIG_OUTPUT_TECHNOLOGY_LVDS = 6;
        private const uint DISPLAYCONFIG_OUTPUT_TECHNOLOGY_DISPLAYPORT_EMBEDDED = 11;
        private const uint DISPLAYCONFIG_OUTPUT_TECHNOLOGY_UDI_EMBEDDED = 13;
        private const uint DISPLAYCONFIG_OUTPUT_TECHNOLOGY_INTERNAL = 0x80000000;

        [StructLayout(LayoutKind.Sequential)]
        private struct LUID
        {
            public uint LowPart;
            public int HighPart;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct DISPLAYCONFIG_RATIONAL
        {
            public uint Numerator;
            public uint Denominator;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct DISPLAYCONFIG_PATH_SOURCE_INFO
        {
            public LUID adapterId;
            public uint id;
            public uint modeInfoIdx;
            public uint statusFlags;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct DISPLAYCONFIG_PATH_TARGET_INFO
        {
            public LUID adapterId;
            public uint id;
            public uint modeInfoIdx;
            public uint outputTechnology;
            public uint rotation;
            public uint scaling;
            public DISPLAYCONFIG_RATIONAL refreshRate;
            public uint scanLineOrdering;
            public int targetAvailable;
            public uint statusFlags;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct DISPLAYCONFIG_PATH_INFO
        {
            public DISPLAYCONFIG_PATH_SOURCE_INFO sourceInfo;
            public DISPLAYCONFIG_PATH_TARGET_INFO targetInfo;
            public uint flags;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct DISPLAYCONFIG_MODE_INFO
        {
            public uint infoType;
            public uint id;
            public LUID adapterId;
            // 48-byte union payload (blittable for zero-overhead array marshaling)
            private uint _p0, _p1, _p2, _p3, _p4, _p5, _p6, _p7, _p8, _p9, _p10, _p11;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct DISPLAYCONFIG_DEVICE_INFO_HEADER
        {
            public uint type;
            public uint size;
            public LUID adapterId;
            public uint id;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct DISPLAYCONFIG_SOURCE_DEVICE_NAME
        {
            public DISPLAYCONFIG_DEVICE_INFO_HEADER header;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
            public string viewGdiDeviceName;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct DISPLAYCONFIG_TARGET_DEVICE_NAME
        {
            public DISPLAYCONFIG_DEVICE_INFO_HEADER header;
            public uint flags;
            public uint outputTechnology;
            public ushort edidManufactureId;
            public ushort edidProductCodeId;
            public uint connectorInstance;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)]
            public string monitorFriendlyDeviceName;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
            public string monitorDevicePath;
        }

        [DllImport("user32.dll")]
        private static extern int GetDisplayConfigBufferSizes(
            uint flags,
            out uint numPathArrayElements,
            out uint numModeInfoArrayElements);

        [DllImport("user32.dll")]
        private static extern int QueryDisplayConfig(
            uint flags,
            ref uint numPathArrayElements,
            [Out] DISPLAYCONFIG_PATH_INFO[] pathArray,
            ref uint numModeInfoArrayElements,
            [Out] DISPLAYCONFIG_MODE_INFO[] modeInfoArray,
            IntPtr currentTopologyId);

        [DllImport("user32.dll")]
        private static extern int DisplayConfigGetDeviceInfo(ref DISPLAYCONFIG_SOURCE_DEVICE_NAME requestPacket);

        [DllImport("user32.dll")]
        private static extern int DisplayConfigGetDeviceInfo(ref DISPLAYCONFIG_TARGET_DEVICE_NAME requestPacket);

        private sealed record DisplayTargetMetadata(
            string FriendlyName,
            ushort EdidVendorId,
            ushort EdidProductId,
            string? DevicePath,
            bool IsBuiltin);

        /// <summary>
        /// 接続中のディスプレイ一覧を WPF 論理座標とハードウェア識別子付きで取得します。
        /// </summary>
        public static List<RawDisplayInfo> GetConnectedDisplays()
        {
            var screens = System.Windows.Forms.Screen.AllScreens;
            if (screens == null || screens.Length == 0)
            {
                return new List<RawDisplayInfo>();
            }

            double dpiScale = GetSystemDpiScale();
            if (dpiScale <= 0) dpiScale = 1.0;

            var metadataByDevice = QueryDisplayTargetMetadata();
            var result = new List<RawDisplayInfo>(screens.Length);

            foreach (var screen in screens)
            {
                var bounds = screen.Bounds;
                var work = screen.WorkingArea;

                var frame = new RectDouble(
                    bounds.X / dpiScale,
                    bounds.Y / dpiScale,
                    bounds.Width / dpiScale,
                    bounds.Height / dpiScale);
                var visibleFrame = new RectDouble(
                    work.X / dpiScale,
                    work.Y / dpiScale,
                    work.Width / dpiScale,
                    work.Height / dpiScale);

                metadataByDevice.TryGetValue(screen.DeviceName, out var meta);

                bool isBuiltin = meta?.IsBuiltin ?? false;
                ushort vendor = meta?.EdidVendorId ?? 0;
                ushort product = meta?.EdidProductId ?? 0;
                string rawName = meta?.FriendlyName?.Trim() ?? string.Empty;
                string name = !string.IsNullOrEmpty(rawName)
                    ? rawName
                    : (isBuiltin ? "内蔵ディスプレイ" : (screen.Primary ? "メインディスプレイ" : "外部ディスプレイ"));

                string baseKey = DisplayEnvironment.MakeBaseKey(
                    isBuiltin: isBuiltin,
                    edidVendorId: vendor,
                    edidProductId: product,
                    hardwareId: meta?.DevicePath,
                    name: name,
                    deviceName: screen.DeviceName);

                result.Add(new RawDisplayInfo(
                    BaseKey: baseKey,
                    Name: name,
                    Frame: frame,
                    VisibleFrame: visibleFrame,
                    IsBuiltin: isBuiltin,
                    IsPrimary: screen.Primary,
                    DeviceName: screen.DeviceName));
            }

            return result;
        }

        private static Dictionary<string, DisplayTargetMetadata> QueryDisplayTargetMetadata()
        {
            var map = new Dictionary<string, DisplayTargetMetadata>(StringComparer.OrdinalIgnoreCase);

            try
            {
                int err = GetDisplayConfigBufferSizes(QDC_ONLY_ACTIVE_PATHS, out uint pathCount, out uint modeCount);
                if (err != ERROR_SUCCESS || pathCount == 0)
                {
                    return map;
                }

                var paths = new DISPLAYCONFIG_PATH_INFO[pathCount];
                var modes = new DISPLAYCONFIG_MODE_INFO[modeCount];

                err = QueryDisplayConfig(QDC_ONLY_ACTIVE_PATHS, ref pathCount, paths, ref modeCount, modes, IntPtr.Zero);
                if (err == ERROR_INSUFFICIENT_BUFFER)
                {
                    paths = new DISPLAYCONFIG_PATH_INFO[pathCount];
                    modes = new DISPLAYCONFIG_MODE_INFO[modeCount];
                    err = QueryDisplayConfig(QDC_ONLY_ACTIVE_PATHS, ref pathCount, paths, ref modeCount, modes, IntPtr.Zero);
                }

                if (err != ERROR_SUCCESS)
                {
                    return map;
                }

                for (int i = 0; i < pathCount; i++)
                {
                    var path = paths[i];

                    var sourceName = new DISPLAYCONFIG_SOURCE_DEVICE_NAME
                    {
                        header = new DISPLAYCONFIG_DEVICE_INFO_HEADER
                        {
                            type = DISPLAYCONFIG_DEVICE_INFO_GET_SOURCE_NAME,
                            size = (uint)Marshal.SizeOf<DISPLAYCONFIG_SOURCE_DEVICE_NAME>(),
                            adapterId = path.sourceInfo.adapterId,
                            id = path.sourceInfo.id
                        }
                    };

                    if (DisplayConfigGetDeviceInfo(ref sourceName) != ERROR_SUCCESS ||
                        string.IsNullOrWhiteSpace(sourceName.viewGdiDeviceName))
                    {
                        continue;
                    }

                    var targetName = new DISPLAYCONFIG_TARGET_DEVICE_NAME
                    {
                        header = new DISPLAYCONFIG_DEVICE_INFO_HEADER
                        {
                            type = DISPLAYCONFIG_DEVICE_INFO_GET_TARGET_NAME,
                            size = (uint)Marshal.SizeOf<DISPLAYCONFIG_TARGET_DEVICE_NAME>(),
                            adapterId = path.targetInfo.adapterId,
                            id = path.targetInfo.id
                        }
                    };

                    if (DisplayConfigGetDeviceInfo(ref targetName) != ERROR_SUCCESS)
                    {
                        continue;
                    }

                    uint tech = targetName.outputTechnology;
                    bool isBuiltin = tech == DISPLAYCONFIG_OUTPUT_TECHNOLOGY_INTERNAL
                        || tech == DISPLAYCONFIG_OUTPUT_TECHNOLOGY_DISPLAYPORT_EMBEDDED
                        || tech == DISPLAYCONFIG_OUTPUT_TECHNOLOGY_UDI_EMBEDDED
                        || tech == DISPLAYCONFIG_OUTPUT_TECHNOLOGY_LVDS;

                    string friendly = targetName.monitorFriendlyDeviceName?.Trim() ?? string.Empty;
                    string? devicePath = string.IsNullOrWhiteSpace(targetName.monitorDevicePath)
                        ? null
                        : targetName.monitorDevicePath.Trim();

                    if (!map.ContainsKey(sourceName.viewGdiDeviceName))
                    {
                        map[sourceName.viewGdiDeviceName] = new DisplayTargetMetadata(
                            FriendlyName: friendly,
                            EdidVendorId: targetName.edidManufactureId,
                            EdidProductId: targetName.edidProductCodeId,
                            DevicePath: devicePath,
                            IsBuiltin: isBuiltin);
                    }
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"QueryDisplayConfig failed: {ex.Message}");
            }

            return map;
        }

        #endregion

        #region Shell Icon Extraction

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
        public struct SHFILEINFO
        {
            public IntPtr hIcon;
            public int iIcon;
            public uint dwAttributes;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
            public string szDisplayName;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)]
            public string szTypeName;
        }

        public const uint SHGFI_ICON = 0x000000100;
        public const uint SHGFI_LARGEICON = 0x000000000;
        public const uint SHGFI_USEFILEATTRIBUTES = 0x000000010;
        public const uint FILE_ATTRIBUTE_NORMAL = 0x00000080;

        [DllImport("shell32.dll", CharSet = CharSet.Auto)]
        public static extern IntPtr SHGetFileInfo(string pszPath, uint dwFileAttributes, ref SHFILEINFO psfi, uint cbFileInfo, uint uFlags);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool DestroyIcon(IntPtr hIcon);

        /// <summary>
        /// 指定したパスから Windows シェルアイコン（大アイコン）を取得して WPF ImageSource に変換します。
        /// </summary>
        public static ImageSource? GetIconForPath(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return null;

            try
            {
                var shinfo = new SHFILEINFO();
                bool exists = File.Exists(path) || Directory.Exists(path) || Path.Exists(path);
                uint flags = SHGFI_ICON | SHGFI_LARGEICON | (exists ? 0u : SHGFI_USEFILEATTRIBUTES);
                uint attrs = exists ? 0u : FILE_ATTRIBUTE_NORMAL;

                IntPtr result = SHGetFileInfo(path, attrs, ref shinfo, (uint)Marshal.SizeOf(shinfo), flags);
                if (result != IntPtr.Zero && shinfo.hIcon != IntPtr.Zero)
                {
                    try
                    {
                        var imageSource = Imaging.CreateBitmapSourceFromHIcon(
                            shinfo.hIcon,
                            Int32Rect.Empty,
                            BitmapSizeOptions.FromEmptyOptions());
                        imageSource.Freeze();
                        return imageSource;
                    }
                    finally
                    {
                        DestroyIcon(shinfo.hIcon);
                    }
                }
            }
            catch
            {
                // エラー時はフォールバック
            }

            return null;
        }

        #endregion

        #region Acrylic / BlurBehind

        [DllImport("user32.dll")]
        internal static extern int SetWindowCompositionAttribute(IntPtr hwnd, ref WindowCompositionAttributeData data);

        [StructLayout(LayoutKind.Sequential)]
        internal struct WindowCompositionAttributeData
        {
            public WindowCompositionAttribute Attribute;
            public IntPtr Data;
            public int SizeOfData;
        }

        internal enum WindowCompositionAttribute
        {
            WCA_ACCENT_POLICY = 19
        }

        internal enum AccentState
        {
            ACCENT_DISABLED = 0,
            ACCENT_ENABLE_GRADIENT = 1,
            ACCENT_ENABLE_TRANSPARENTGRADIENT = 2,
            ACCENT_ENABLE_BLURBEHIND = 3,
            ACCENT_ENABLE_ACRYLICBLURBEHIND = 4,
            ACCENT_INVALID_STATE = 5
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct AccentPolicy
        {
            public AccentState AccentState;
            public int AccentFlags;
            public int GradientColor;
            public int AnimationId;
        }

        /// <summary>
        /// ウィンドウにすりガラス / アクリル効果を適用します。
        /// </summary>
        public static void EnableAcrylicBlur(IntPtr hwnd, System.Windows.Media.Color tintColor, double opacity)
        {
            try
            {
                var accent = new AccentPolicy
                {
                    AccentState = AccentState.ACCENT_ENABLE_ACRYLICBLURBEHIND
                };

                byte a = (byte)Math.Clamp(opacity * 255, 0, 255);
                // AABBGGRR 形式
                accent.GradientColor = (a << 24) | (tintColor.B << 16) | (tintColor.G << 8) | tintColor.R;

                int accentSize = Marshal.SizeOf(accent);
                IntPtr accentPtr = Marshal.AllocHGlobal(accentSize);
                try
                {
                    Marshal.StructureToPtr(accent, accentPtr, false);

                    var data = new WindowCompositionAttributeData
                    {
                        Attribute = WindowCompositionAttribute.WCA_ACCENT_POLICY,
                        Data = accentPtr,
                        SizeOfData = accentSize
                    };

                    SetWindowCompositionAttribute(hwnd, ref data);
                }
                finally
                {
                    Marshal.FreeHGlobal(accentPtr);
                }
            }
            catch
            {
                // サポート外環境では無視
            }
        }

        #endregion

        #region Launch / Explorer / URL / Startup

        public static void OpenPath(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return;
            try
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = path,
                    UseShellExecute = true
                });
            }
            catch (Exception ex)
            {
                WpfMessageBox.Show($"開けませんでした:\n{ex.Message}", "DeskShelf エラー", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        public static void OpenUrl(string url)
        {
            if (string.IsNullOrWhiteSpace(url)) return;
            try
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = url,
                    UseShellExecute = true
                });
            }
            catch (Exception ex)
            {
                WpfMessageBox.Show($"URL を開けませんでした:\n{ex.Message}", "DeskShelf エラー", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        public static void ShowInExplorer(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return;
            try
            {
                if (File.Exists(path))
                {
                    Process.Start("explorer.exe", $"/select,\"{path}\"");
                }
                else if (Directory.Exists(path))
                {
                    Process.Start("explorer.exe", $"\"{path}\"");
                }
                else
                {
                    var parent = Path.GetDirectoryName(path);
                    if (!string.IsNullOrEmpty(parent) && Directory.Exists(parent))
                    {
                        Process.Start("explorer.exe", $"\"{parent}\"");
                    }
                }
            }
            catch (Exception ex)
            {
                WpfMessageBox.Show($"エクスプローラーを開けませんでした:\n{ex.Message}", "DeskShelf エラー", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private const string RunRegistryKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string AppName = "DeskShelf";

        public static bool IsStartupEnabled()
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(RunRegistryKey, false);
                return key?.GetValue(AppName) != null;
            }
            catch
            {
                return false;
            }
        }

        public static void SetStartupEnabled(bool enable)
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(RunRegistryKey, true);
                if (key == null) return;

                if (enable)
                {
                    var exePath = Environment.ProcessPath ?? Process.GetCurrentProcess().MainModule?.FileName;
                    if (!string.IsNullOrEmpty(exePath))
                    {
                        key.SetValue(AppName, $"\"{exePath}\"");
                    }
                }
                else
                {
                    key.DeleteValue(AppName, false);
                }
            }
            catch
            {
                // レジストリ書き込みエラーは無視
            }
        }

        #endregion
    }
}
