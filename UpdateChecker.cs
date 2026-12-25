using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
using WpfApplication = System.Windows.Application;
using WpfButton = System.Windows.Controls.Button;
using WpfCheckBox = System.Windows.Controls.CheckBox;
using WpfHorizontalAlignment = System.Windows.HorizontalAlignment;
using WpfOrientation = System.Windows.Controls.Orientation;
using WpfTextBox = System.Windows.Controls.TextBox;

namespace DeskShelf
{
    /// <summary>
    /// v プレフィックス、1〜3桁バージョン、プレリリース識別子（0.2.0-beta.1）、
    /// ビルドメタデータ（+...）をサポートするセマンティックバージョン表現。
    /// </summary>
    public sealed class SemanticVersion : IComparable<SemanticVersion>, IEquatable<SemanticVersion>
    {
        public int Major { get; }
        public int Minor { get; }
        public int Patch { get; }
        public IReadOnlyList<string> Prerelease { get; }

        public SemanticVersion(int major, int minor, int patch, IReadOnlyList<string>? prerelease = null)
        {
            Major = major;
            Minor = minor;
            Patch = patch;
            Prerelease = prerelease ?? Array.Empty<string>();
        }

        public static bool TryParse(string? raw, out SemanticVersion? version)
        {
            version = null;
            if (string.IsNullOrWhiteSpace(raw)) return false;

            string trimmed = raw.Trim();
            if (trimmed.StartsWith("v", StringComparison.OrdinalIgnoreCase))
            {
                trimmed = trimmed[1..];
            }

            int plusIndex = trimmed.IndexOf('+');
            if (plusIndex >= 0)
            {
                trimmed = trimmed[..plusIndex];
            }

            if (string.IsNullOrEmpty(trimmed)) return false;

            string mainPart;
            string[] prereleaseParts;

            int dashIndex = trimmed.IndexOf('-');
            if (dashIndex >= 0)
            {
                mainPart = trimmed[..dashIndex];
                string preStr = trimmed[(dashIndex + 1)..];
                if (string.IsNullOrEmpty(preStr)) return false;
                prereleaseParts = preStr.Split('.');
                if (prereleaseParts.Any(string.IsNullOrEmpty)) return false;
            }
            else
            {
                mainPart = trimmed;
                prereleaseParts = Array.Empty<string>();
            }

            var numericParts = mainPart.Split('.');
            if (numericParts.Length is < 1 or > 3) return false;

            if (!int.TryParse(numericParts[0], out int major) || major < 0) return false;

            int minor = 0;
            if (numericParts.Length >= 2)
            {
                if (!int.TryParse(numericParts[1], out minor) || minor < 0) return false;
            }

            int patch = 0;
            if (numericParts.Length >= 3)
            {
                if (!int.TryParse(numericParts[2], out patch) || patch < 0) return false;
            }

            version = new SemanticVersion(major, minor, patch, prereleaseParts);
            return true;
        }

        public int CompareTo(SemanticVersion? other)
        {
            if (other is null) return 1;
            if (Major != other.Major) return Major.CompareTo(other.Major);
            if (Minor != other.Minor) return Minor.CompareTo(other.Minor);
            if (Patch != other.Patch) return Patch.CompareTo(other.Patch);

            bool lhsStable = Prerelease.Count == 0;
            bool rhsStable = other.Prerelease.Count == 0;

            if (lhsStable && rhsStable) return 0;
            if (lhsStable) return 1;
            if (rhsStable) return -1;

            int count = Math.Min(Prerelease.Count, other.Prerelease.Count);
            for (int i = 0; i < count; i++)
            {
                string a = Prerelease[i];
                string b = other.Prerelease[i];
                if (a == b) continue;

                bool aIsInt = int.TryParse(a, out int aInt);
                bool bIsInt = int.TryParse(b, out int bInt);

                if (aIsInt && bIsInt) return aInt.CompareTo(bInt);
                if (aIsInt) return -1; // 数値識別子は非数値識別子より低優先
                if (bIsInt) return 1;
                return string.CompareOrdinal(a, b);
            }

            return Prerelease.Count.CompareTo(other.Prerelease.Count);
        }

