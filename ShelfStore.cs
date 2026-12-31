using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Win32;
using WpfApplication = System.Windows.Application;

namespace DeskShelf
{
    public sealed class ShelfStore : IDisposable
    {
        private static ShelfStore? _instance;
        public static ShelfStore Instance => _instance ??= new ShelfStore();
        internal static bool HasInstance => _instance != null;

        private static readonly JsonSerializerOptions JsonOptions = new()
        {
            WriteIndented = true,
            PropertyNameCaseInsensitive = true,
            Converters = { new JsonStringEnumConverter() }
        };

        public List<ShelfModel> Shelves { get; private set; } = new List<ShelfModel>();
        public bool AllShelvesHidden { get; private set; }
        public DisplayConfiguration CurrentDisplayConfig { get; private set; }
        public HashSet<Guid> AutoParkedShelfIds { get; private set; } = new HashSet<Guid>();
        public bool IsDisplayTransitionInProgress { get; private set; }

        public bool AutoRestoreDisplayLayouts
        {
            get => AppSettings.Instance.Data.AutoRestoreDisplayLayouts;
            set
            {
                if (AppSettings.Instance.Data.AutoRestoreDisplayLayouts == value) return;
                AppSettings.Instance.Update(d => d.AutoRestoreDisplayLayouts = value);
                NotifyStateChanged();
            }
        }

        public bool SkipCommonDesktopEvacuateConfirm
        {
            get => AppSettings.Instance.Data.SkipCommonDesktopEvacuateConfirm;
            set
            {
                if (AppSettings.Instance.Data.SkipCommonDesktopEvacuateConfirm == value) return;
                AppSettings.Instance.Update(d => d.SkipCommonDesktopEvacuateConfirm = value);
                NotifyStateChanged();
            }
        }

        public int CommonDesktopItemCount => _vault.GetCommonDesktopItems().Count;

        public IReadOnlyList<string> GetCommonDesktopItems() => _vault.GetCommonDesktopItems();

        public int EvacuatedDesktopItemCount => Shelves
            .SelectMany(s => s.Items)
            .Where(i => i.IsEvacuatedDesktopItem)
            .Select(i => i.Path)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Count();

        public bool HasSavedLayoutForCurrentDisplays =>
            !string.IsNullOrEmpty(CurrentDisplayConfig.Key) &&
            Shelves.Any(s => s.DisplayLayouts.ContainsKey(CurrentDisplayConfig.Key));

        public event Action? StateChanged;

        private readonly Dictionary<Guid, ShelfWindow> _activeWindows = new();
        private readonly DesktopVaultManager _vault = DesktopVaultManager.Instance;
        private DispatcherTimer? _displayReconcileTimer;
        private DispatcherTimer? _postSettleVerifyTimer;
        private bool _isInitialized;
        private bool _isDisposed;

        private string StoragePath => Path.Combine(AppSettings.AppDataDirectory, "shelves.json");

        private ShelfStore()
        {
            CurrentDisplayConfig = new DisplayConfiguration(Array.Empty<DisplayDescriptor>());
        }

        public void Initialize()
        {
            if (_isInitialized || _isDisposed) return;
            _isInitialized = true;

            CurrentDisplayConfig = DisplayEnvironment.GetCurrentConfiguration();
            Load();
            StartObservingDisplayChanges();
        }