        public bool Equals(SemanticVersion? other) => other is not null && CompareTo(other) == 0;

        public override bool Equals(object? obj) => Equals(obj as SemanticVersion);

        public override int GetHashCode()
        {
            var hash = new HashCode();
            hash.Add(Major);
            hash.Add(Minor);
            hash.Add(Patch);
            foreach (var p in Prerelease) hash.Add(p);
            return hash.ToHashCode();
        }

        public override string ToString()
        {
            string core = $"{Major}.{Minor}.{Patch}";
            return Prerelease.Count == 0 ? core : $"{core}-{string.Join(".", Prerelease)}";
        }

        public static bool operator <(SemanticVersion lhs, SemanticVersion rhs) => lhs.CompareTo(rhs) < 0;
        public static bool operator >(SemanticVersion lhs, SemanticVersion rhs) => lhs.CompareTo(rhs) > 0;
        public static bool operator <=(SemanticVersion lhs, SemanticVersion rhs) => lhs.CompareTo(rhs) <= 0;
        public static bool operator >=(SemanticVersion lhs, SemanticVersion rhs) => lhs.CompareTo(rhs) >= 0;
    }

    public sealed class GitHubRelease
    {
        [JsonPropertyName("tag_name")]
        public string TagName { get; set; } = string.Empty;

        [JsonPropertyName("name")]
        public string? Name { get; set; }

        [JsonPropertyName("html_url")]
        public string HtmlUrl { get; set; } = string.Empty;

        [JsonPropertyName("body")]
        public string? Body { get; set; }

        [JsonPropertyName("published_at")]
        public string? PublishedAt { get; set; }

        [JsonPropertyName("draft")]
        public bool Draft { get; set; }

        [JsonPropertyName("prerelease")]
        public bool Prerelease { get; set; }

        [JsonIgnore]
        public string DisplayVersion
        {
            get
            {
                if (SemanticVersion.TryParse(TagName, out var parsed) && parsed != null)
                {
                    return parsed.ToString();
                }
                if (TagName.StartsWith("v", StringComparison.OrdinalIgnoreCase))
                {
                    return TagName[1..];
                }
                return TagName;
            }
        }
    }

    public sealed class UpdateChecker : IDisposable
    {
        private static UpdateChecker? _instance;
        public static UpdateChecker Instance => _instance ??= new UpdateChecker();
        internal static bool HasInstance => _instance != null;

        public const string RepositoryOwner = "blue1st";
        public const string RepositoryName = "win-desk-shelf";
        public static string ReleasesPageUrl => $"https://github.com/{RepositoryOwner}/{RepositoryName}/releases";
        public static string LatestReleasePageUrl => $"https://github.com/{RepositoryOwner}/{RepositoryName}/releases/latest";
        public static string LatestReleaseApiUrl => $"https://api.github.com/repos/{RepositoryOwner}/{RepositoryName}/releases/latest";

        public static readonly TimeSpan CheckInterval = TimeSpan.FromHours(24);
        private static readonly TimeSpan SchedulerTickInterval = TimeSpan.FromHours(1);

        private static readonly HttpClient SharedHttpClient = CreateHttpClient();

        private bool _hasStarted;
        private bool _isDisposed;
        private DispatcherTimer? _schedulerTimer;
        private DispatcherTimer? _startupDelayTimer;
        private DispatcherTimer? _wakeDelayTimer;
        private Task<CheckOutcome>? _activeCheckTask;

        public event Action? StateChanged;
        public event Action<GitHubRelease>? BackgroundUpdateDetected;

        public bool AutoCheckEnabled
        {
            get => AppSettings.Instance.Data.AutoCheckForUpdates;
            set
            {
                if (AppSettings.Instance.Data.AutoCheckForUpdates == value) return;
                AppSettings.Instance.Update(d => d.AutoCheckForUpdates = value);
                if (value)
                {
                    StartScheduler();
                    CheckIfDue();
                }
                else
                {
                    StopScheduler();
                }
                StateChanged?.Invoke();
            }
        }

        public bool IsChecking { get; private set; }
        public GitHubRelease? AvailableUpdate { get; private set; }
        public DateTimeOffset? LastCheckedUtc => AppSettings.Instance.Data.LastUpdateCheckUtc;
        public string? SkippedTag => AppSettings.Instance.Data.SkippedUpdateTag;

        public bool ShouldShowTrayUpdateBadge =>
            AvailableUpdate != null && !string.Equals(AvailableUpdate.TagName, SkippedTag, StringComparison.Ordinal);

        public string CurrentVersion { get; }

        private sealed record CheckOutcome(CheckOutcomeKind Kind, GitHubRelease? Release = null, string? ErrorMessage = null);

        private enum CheckOutcomeKind
        {
            UpdateAvailable,
            UpToDate,
            Failed
        }

        private UpdateChecker()
        {
            CurrentVersion = ResolveCurrentVersion();
            RestoreCachedUpdateIfStillNewer();
        }

        private static HttpClient CreateHttpClient()
        {
            var handler = new HttpClientHandler
            {
                AllowAutoRedirect = true
            };
            return new HttpClient(handler)
            {
                Timeout = TimeSpan.FromSeconds(15)
            };
        }

        private static string ResolveCurrentVersion()
        {
            try
            {
                var asm = Assembly.GetExecutingAssembly();
                var infoAttr = asm.GetCustomAttribute<AssemblyInformationalVersionAttribute>();
                if (!string.IsNullOrWhiteSpace(infoAttr?.InformationalVersion))
                {
                    string raw = infoAttr.InformationalVersion.Trim();
                    int plusIdx = raw.IndexOf('+');
                    if (plusIdx >= 0) raw = raw[..plusIdx];
                    if (!string.IsNullOrEmpty(raw)) return raw;
                }

                var ver = asm.GetName().Version;
                if (ver != null)
                {
                    return $"{ver.Major}.{ver.Minor}.{Math.Max(0, ver.Build)}";
                }
            }
            catch
            {
                // fallback
            }
            return "0.0.0";
        }

        public void Start()
        {
            if (_hasStarted || _isDisposed) return;
            _hasStarted = true;

            if (AutoCheckEnabled)
            {
                StartScheduler();
                _startupDelayTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(8) };
                _startupDelayTimer.Tick += (_, _) =>
                {
                    _startupDelayTimer?.Stop();
                    _startupDelayTimer = null;
                    CheckIfDue();
                };
                _startupDelayTimer.Start();
            }
        }

        public void CheckIfDue()
        {
            if (!AutoCheckEnabled || _isDisposed) return;
            if (LastCheckedUtc.HasValue && (DateTimeOffset.UtcNow - LastCheckedUtc.Value) < CheckInterval)
            {
                return;
            }

            _ = PerformCheckAsync(userInitiated: false);
        }

        public void CheckNowManually()
        {
            if (_isDisposed) return;
            _ = PerformCheckAsync(userInitiated: true);
        }

        public void OpenReleasesPage()
        {
            string url = !string.IsNullOrWhiteSpace(AvailableUpdate?.HtmlUrl)
                ? AvailableUpdate!.HtmlUrl
                : ReleasesPageUrl;
            Win32Helper.OpenUrl(url);
        }

        public void PresentAvailableUpdateDialog()
        {
            if (AvailableUpdate == null)
            {
                OpenReleasesPage();
                return;
            }
            ShowUpdateAvailableDialog(AvailableUpdate);
        }

        private void StartScheduler()
        {
            StopScheduler();

            _schedulerTimer = new DispatcherTimer { Interval = SchedulerTickInterval };
            _schedulerTimer.Tick += (_, _) => CheckIfDue();
            _schedulerTimer.Start();

            SystemEvents.PowerModeChanged += OnPowerModeChanged;
        }