        public void Load()
        {
            CurrentDisplayConfig = DisplayEnvironment.GetCurrentConfiguration();

            bool loadedFromDisk = false;
            try
            {
                if (File.Exists(StoragePath))
                {
                    var json = File.ReadAllText(StoragePath);
                    var loaded = JsonSerializer.Deserialize<List<ShelfModel>>(json, JsonOptions);
                    if (loaded != null && loaded.Count > 0)
                    {
                        foreach (var shelf in loaded)
                        {
                            shelf.EnsureInitialized();
                        }
                        Shelves = loaded;
                        loadedFromDisk = true;
                    }
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Failed to load shelves: {ex.Message}");
            }

            if (!loadedFromDisk)
            {
                Shelves = CreateDefaultShelves();
                Save();
            }

            MigrateExistingDesktopItemsIfNeeded();
            SeedInitialDisplayLayoutsIfNeeded();
            if (AutoRestoreDisplayLayouts)
            {
                ApplyDisplayConfiguration(CurrentDisplayConfig, animated: false);
            }
            SyncWindows();
            NotifyStateChanged();
        }

        public void Save()
        {
            try
            {
                var json = JsonSerializer.Serialize(Shelves, JsonOptions);
                var tempPath = StoragePath + ".tmp";
                File.WriteAllText(tempPath, json);
                File.Move(tempPath, StoragePath, overwrite: true);
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Failed to save shelves: {ex.Message}");
            }
        }

        /// <summary>
        /// 現在のライブディスプレイ構成がキャッシュ済みの CurrentDisplayConfig と一致しているか確認します。
        /// </summary>
        public bool IsCurrentDisplayConfigStable()
        {
            var live = DisplayEnvironment.GetCurrentConfiguration();
            return live.Displays.Count > 0 && string.Equals(live.Key, CurrentDisplayConfig.Key, StringComparison.Ordinal);
        }

        private void SeedInitialDisplayLayoutsIfNeeded()
        {
            if (CurrentDisplayConfig.Displays.Count == 0) return;

            bool didSeed = false;
            foreach (var shelf in Shelves)
            {
                if (shelf.DisplayLayouts.Count > 0) continue;

                var rect = shelf.Frame;
                if (!CurrentDisplayConfig.IsRectSignificantlyVisible(rect)) continue;

                var placement = DisplayLayoutResolver.MakePlacement(rect, shelf.ExpandedHeight, CurrentDisplayConfig);
                if (placement == null) continue;

                shelf.DisplayLayouts[CurrentDisplayConfig.Key] = placement;
                shelf.LastDisplayConfigKey = CurrentDisplayConfig.Key;
                didSeed = true;
            }

            if (didSeed)
            {
                Save();
            }
        }

        private void StartObservingDisplayChanges()
        {
            SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
            SystemEvents.PowerModeChanged += OnPowerModeChanged;
        }

        private void OnDisplaySettingsChanged(object? sender, EventArgs e)
        {
            ScheduleDisplayReconciliation(TimeSpan.FromMilliseconds(350));
        }

        private void OnPowerModeChanged(object? sender, PowerModeChangedEventArgs e)
        {
            if (e.Mode == PowerModes.Resume)
            {
                ScheduleDisplayReconciliation(TimeSpan.FromMilliseconds(800));
            }
        }

        private void ScheduleDisplayReconciliation(TimeSpan delay)
        {
            if (_isDisposed) return;

            WpfApplication.Current?.Dispatcher.BeginInvoke(() =>
            {
                if (_isDisposed) return;

                _displayReconcileTimer?.Stop();
                _postSettleVerifyTimer?.Stop();
                IsDisplayTransitionInProgress = true;

                _displayReconcileTimer = new DispatcherTimer { Interval = delay };
                _displayReconcileTimer.Tick += (_, _) =>
                {
                    _displayReconcileTimer?.Stop();
                    _displayReconcileTimer = null;
                    HandleDisplayEnvironmentChanged();
                };
                _displayReconcileTimer.Start();
            });
        }

        private void HandleDisplayEnvironmentChanged()
        {
            var newConfig = DisplayEnvironment.GetCurrentConfiguration();
            if (newConfig.Displays.Count == 0)
            {
                IsDisplayTransitionInProgress = false;
                return;
            }

            var oldConfig = CurrentDisplayConfig;
            if (oldConfig.Displays.Count > 0 && !string.Equals(oldConfig.Key, newConfig.Key, StringComparison.Ordinal))
            {
                SnapshotEmptyDisplayLayouts(oldConfig);
            }

            CurrentDisplayConfig = newConfig;

            if (AutoRestoreDisplayLayouts)
            {
                ApplyDisplayConfiguration(newConfig, animated: false);
            }

            IsDisplayTransitionInProgress = false;
            NotifyStateChanged();

            // OS がウィンドウ位置を落ち着かせた後に1回だけドリフト検証を実施
            _postSettleVerifyTimer?.Stop();
            _postSettleVerifyTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
            _postSettleVerifyTimer.Tick += (_, _) =>
            {
                _postSettleVerifyTimer?.Stop();
                _postSettleVerifyTimer = null;

                if (_isDisposed || IsDisplayTransitionInProgress || !AutoRestoreDisplayLayouts || !IsCurrentDisplayConfigStable())
                {
                    return;
                }

                foreach (var shelf in Shelves)
                {
                    if (_activeWindows.TryGetValue(shelf.Id, out var win))
                    {
                        win.EnforceFrameIfDrifted(shelf, AllShelvesHidden);
                    }
                }
            };
            _postSettleVerifyTimer.Start();
        }

        private void SnapshotEmptyDisplayLayouts(DisplayConfiguration config)
        {
            if (config.Displays.Count == 0) return;

            bool didUpdate = false;
            foreach (var shelf in Shelves)
            {
                if (AutoParkedShelfIds.Contains(shelf.Id) || shelf.DisplayLayouts.Count > 0) continue;
                if (!config.IsRectSignificantlyVisible(shelf.Frame)) continue;

                var placement = DisplayLayoutResolver.MakePlacement(shelf.Frame, shelf.ExpandedHeight, config);
                if (placement == null) continue;

                shelf.DisplayLayouts[config.Key] = placement;
                shelf.LastDisplayConfigKey = config.Key;
                didUpdate = true;
            }

            if (didUpdate)
            {
                Save();
            }
        }

        private void SnapshotUnsavedShelves(DisplayConfiguration config)
        {
            if (config.Displays.Count == 0) return;

            bool didUpdate = false;
            foreach (var shelf in Shelves)
            {
                if (AutoParkedShelfIds.Contains(shelf.Id) || shelf.DisplayLayouts.ContainsKey(config.Key)) continue;
                if (!config.IsRectSignificantlyVisible(shelf.Frame)) continue;

                var placement = DisplayLayoutResolver.MakePlacement(shelf.Frame, shelf.ExpandedHeight, config);
                if (placement == null) continue;

                shelf.DisplayLayouts[config.Key] = placement;
                shelf.LastDisplayConfigKey = config.Key;
                didUpdate = true;
            }

            if (didUpdate)
            {
                Save();
            }
        }

        private void ApplyDisplayConfiguration(DisplayConfiguration config, bool animated)
        {
            if (config.Displays.Count == 0) return;

            var resolved = DisplayLayoutResolver.Reconcile(Shelves, config);
            var nextAutoParked = new HashSet<Guid>();
            bool didMutate = false;

            foreach (var entry in resolved)
            {
                var shelf = GetShelf(entry.ShelfId);
                if (shelf == null) continue;

                if (entry.WasAutoParked)
                {
                    nextAutoParked.Add(entry.ShelfId);
                }

                if (!shelf.Frame.ApproximatelyEquals(entry.Frame) ||
                    Math.Abs(shelf.ExpandedHeight - entry.ExpandedHeight) > 0.5)
                {
                    shelf.Frame = entry.Frame.Clone();
                    shelf.ExpandedHeight = entry.ExpandedHeight;
                    didMutate = true;
                }

                if (_activeWindows.TryGetValue(entry.ShelfId, out var win))
                {
                    if (animated && !AllShelvesHidden)
                    {
                        win.AnimateFrame(entry.Frame, shelf);
                    }
                    else
                    {
                        win.UpdateFromModel(shelf, AllShelvesHidden);
                    }
                }
            }

            AutoParkedShelfIds = nextAutoParked;

            if (didMutate)
            {
                Save();
            }
        }

        private void MigrateExistingDesktopItemsIfNeeded()
        {
            bool didMigrate = false;
            var migratedByOriginalPath = new Dictionary<string, (string VaultPath, string OriginalPath)>(StringComparer.OrdinalIgnoreCase);

            foreach (var shelf in Shelves)
            {
                foreach (var item in shelf.Items)
                {
                    if (item.IsEvacuatedDesktopItem) continue;

                    var normalizedPath = _vault.NormalizePath(item.Path);
                    if (string.IsNullOrEmpty(normalizedPath)) continue;

                    if (migratedByOriginalPath.TryGetValue(normalizedPath, out var existing))
                    {
                        item.Path = existing.VaultPath;
                        item.OriginalDesktopPath = existing.OriginalPath;
                        didMigrate = true;
                        continue;
                    }

                    if (!_vault.IsDirectChildOfDesktop(normalizedPath) || !_vault.ItemExistsOnDisk(normalizedPath))
                    {
                        continue;
                    }

                    try
                    {
                        var result = _vault.EvacuateDesktopItem(normalizedPath, item.Id);
                        item.Path = result.VaultPath;
                        item.OriginalDesktopPath = result.OriginalDesktopPath;
                        migratedByOriginalPath[normalizedPath] = (result.VaultPath, result.OriginalDesktopPath);
                        didMigrate = true;
                    }
                    catch (Exception ex)
                    {
                        Debug.WriteLine($"Failed to migrate desktop item {normalizedPath}: {ex.Message}");
                    }
                }
            }

            if (didMigrate)
            {
                Save();
            }
        }

        private List<ShelfModel> CreateDefaultShelves()
        {
            var primaryVis = CurrentDisplayConfig.PrimaryDisplay?.VisibleFrame
                ?? new RectDouble(0, 0, SystemParameters.PrimaryScreenWidth, SystemParameters.PrimaryScreenHeight);

            double width = 340;
            double height = 280;
            double rightX = Math.Max(primaryVis.X + 20, primaryVis.Right - width - 36);
            double topY = primaryVis.Y + 48;

            var defaultItems1 = new List<ShelfItem>();

            var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            var downloads = Path.Combine(userProfile, "Downloads");
            var desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            var system32 = Environment.GetFolderPath(Environment.SpecialFolder.System);
            var notepad = Path.Combine(system32, "notepad.exe");
            var cmd = Path.Combine(system32, "cmd.exe");

            if (File.Exists(notepad)) defaultItems1.Add(new ShelfItem { Path = notepad, CustomLabel = "メモ帳" });
            if (File.Exists(cmd)) defaultItems1.Add(new ShelfItem { Path = cmd, CustomLabel = "コマンドプロンプト" });
            if (Directory.Exists(downloads)) defaultItems1.Add(new ShelfItem { Path = downloads, CustomLabel = "ダウンロード" });
            if (Directory.Exists(desktop)) defaultItems1.Add(new ShelfItem { Path = desktop, CustomLabel = "デスクトップ" });

            var shelf1 = new ShelfModel
            {
                Title = "よく使うアプリ・フォルダ",
                Frame = new RectDouble(rightX, topY, width, height),
                IsLocked = false,
                IsCollapsed = false,
                ExpandedHeight = height,
                Opacity = 0.72,
                ThemeColor = ShelfThemeColor.Charcoal,
                IconSize = 48,
                Items = defaultItems1
            };

            var shelf2 = new ShelfModel
            {
                Title = "作業ファイル・ショートカット",
                Frame = new RectDouble(rightX, topY + height + 20, width, 220),
                IsLocked = false,
                IsCollapsed = false,
                ExpandedHeight = 220,
                Opacity = 0.72,
                ThemeColor = ShelfThemeColor.Midnight,
                IconSize = 48,
                Items = new List<ShelfItem>()
            };

            return new List<ShelfModel> { shelf1, shelf2 };
        }

        public void SyncWindows()
        {
            var currentIds = Shelves.Select(s => s.Id).ToHashSet();

            var toRemove = _activeWindows.Keys.Where(id => !currentIds.Contains(id)).ToList();
            foreach (var id in toRemove)
            {
                if (_activeWindows.TryGetValue(id, out var win))
                {
                    win.Close();
                    _activeWindows.Remove(id);
                }
            }

            foreach (var shelf in Shelves)
            {
                if (_activeWindows.TryGetValue(shelf.Id, out var existingWin))
                {
                    existingWin.UpdateFromModel(shelf, AllShelvesHidden);
                }
                else
                {
                    var newWin = new ShelfWindow(shelf.Id);
                    _activeWindows[shelf.Id] = newWin;
                    newWin.UpdateFromModel(shelf, AllShelvesHidden);
                }
            }
        }

        public ShelfModel? GetShelf(Guid id) => Shelves.FirstOrDefault(s => s.Id == id);

        public ShelfModel CreateNewShelf(string title = "新規シェルフ")
        {
            var liveConfig = DisplayEnvironment.GetCurrentConfiguration();
            if (liveConfig.Displays.Count > 0)
            {
                CurrentDisplayConfig = liveConfig;
            }

            var vis = CurrentDisplayConfig.PrimaryDisplay?.VisibleFrame
                ?? new RectDouble(0, 0, SystemParameters.PrimaryScreenWidth, SystemParameters.PrimaryScreenHeight);

            double width = 320;
            double height = 260;
            double offset = (Shelves.Count % 6) * 28;
            double x = Math.Clamp(vis.MidX - width / 2.0 + offset, vis.X, Math.Max(vis.X, vis.Right - width));
            double y = Math.Clamp(vis.MidY - height / 2.0 + offset, vis.Y, Math.Max(vis.Y, vis.Bottom - height));
            var initialFrame = new RectDouble(x, y, width, height);

            var displayLayouts = new Dictionary<string, ShelfDisplayPlacement>();
            string? lastConfigKey = null;
            if (CurrentDisplayConfig.Displays.Count > 0)
            {
                var placement = DisplayLayoutResolver.MakePlacement(initialFrame, height, CurrentDisplayConfig);
                if (placement != null)
                {
                    displayLayouts[CurrentDisplayConfig.Key] = placement;
                    lastConfigKey = CurrentDisplayConfig.Key;
                }
            }

            var newShelf = new ShelfModel
            {
                Title = title,
                Frame = initialFrame,
                IsLocked = false,
                IsCollapsed = false,
                ExpandedHeight = height,
                Opacity = 0.72,
                ThemeColor = ShelfThemeColor.Charcoal,
                IconSize = 48,
                Items = new List<ShelfItem>(),
                DisplayLayouts = displayLayouts,
                LastDisplayConfigKey = lastConfigKey
            };

            Shelves.Add(newShelf);
            Save();
            SyncWindows();
            NotifyStateChanged();
            return newShelf;
        }

        public void DeleteShelf(Guid id)
        {
            var shelf = GetShelf(id);
            if (shelf == null) return;

            var pathsInOtherShelves = Shelves
                .Where(s => s.Id != id)
                .SelectMany(s => s.Items)
                .Select(i => i.Path)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            var restoredPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var failedItems = new List<ShelfItem>();
            var errors = new List<string>();

            foreach (var item in shelf.Items)
            {
                if (string.IsNullOrWhiteSpace(item.OriginalDesktopPath)) continue;
                if (pathsInOtherShelves.Contains(item.Path) || restoredPaths.Contains(item.Path)) continue;

                try
                {
                    _vault.RestoreDesktopItem(item.Path, item.OriginalDesktopPath);
                    restoredPaths.Add(item.Path);
                }
                catch (Exception ex)
                {
                    Debug.WriteLine($"Failed to restore desktop item on shelf deletion: {ex.Message}");
                    failedItems.Add(item);
                    errors.Add(ex.Message);
                }
            }

            if (failedItems.Count == 0)
            {
                if (_activeWindows.TryGetValue(id, out var win))
                {
                    win.Close();
                    _activeWindows.Remove(id);
                }
                AutoParkedShelfIds.Remove(id);
                Shelves.RemoveAll(s => s.Id == id);
                Save();
                SyncWindows();
                NotifyStateChanged();
            }
            else
            {
                shelf.Items = failedItems;
                Save();
                SyncWindows();
                NotifyStateChanged();
                ShowVaultErrorAlert("一部のファイルをデスクトップに戻せませんでした", errors);
            }
        }

        public void UpdateShelf(Guid id, Action<ShelfModel> action, bool notifyTray = true)
        {
            var shelf = GetShelf(id);
            if (shelf == null) return;

            action(shelf);
            Save();

            if (_activeWindows.TryGetValue(id, out var win))
            {
                win.UpdateFromModel(shelf, AllShelvesHidden);
            }
            if (notifyTray)
            {
                NotifyStateChanged();
            }
        }

        public void UpdateShelfFrameFromWindow(Guid id, RectDouble newFrame)
        {
            var shelf = GetShelf(id);
            if (shelf == null) return;

            // ディスプレイ変更通知が飛ぶ前に OS がウィンドウを動かした場合は、前の構成の配置を破壊しない
            var liveConfig = DisplayEnvironment.GetCurrentConfiguration();
            if (liveConfig.Displays.Count > 0 &&
                CurrentDisplayConfig.Displays.Count > 0 &&
                !string.Equals(liveConfig.Key, CurrentDisplayConfig.Key, StringComparison.Ordinal))
            {
                ScheduleDisplayReconciliation(TimeSpan.FromMilliseconds(250));
                return;
            }

            bool wasAutoParked = AutoParkedShelfIds.Contains(id);
            bool frameChanged = !shelf.Frame.ApproximatelyEquals(newFrame, 0.25);

            shelf.Frame = newFrame.Clone();
            if (!shelf.IsCollapsed)
            {
                shelf.ExpandedHeight = Math.Max(DisplayLayoutResolver.MinExpandedHeight, newFrame.Height);
            }

            if (CurrentDisplayConfig.Displays.Count > 0)
            {
                var placement = DisplayLayoutResolver.MakePlacement(newFrame, shelf.ExpandedHeight, CurrentDisplayConfig);
                if (placement != null)
                {
                    shelf.DisplayLayouts[CurrentDisplayConfig.Key] = placement;
                    shelf.LastDisplayConfigKey = CurrentDisplayConfig.Key;
                    AutoParkedShelfIds.Remove(id);
                    SnapshotUnsavedShelves(CurrentDisplayConfig);
                }
            }

            if (frameChanged || wasAutoParked)
            {
                Save();
                NotifyStateChanged();
            }
        }

        public void ToggleCollapse(Guid id)
        {
            var shelf = GetShelf(id);
            if (shelf == null) return;

            if (shelf.IsCollapsed)
            {
                shelf.Frame.Height = Math.Max(DisplayLayoutResolver.MinExpandedHeight, shelf.ExpandedHeight);
                shelf.IsCollapsed = false;
            }
            else
            {
                shelf.ExpandedHeight = Math.Max(DisplayLayoutResolver.MinExpandedHeight, shelf.Frame.Height);
                shelf.Frame.Height = DisplayLayoutResolver.CollapsedBarHeight;
                shelf.IsCollapsed = true;
            }

            if (CurrentDisplayConfig.Displays.Count > 0 &&
                (!AutoParkedShelfIds.Contains(id) || shelf.DisplayLayouts.ContainsKey(CurrentDisplayConfig.Key)))
            {
                var placement = DisplayLayoutResolver.MakePlacement(shelf.Frame, shelf.ExpandedHeight, CurrentDisplayConfig);
                if (placement != null)
                {
                    shelf.DisplayLayouts[CurrentDisplayConfig.Key] = placement;
                    shelf.LastDisplayConfigKey = CurrentDisplayConfig.Key;
                }
            }

            Save();
            NotifyStateChanged();

            if (_activeWindows.TryGetValue(id, out var win))
            {
                win.AnimateFrame(shelf.Frame.Clone(), shelf);
            }
        }

        public void RestoreSavedLayoutForCurrentDisplays(bool animated = true)
        {
            var liveConfig = DisplayEnvironment.GetCurrentConfiguration();
            if (liveConfig.Displays.Count == 0) return;

            CurrentDisplayConfig = liveConfig;
            ApplyDisplayConfiguration(liveConfig, animated);
            NotifyStateChanged();
        }

        public void SaveCurrentLayoutForCurrentDisplays()
        {
            var liveConfig = DisplayEnvironment.GetCurrentConfiguration();
            if (liveConfig.Displays.Count == 0) return;

            CurrentDisplayConfig = liveConfig;
            foreach (var shelf in Shelves)
            {
                var placement = DisplayLayoutResolver.MakePlacement(shelf.Frame, shelf.ExpandedHeight, liveConfig);
                if (placement != null)
                {
                    shelf.DisplayLayouts[liveConfig.Key] = placement;
                    shelf.LastDisplayConfigKey = liveConfig.Key;
                }
            }

            AutoParkedShelfIds.Clear();
            Save();
            NotifyStateChanged();
        }

        public void BringShelfToMainScreen(Guid id)
        {
            var shelf = GetShelf(id);
            if (shelf == null) return;

            var liveConfig = DisplayEnvironment.GetCurrentConfiguration();
            if (liveConfig.Displays.Count > 0)
            {
                CurrentDisplayConfig = liveConfig;
            }

            var targetDisplay = CurrentDisplayConfig.PrimaryDisplay ?? CurrentDisplayConfig.Displays.FirstOrDefault();
            if (targetDisplay == null) return;

            var occupiedFrames = Shelves
                .Where(s => s.Id != id)
                .Select(s => s.Frame.Clone())
                .ToList();

            var targetRect = DisplayLayoutResolver.FrameOnDisplay(shelf, targetDisplay, occupiedFrames);
            shelf.Frame = targetRect.Clone();
            if (!shelf.IsCollapsed)
            {
                shelf.ExpandedHeight = Math.Max(DisplayLayoutResolver.MinExpandedHeight, targetRect.Height);
            }

            var placement = DisplayLayoutResolver.MakePlacement(targetRect, shelf.ExpandedHeight, CurrentDisplayConfig);
            if (placement != null)
            {
                shelf.DisplayLayouts[CurrentDisplayConfig.Key] = placement;
                shelf.LastDisplayConfigKey = CurrentDisplayConfig.Key;
            }

            AutoParkedShelfIds.Remove(id);
            Save();
            NotifyStateChanged();

            if (_activeWindows.TryGetValue(id, out var win))
            {
                if (AllShelvesHidden)
                {
                    win.UpdateFromModel(shelf, isHidden: true);
                }
                else
                {
                    win.AnimateFrame(targetRect, shelf);
                }
            }
        }

        public void AddItems(Guid shelfId, IEnumerable<string> rawPaths)
        {
            var shelf = GetShelf(shelfId);
            if (shelf == null) return;

            var errors = new List<string>();
            var commonDesktopCandidates = new List<string>();
            bool didChange = false;
            bool syncAllWindows = false;

            foreach (var rawPath in rawPaths)
            {
                var normalized = _vault.NormalizePath(rawPath);
                if (string.IsNullOrWhiteSpace(normalized)) continue;

                if (shelf.Items.Any(i => string.Equals(i.Path, normalized, StringComparison.OrdinalIgnoreCase)))
                {
                    continue;
                }

                if (_vault.IsInsideVault(normalized))
                {
                    var inheritedOriginal = FindExistingOriginalDesktopPath(normalized)
                        ?? Path.Combine(_vault.DesktopDirectory, Path.GetFileName(normalized));
                    shelf.Items.Add(new ShelfItem
                    {
                        Path = normalized,
                        OriginalDesktopPath = inheritedOriginal,
                        CachedIcon = Win32Helper.GetIconForPath(normalized)
                    });
                    didChange = true;
                }
                else if (_vault.IsDirectChildOfDesktop(normalized) && _vault.ItemExistsOnDisk(normalized))
                {
                    try
                    {
                        var result = _vault.EvacuateDesktopItem(normalized);
                        shelf.Items.Add(new ShelfItem
                        {
                            Id = result.ItemId,
                            Path = result.VaultPath,
                            OriginalDesktopPath = result.OriginalDesktopPath,
                            CachedIcon = Win32Helper.GetIconForPath(result.VaultPath)
                        });
                        didChange = true;
                    }
                    catch (Exception ex)
                    {
                        Debug.WriteLine($"Failed to evacuate desktop item {normalized}: {ex.Message}");
                        errors.Add(ex.Message);
                        // 退避に失敗しても項目を失わないよう通常参照として追加
                        shelf.Items.Add(new ShelfItem
                        {
                            Path = normalized,
                            CachedIcon = Win32Helper.GetIconForPath(normalized)
                        });
                        didChange = true;
                    }
                }
                else if (_vault.IsDirectChildOfCommonDesktop(normalized) && _vault.ItemExistsOnDisk(normalized))
                {
                    if (!commonDesktopCandidates.Contains(normalized, StringComparer.OrdinalIgnoreCase))
                    {
                        commonDesktopCandidates.Add(normalized);
                    }
                }
                else
                {
                    shelf.Items.Add(new ShelfItem
                    {
                        Path = normalized,
                        CachedIcon = Win32Helper.GetIconForPath(normalized)
                    });
                    didChange = true;
                }
            }

            if (commonDesktopCandidates.Count > 0)
            {
                var decision = ResolveCommonDesktopDropDecision(commonDesktopCandidates);
                if (decision == ModernDialogChoice.Primary)
                {
                    var batchResult = _vault.EvacuateCommonDesktopItems(commonDesktopCandidates);
                    var movedMap = new Dictionary<string, (string NewPath, string? OriginalDesktopPath)>(StringComparer.OrdinalIgnoreCase);

                    foreach (var itemResult in batchResult.Evacuated)
                    {
                        if (!shelf.Items.Any(i => string.Equals(i.Path, itemResult.VaultPath, StringComparison.OrdinalIgnoreCase)))
                        {
                            shelf.Items.Add(new ShelfItem
                            {
                                Id = itemResult.ItemId,
                                Path = itemResult.VaultPath,
                                OriginalDesktopPath = itemResult.PersonalDesktopRestorePath,
                                CachedIcon = Win32Helper.GetIconForPath(itemResult.VaultPath)
                            });
                            didChange = true;
                        }

                        movedMap[itemResult.SourceCommonDesktopPath] = (itemResult.VaultPath, itemResult.PersonalDesktopRestorePath);
                    }

                    if (movedMap.Count > 0 && RebindCommonDesktopReferences(movedMap))
                    {
                        didChange = true;
                        syncAllWindows = true;
                    }

                    foreach (var err in batchResult.Errors.Values)
                    {
                        errors.Add(err);
                    }
                }
                else if (decision == ModernDialogChoice.Secondary)
                {
                    foreach (var candidate in commonDesktopCandidates)
                    {
                        if (!shelf.Items.Any(i => string.Equals(i.Path, candidate, StringComparison.OrdinalIgnoreCase)))
                        {
                            shelf.Items.Add(new ShelfItem
                            {
                                Path = candidate,
                                CachedIcon = Win32Helper.GetIconForPath(candidate)
                            });
                            didChange = true;
                        }
                    }
                }
            }

            if (didChange)
            {
                Save();
                if (syncAllWindows)
                {
                    SyncWindows();
                }
                else if (_activeWindows.TryGetValue(shelfId, out var win))
                {
                    win.UpdateFromModel(shelf, AllShelvesHidden);
                }
                NotifyStateChanged();
            }

            if (errors.Count > 0)
            {
                ShowVaultErrorAlert("デスクトップ項目の退避に失敗しました", errors);
            }
        }

        public CommonDesktopBatchMigrateResult MigrateCommonDesktopItemsToPersonalDesktop(IReadOnlyList<string> paths)
        {
            var result = _vault.MigrateCommonDesktopItemsToPersonalDesktop(paths);
            if (result.Migrated.Count > 0)
            {
                var movedMap = result.Migrated.ToDictionary(
                    m => m.SourceCommonDesktopPath,
                    m => (NewPath: m.PersonalDesktopPath, OriginalDesktopPath: (string?)null),
                    StringComparer.OrdinalIgnoreCase);

                if (RebindCommonDesktopReferences(movedMap))
                {
                    Save();
                    SyncWindows();
                }
                NotifyStateChanged();
            }

            if (result.Errors.Count > 0)
            {
                ShowVaultErrorAlert("一部の共通デスクトップ項目を移行できませんでした", result.Errors.Values.ToList());
            }

            return result;
        }

        public CommonDesktopBatchEvacuateResult EvacuateCommonDesktopItemsToShelf(
            Guid? targetShelfId,
            IReadOnlyList<string> paths,
            bool createNewShelf,
            string? newShelfTitle = null)
        {
            var result = _vault.EvacuateCommonDesktopItems(paths);
            if (result.Evacuated.Count > 0)
            {
                ShelfModel? shelf = createNewShelf
                    ? CreateNewShelf(string.IsNullOrWhiteSpace(newShelfTitle) ? "アプリ・ショートカット" : newShelfTitle.Trim())
                    : (targetShelfId.HasValue ? GetShelf(targetShelfId.Value) : null);

                shelf ??= Shelves.FirstOrDefault() ?? CreateNewShelf();

                var movedMap = new Dictionary<string, (string NewPath, string? OriginalDesktopPath)>(StringComparer.OrdinalIgnoreCase);
                foreach (var itemResult in result.Evacuated)
                {
                    if (!shelf.Items.Any(i => string.Equals(i.Path, itemResult.VaultPath, StringComparison.OrdinalIgnoreCase)))
                    {
                        shelf.Items.Add(new ShelfItem
                        {
                            Id = itemResult.ItemId,
                            Path = itemResult.VaultPath,
                            OriginalDesktopPath = itemResult.PersonalDesktopRestorePath,
                            CachedIcon = Win32Helper.GetIconForPath(itemResult.VaultPath)
                        });
                    }
                    movedMap[itemResult.SourceCommonDesktopPath] = (itemResult.VaultPath, itemResult.PersonalDesktopRestorePath);
                }

                RebindCommonDesktopReferences(movedMap);
                Save();
                SyncWindows();
                NotifyStateChanged();
            }

            if (result.Errors.Count > 0)
            {
                ShowVaultErrorAlert("一部の共通デスクトップ項目を退避できませんでした", result.Errors.Values.ToList());
            }

            return result;
        }

        private ModernDialogChoice ResolveCommonDesktopDropDecision(IReadOnlyList<string> candidates)
        {
            if (SkipCommonDesktopEvacuateConfirm || WpfApplication.Current == null)
            {
                return ModernDialogChoice.Primary;
            }

            var firstName = Path.GetFileNameWithoutExtension(candidates[0]);
            if (string.IsNullOrWhiteSpace(firstName))
            {
                firstName = Path.GetFileName(candidates[0]);
            }

            string targetLabel = candidates.Count == 1
                ? $"「{firstName}」"
                : $"「{firstName}」ほか {candidates.Count - 1} 件";

            int totalCommon = _vault.GetCommonDesktopItems().Count;
            string batchHint = totalCommon > candidates.Count
                ? "\n\n※トレイメニューの「共通デスクトップを整理」から、残りの項目もまとめて 1 回で片付けられます。"
                : string.Empty;

            var prompt = ModernDialogWindow.ConfirmWithOption(
                title: "共通デスクトップの項目を退避しますか？",
                message: $"{targetLabel} は全ユーザー共通デスクトップ（Public\\Desktop）にあります。\n"
                       + "デスクトップから片付けるには管理者権限（UAC）が必要です。\n"
                       + "シェルフから外したときは個人デスクトップへ戻されます。"
                       + batchHint,
                optionLabel: "次回から確認せず管理者権限で退避する",
                initialOptionChecked: false,
                primaryText: "管理者権限で退避",
                secondaryText: "参照だけ追加",
                kind: ModernDialogKind.Question,
                isDangerous: false);

            if (prompt.Choice == ModernDialogChoice.Primary && prompt.OptionChecked)
            {
                SkipCommonDesktopEvacuateConfirm = true;
            }

            return prompt.Choice;
        }

        private bool RebindCommonDesktopReferences(
            IReadOnlyDictionary<string, (string NewPath, string? OriginalDesktopPath)> movedMap)
        {
            bool changed = false;
            foreach (var shelf in Shelves)
            {
                foreach (var item in shelf.Items)
                {
                    if (item.IsEvacuatedDesktopItem) continue;

                    var normalized = _vault.NormalizePath(item.Path);
                    if (movedMap.TryGetValue(normalized, out var target))
                    {
                        item.Path = target.NewPath;
                        if (!string.IsNullOrWhiteSpace(target.OriginalDesktopPath))
                        {
                            item.OriginalDesktopPath = target.OriginalDesktopPath;
                        }
                        item.CachedIcon = Win32Helper.GetIconForPath(target.NewPath);
                        changed = true;
                    }
                }
            }
            return changed;
        }

        public void RemoveItem(Guid shelfId, Guid itemId)
        {
            var shelf = GetShelf(shelfId);
            if (shelf == null) return;

            int itemIndex = shelf.Items.FindIndex(i => i.Id == itemId);
            if (itemIndex < 0) return;

            var item = shelf.Items[itemIndex];
            if (!string.IsNullOrWhiteSpace(item.OriginalDesktopPath) &&
                !IsPathReferencedElsewhere(item.Path, shelfId, item.Id))
            {
                try
                {
                    _vault.RestoreDesktopItem(item.Path, item.OriginalDesktopPath);
                }
                catch (Exception ex)
                {
                    Debug.WriteLine($"Failed to restore desktop item {item.Path}: {ex.Message}");
                    ShowVaultErrorAlert("ファイルをデスクトップに戻せませんでした", new[] { ex.Message });
                    return;
                }
            }

            shelf.Items.RemoveAt(itemIndex);
            Save();
            if (_activeWindows.TryGetValue(shelfId, out var win))
            {
                win.UpdateFromModel(shelf, AllShelvesHidden);
            }
            NotifyStateChanged();
        }

        public void RestoreAllEvacuatedDesktopItems()
        {
            var restoredPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var failedPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var errors = new List<string>();

            foreach (var shelf in Shelves)
            {
                var remainingItems = new List<ShelfItem>();
                foreach (var item in shelf.Items)
                {
                    if (string.IsNullOrWhiteSpace(item.OriginalDesktopPath))
                    {
                        remainingItems.Add(item);
                        continue;
                    }

                    if (restoredPaths.Contains(item.Path))
                    {
                        continue;
                    }

                    if (failedPaths.Contains(item.Path))
                    {
                        remainingItems.Add(item);
                        continue;
                    }

                    try
                    {
                        _vault.RestoreDesktopItem(item.Path, item.OriginalDesktopPath);
                        restoredPaths.Add(item.Path);
                    }
                    catch (Exception ex)
                    {
                        Debug.WriteLine($"Failed to restore desktop item {item.Path}: {ex.Message}");
                        failedPaths.Add(item.Path);
                        errors.Add(ex.Message);
                        remainingItems.Add(item);
                    }
                }
                shelf.Items = remainingItems;
            }

            Save();
            SyncWindows();
            NotifyStateChanged();

            if (errors.Count > 0)
            {
                ShowVaultErrorAlert("一部のファイルをデスクトップに戻せませんでした", errors);
            }
        }

        public void SetAllShelvesLocked(bool locked)
        {
            foreach (var shelf in Shelves)
            {
                shelf.IsLocked = locked;
            }
            Save();
            SyncWindows();
            NotifyStateChanged();
        }

        public void ToggleAllShelvesVisibility()
        {
            AllShelvesHidden = !AllShelvesHidden;
            SyncWindows();
            NotifyStateChanged();
        }

        private string? FindExistingOriginalDesktopPath(string vaultPath)
        {
            foreach (var shelf in Shelves)
            {
                var match = shelf.Items.FirstOrDefault(i =>
                    string.Equals(i.Path, vaultPath, StringComparison.OrdinalIgnoreCase) &&
                    !string.IsNullOrWhiteSpace(i.OriginalDesktopPath));
                if (match != null)
                {
                    return match.OriginalDesktopPath;
                }
            }
            return null;
        }

        private bool IsPathReferencedElsewhere(string path, Guid excludingShelfId, Guid excludingItemId)
        {
            foreach (var shelf in Shelves)
            {
                foreach (var item in shelf.Items)
                {
                    if (shelf.Id == excludingShelfId && item.Id == excludingItemId) continue;
                    if (string.Equals(item.Path, path, StringComparison.OrdinalIgnoreCase))
                    {
                        return true;
                    }
                }
            }
            return false;
        }

        private static void ShowVaultErrorAlert(string title, IReadOnlyList<string> errors)
        {
            var details = string.Join("\n", errors.Take(5));
            var suffix = errors.Count > 5 ? $"\n…ほか {errors.Count - 5} 件" : string.Empty;
            var message = $"{details}{suffix}\n\n他のアプリでファイルが開かれている場合や、アクセス権限が不足している場合は閉じてもう一度お試しください。";
            if (WpfApplication.Current != null)
            {
                ModernDialogWindow.Alert(
                    title: title,
                    message: message,
                    kind: ModernDialogKind.Warning);
            }
            else
            {
                Debug.WriteLine($"[{title}] {message}");
            }
        }

        private void NotifyStateChanged()
        {
            StateChanged?.Invoke();
        }

        public void Dispose()
        {
            if (_isDisposed) return;
            _isDisposed = true;
            _displayReconcileTimer?.Stop();
            _displayReconcileTimer = null;
            _postSettleVerifyTimer?.Stop();
            _postSettleVerifyTimer = null;
            SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
            SystemEvents.PowerModeChanged -= OnPowerModeChanged;
        }
    }
}