        private void StopScheduler()
        {
            if (_schedulerTimer != null)
            {
                _schedulerTimer.Stop();
                _schedulerTimer = null;
            }
            if (_wakeDelayTimer != null)
            {
                _wakeDelayTimer.Stop();
                _wakeDelayTimer = null;
            }
            SystemEvents.PowerModeChanged -= OnPowerModeChanged;
        }

        private void OnPowerModeChanged(object? sender, PowerModeChangedEventArgs e)
        {
            if (e.Mode != PowerModes.Resume || _isDisposed) return;

            WpfApplication.Current?.Dispatcher.BeginInvoke(() =>
            {
                _wakeDelayTimer?.Stop();
                _wakeDelayTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(10) };
                _wakeDelayTimer.Tick += (_, _) =>
                {
                    _wakeDelayTimer?.Stop();
                    _wakeDelayTimer = null;
                    CheckIfDue();
                };
                _wakeDelayTimer.Start();
            });
        }

        private async Task PerformCheckAsync(bool userInitiated)
        {
            CheckOutcome outcome;
            if (_activeCheckTask != null)
            {
                outcome = await _activeCheckTask;
            }
            else
            {
                IsChecking = true;
                StateChanged?.Invoke();

                _activeCheckTask = FetchLatestReleaseAndEvaluateAsync();
                try
                {
                    outcome = await _activeCheckTask;
                }
                finally
                {
                    _activeCheckTask = null;
                    IsChecking = false;
                    StateChanged?.Invoke();
                }
            }

            switch (outcome.Kind)
            {
                case CheckOutcomeKind.UpdateAvailable when outcome.Release != null:
                    AvailableUpdate = outcome.Release;
                    StateChanged?.Invoke();
                    if (userInitiated)
                    {
                        ShowUpdateAvailableDialog(outcome.Release);
                    }
                    else
                    {
                        NotifyInBackgroundIfNeeded(outcome.Release);
                    }
                    break;

                case CheckOutcomeKind.UpToDate:
                    AvailableUpdate = null;
                    ClearStaleUpdateFlagsIfNeeded();
                    StateChanged?.Invoke();
                    if (userInitiated)
                    {
                        ShowUpToDateDialog();
                    }
                    break;

                case CheckOutcomeKind.Failed:
                    Debug.WriteLine($"DeskShelf update check failed: {outcome.ErrorMessage}");
                    if (userInitiated)
                    {
                        ShowErrorDialog(outcome.ErrorMessage ?? "不明なエラーが発生しました。");
                    }
                    break;
            }
        }

        private async Task<CheckOutcome> FetchLatestReleaseAndEvaluateAsync()
        {
            try
            {
                var release = await FetchLatestReleaseAsync();
                RecordSuccessfulCheckDate();

                if (release == null || release.Draft || release.Prerelease)
                {
                    return new CheckOutcome(CheckOutcomeKind.UpToDate);
                }

                if (IsReleaseNewerThanCurrent(release))
                {
                    return new CheckOutcome(CheckOutcomeKind.UpdateAvailable, Release: release);
                }

                return new CheckOutcome(CheckOutcomeKind.UpToDate);
            }
            catch (Exception ex)
            {
                return new CheckOutcome(CheckOutcomeKind.Failed, ErrorMessage: ex.Message);
            }
        }

        private async Task<GitHubRelease?> FetchLatestReleaseAsync(bool allowRetryWithoutEtag = true)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, LatestReleaseApiUrl);
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
            request.Headers.Add("X-GitHub-Api-Version", "2022-11-28");
            request.Headers.UserAgent.ParseAdd($"DeskShelf/{CurrentVersion}");

            var cachedRelease = AppSettings.Instance.Data.CachedLatestRelease;
            var cachedEtag = AppSettings.Instance.Data.LatestReleaseETag;
            if (cachedRelease != null && !string.IsNullOrWhiteSpace(cachedEtag) &&
                EntityTagHeaderValue.TryParse(cachedEtag, out var etagHeader))
            {
                request.Headers.IfNoneMatch.Add(etagHeader);
            }

            using var response = await SharedHttpClient.SendAsync(request).ConfigureAwait(false);

            if (response.StatusCode == HttpStatusCode.OK)
            {
                string json = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                var release = JsonSerializer.Deserialize<GitHubRelease>(json);
                if (release != null)
                {
                    string? etag = response.Headers.ETag?.ToString();
                    SaveCachedRelease(release, etag);
                }
                return release;
            }

            if (response.StatusCode == HttpStatusCode.NotModified)
            {
                if (cachedRelease != null)
                {
                    return cachedRelease;
                }
                if (allowRetryWithoutEtag)
                {
                    AppSettings.Instance.Update(d => d.LatestReleaseETag = null);
                    return await FetchLatestReleaseAsync(allowRetryWithoutEtag: false).ConfigureAwait(false);
                }
                return null;
            }

            if (response.StatusCode == HttpStatusCode.NotFound)
            {
                return null;
            }

            if (response.StatusCode == HttpStatusCode.Forbidden || (int)response.StatusCode == 429)
            {
                var fallback = await FetchLatestReleaseViaWebRedirectAsync().ConfigureAwait(false);
                if (fallback != null)
                {
                    SaveCachedRelease(fallback, etag: null);
                    return fallback;
                }
                throw new InvalidOperationException($"HTTP ステータス {(int)response.StatusCode} が返されました。");
            }

            throw new InvalidOperationException($"HTTP ステータス {(int)response.StatusCode} が返されました。");
        }

        private async Task<GitHubRelease?> FetchLatestReleaseViaWebRedirectAsync()
        {
            using var request = new HttpRequestMessage(HttpMethod.Head, LatestReleasePageUrl);
            request.Headers.UserAgent.ParseAdd($"DeskShelf/{CurrentVersion}");

            using var response = await SharedHttpClient.SendAsync(request).ConfigureAwait(false);
            var finalUri = response.RequestMessage?.RequestUri;
            if (finalUri == null || (int)response.StatusCode < 200 || (int)response.StatusCode >= 400)
            {
                return null;
            }

            var segments = finalUri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
            int tagIdx = Array.IndexOf(segments, "tag");
            if (tagIdx < 0 || tagIdx + 1 >= segments.Length)
            {
                return null;
            }

            string tagName = Uri.UnescapeDataString(segments[tagIdx + 1]);
            if (string.IsNullOrWhiteSpace(tagName)) return null;

            return new GitHubRelease
            {
                TagName = tagName,
                Name = $"DeskShelf {tagName}",
                HtmlUrl = finalUri.ToString(),
                Draft = false,
                Prerelease = tagName.Contains('-')
            };
        }

        private bool IsReleaseNewerThanCurrent(GitHubRelease release)
        {
            if (!SemanticVersion.TryParse(release.TagName, out var latest) || latest == null) return false;
            if (!SemanticVersion.TryParse(CurrentVersion, out var current) || current == null) return false;
            return current < latest;
        }

        private static void RecordSuccessfulCheckDate()
        {
            AppSettings.Instance.Update(d => d.LastUpdateCheckUtc = DateTimeOffset.UtcNow);
        }

        private static void SaveCachedRelease(GitHubRelease release, string? etag)
        {
            AppSettings.Instance.Update(d =>
            {
                d.CachedLatestRelease = release;
                if (!string.IsNullOrWhiteSpace(etag))
                {
                    d.LatestReleaseETag = etag;
                }
            });
        }

        private void RestoreCachedUpdateIfStillNewer()
        {
            var cached = AppSettings.Instance.Data.CachedLatestRelease;
            if (cached != null && !cached.Draft && !cached.Prerelease && IsReleaseNewerThanCurrent(cached))
            {
                AvailableUpdate = cached;
            }
            else
            {
                ClearStaleUpdateFlagsIfNeeded();
            }
        }

        private void ClearStaleUpdateFlagsIfNeeded()
        {
            if (!SemanticVersion.TryParse(CurrentVersion, out var currentVer) || currentVer == null) return;

            bool changed = false;
            var data = AppSettings.Instance.Data;

            if (!string.IsNullOrWhiteSpace(data.SkippedUpdateTag) &&
                SemanticVersion.TryParse(data.SkippedUpdateTag, out var skippedVer) &&
                skippedVer != null &&
                skippedVer <= currentVer)
            {
                data.SkippedUpdateTag = null;
                changed = true;
            }

            if (!string.IsNullOrWhiteSpace(data.LastNotifiedUpdateTag) &&
                SemanticVersion.TryParse(data.LastNotifiedUpdateTag, out var notifiedVer) &&
                notifiedVer != null &&
                notifiedVer <= currentVer)
            {
                data.LastNotifiedUpdateTag = null;
                changed = true;
            }

            if (changed)
            {
                AppSettings.Instance.Save();
            }
        }

        private void NotifyInBackgroundIfNeeded(GitHubRelease release)
        {
            if (string.Equals(AppSettings.Instance.Data.SkippedUpdateTag, release.TagName, StringComparison.Ordinal))
            {
                return;
            }
            if (string.Equals(AppSettings.Instance.Data.LastNotifiedUpdateTag, release.TagName, StringComparison.Ordinal))
            {
                return;
            }

            AppSettings.Instance.Update(d => d.LastNotifiedUpdateTag = release.TagName);
            BackgroundUpdateDetected?.Invoke(release);
        }

        private void ShowUpdateAvailableDialog(GitHubRelease release)
        {
            var dialog = new Window
            {
                Title = "DeskShelf アップデート",
                Width = 460,
                SizeToContent = SizeToContent.Height,
                WindowStartupLocation = WindowStartupLocation.CenterScreen,
                ResizeMode = ResizeMode.NoResize,
                Topmost = true,
                Background = new SolidColorBrush(System.Windows.Media.Color.FromRgb(248, 249, 252))
            };

            var root = new StackPanel { Margin = new Thickness(20) };

            root.Children.Add(new TextBlock
            {
                Text = $"DeskShelf v{release.DisplayVersion} が利用可能です",
                FontSize = 16,
                FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(0, 0, 0, 8)
            });

            root.Children.Add(new TextBlock
            {
                Text = $"現在のバージョン: v{CurrentVersion} → 最新バージョン: v{release.DisplayVersion}",
                FontSize = 12.5,
                Foreground = new SolidColorBrush(System.Windows.Media.Color.FromRgb(70, 75, 85)),
                Margin = new Thickness(0, 0, 0, 12)
            });

            string? notes = TrimReleaseNotes(release.Body);
            if (!string.IsNullOrEmpty(notes))
            {
                root.Children.Add(new TextBlock
                {
                    Text = "主な変更点:",
                    FontSize = 12,
                    FontWeight = FontWeights.SemiBold,
                    Margin = new Thickness(0, 0, 0, 4)
                });

                root.Children.Add(new WpfTextBox
                {
                    Text = notes,
                    IsReadOnly = true,
                    TextWrapping = TextWrapping.Wrap,
                    VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                    MaxHeight = 160,
                    Padding = new Thickness(8),
                    Margin = new Thickness(0, 0, 0, 12),
                    Background = System.Windows.Media.Brushes.White
                });
            }

            bool isCurrentlySkipped = string.Equals(SkippedTag, release.TagName, StringComparison.Ordinal);
            var skipCheckBox = new WpfCheckBox
            {
                Content = $"このバージョン（v{release.DisplayVersion}）の自動通知をスキップ",
                IsChecked = isCurrentlySkipped,
                Margin = new Thickness(0, 0, 0, 16)
            };
            root.Children.Add(skipCheckBox);

            var buttonPanel = new StackPanel
            {
                Orientation = WpfOrientation.Horizontal,
                HorizontalAlignment = WpfHorizontalAlignment.Right
            };

            var openButton = new WpfButton
            {
                Content = "GitHub Release を開く",
                Padding = new Thickness(14, 6, 14, 6),
                Margin = new Thickness(0, 0, 8, 0),
                IsDefault = true
            };
            var laterButton = new WpfButton
            {
                Content = "後で",
                Padding = new Thickness(14, 6, 14, 6),
                IsCancel = true
            };

            bool openRequested = false;
            openButton.Click += (_, _) =>
            {
                openRequested = true;
                dialog.Close();
            };
            laterButton.Click += (_, _) => dialog.Close();

            buttonPanel.Children.Add(openButton);
            buttonPanel.Children.Add(laterButton);
            root.Children.Add(buttonPanel);

            dialog.Content = root;
            dialog.ShowDialog();

            bool skipNow = skipCheckBox.IsChecked == true;
            if (skipNow)
            {
                AppSettings.Instance.Update(d => d.SkippedUpdateTag = release.TagName);
                StateChanged?.Invoke();
            }
            else if (isCurrentlySkipped)
            {
                AppSettings.Instance.Update(d => d.SkippedUpdateTag = null);
                StateChanged?.Invoke();
            }

            if (openRequested)
            {
                string targetUrl = !string.IsNullOrWhiteSpace(release.HtmlUrl) ? release.HtmlUrl : ReleasesPageUrl;
                Win32Helper.OpenUrl(targetUrl);
            }
        }

        private void ShowUpToDateDialog()
        {
            var result = System.Windows.MessageBox.Show(
                $"現在のバージョン（v{CurrentVersion}）は最新のリリースです。\n\nGitHub Release ページを開きますか？",
                "DeskShelf は最新です",
                MessageBoxButton.YesNo,
                MessageBoxImage.Information);

            if (result == MessageBoxResult.Yes)
            {
                Win32Helper.OpenUrl(ReleasesPageUrl);
            }
        }

        private static void ShowErrorDialog(string message)
        {
            var result = System.Windows.MessageBox.Show(
                $"GitHub から最新のリリース情報を取得できませんでした。\nネットワーク接続を確認してもう一度お試しください。\n\n詳細: {message}\n\nGitHub Release ページを開きますか？",
                "アップデートの確認に失敗しました",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning);

            if (result == MessageBoxResult.Yes)
            {
                Win32Helper.OpenUrl(ReleasesPageUrl);
            }
        }

        internal static string? TrimReleaseNotes(string? body)
        {
            if (string.IsNullOrWhiteSpace(body)) return null;

            var rawLines = body
                .Replace("\r\n", "\n", StringComparison.Ordinal)
                .Split('\n')
                .Select(l => l.Trim())
                .ToList();

            var cleaned = new List<string>();
            foreach (var line in rawLines)
            {
                if (string.IsNullOrEmpty(line) && (cleaned.Count == 0 || string.IsNullOrEmpty(cleaned[^1])))
                {
                    continue;
                }
                cleaned.Add(line);
                if (cleaned.Count >= 10)
                {
                    break;
                }
            }

            while (cleaned.Count > 0 && string.IsNullOrEmpty(cleaned[^1]))
            {
                cleaned.RemoveAt(cleaned.Count - 1);
            }

            if (cleaned.Count == 0) return null;

            string joined = string.Join(Environment.NewLine, cleaned);
            bool truncatedByLines = rawLines.Count > 10;
            if (joined.Length > 500)
            {
                joined = joined[..500] + "…";
            }
            else if (truncatedByLines)
            {
                joined += Environment.NewLine + "…";
            }
            return joined;
        }

        public void Dispose()
        {
            if (_isDisposed) return;
            _isDisposed = true;
            _startupDelayTimer?.Stop();
            _startupDelayTimer = null;
            StopScheduler();
        }
    }
}
