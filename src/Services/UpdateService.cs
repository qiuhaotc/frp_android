using System.Globalization;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Maui.ApplicationModel;

namespace FrpAndroid.Services;

public sealed record AppReleaseInfo(
    string Tag,
    string? AppVersion,
    long? VersionCode,
    DateTimeOffset? PublishedAt,
    string ReleaseUrl,
    string? Body);

// 检查 GitHub 最新 Release; 失败时静默处理, 只有冷启动自动检查失败才弹 Toast
public sealed class UpdateService
{
    const string LatestReleaseApi = "https://api.github.com/repos/qiuhaotc/frp_android/releases/latest";
    const string LatestReleaseUrl = "https://github.com/qiuhaotc/frp_android/releases/latest";
    const string ProvenanceAssetName = "frp-binaries.json";
    const string UserAgent = "FrpAndroid";

    static readonly Regex TagVersionPattern = new(
        @"^v(?<version>\d+(?:\.\d+){1,3})(?:-|$)",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    static readonly Regex HtmlCommentPattern = new(
        @"<!--.*?-->",
        RegexOptions.Compiled | RegexOptions.Singleline);

    static readonly HttpClient Http = CreateHttpClient();

    readonly object _gate = new();
    bool _autoCheckStarted;
    bool _checking;
    bool _checkFailed;
    bool _hasUpdate;
    AppReleaseInfo? _latest;
    string? _bannerTag;

    public event Action? Changed;

    public AppReleaseInfo? Latest
    {
        get { lock (_gate) return _latest; }
    }

    public bool IsChecking
    {
        get { lock (_gate) return _checking; }
    }

    public bool CheckFailed
    {
        get { lock (_gate) return _checkFailed; }
    }

    public bool HasUpdate
    {
        get { lock (_gate) return _hasUpdate; }
    }

    public bool ShowBanner
    {
        get { lock (_gate) return _hasUpdate && _bannerTag is not null; }
    }

    public string InstalledVersion
        => $"{AppInfo.Current.VersionString} ({AppInfo.Current.BuildString})";

    // 冷启动时调用; DEBUG 构建不自动请求, 避免开发包 versionCode=1 一直提示
    public void EnsureAutoCheck()
    {
        lock (_gate)
        {
            if (_autoCheckStarted) return;
            _autoCheckStarted = true;
        }

#if !DEBUG
        _ = RunCheckAsync(manual: false);
#endif
    }

    public Task CheckManuallyAsync() => RunCheckAsync(manual: true);

    public void DismissBanner()
    {
        lock (_gate)
        {
            if (_bannerTag is null) return;
            _bannerTag = null;
        }

        RaiseChanged();
    }

    async Task RunCheckAsync(bool manual)
    {
        lock (_gate)
        {
            if (_checking) return;
            _checking = true;
            _checkFailed = false;
        }

        RaiseChanged();

        AppReleaseInfo? release = null;
        try
        {
            release = await FetchLatestReleaseAsync().ConfigureAwait(false);
        }
        catch
        {
            release = null;
        }

        string? notifiedTag = null;
        lock (_gate)
        {
            _checking = false;
            _checkFailed = release is null;

            if (release is not null)
            {
                _latest = release;
                _hasUpdate = IsNewerThanInstalled(release);

                if (!_hasUpdate)
                {
                    _bannerTag = null;
                }
                else
                {
                    var storedTag = FrpSettingsStore.Load().NotifiedUpdateTag;
                    if (!string.Equals(storedTag, release.Tag, StringComparison.Ordinal))
                    {
                        _bannerTag = release.Tag;
                        notifiedTag = release.Tag;
                    }
                }
            }
        }

        if (notifiedTag is not null)
            SaveNotifiedTag(notifiedTag);

        // 手动检查失败由关于页展示文案; 自动检查失败没有其他反馈, 用 Toast 提示
        if (release is null && !manual)
            ShowToast(L.T(K.UpdateCheckFailed));

        RaiseChanged();
    }

    // 以 versionCode 为主: frp-only Release 也会递增 versionCode,
    // 因此 v2.0.1 -> v2.0.1-frp0.71.1 同样会被识别为升级;
    // 版本名比较仅在 frp-binaries.json 缺失时兜底
    static bool IsNewerThanInstalled(AppReleaseInfo release)
    {
        if (release.VersionCode is { } remoteCode &&
            long.TryParse(AppInfo.Current.BuildString, NumberStyles.Integer, CultureInfo.InvariantCulture, out var installedCode))
        {
            return remoteCode > installedCode;
        }

        if (release.AppVersion is not null &&
            Version.TryParse(release.AppVersion, out var remoteVersion) &&
            Version.TryParse(AppInfo.Current.VersionString, out var installedVersion))
        {
            return remoteVersion > installedVersion;
        }

        return false;
    }

    static async Task<AppReleaseInfo?> FetchLatestReleaseAsync()
    {
        using var response = await Http.GetAsync(LatestReleaseApi).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();

        var json = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;

        var tag = root.TryGetProperty("tag_name", out var tagElement) ? tagElement.GetString() : null;
        if (string.IsNullOrWhiteSpace(tag)) return null;

        var releaseUrl = root.TryGetProperty("html_url", out var urlElement) &&
                         !string.IsNullOrWhiteSpace(urlElement.GetString())
            ? urlElement.GetString()!
            : LatestReleaseUrl;

        DateTimeOffset? publishedAt = null;
        if (root.TryGetProperty("published_at", out var publishedElement) &&
            DateTimeOffset.TryParse(
                publishedElement.GetString(),
                CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
                out var parsedPublished))
        {
            publishedAt = parsedPublished;
        }

        var body = CleanReleaseBody(
            root.TryGetProperty("body", out var bodyElement) ? bodyElement.GetString() : null);

        string? provenanceUrl = null;
        if (root.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
        {
            foreach (var asset in assets.EnumerateArray())
            {
                if (asset.TryGetProperty("name", out var nameElement) &&
                    string.Equals(nameElement.GetString(), ProvenanceAssetName, StringComparison.Ordinal) &&
                    asset.TryGetProperty("browser_download_url", out var downloadElement))
                {
                    provenanceUrl = downloadElement.GetString();
                    break;
                }
            }
        }

        long? versionCode = null;
        if (!string.IsNullOrWhiteSpace(provenanceUrl))
        {
            try
            {
                versionCode = await FetchVersionCodeAsync(provenanceUrl).ConfigureAwait(false);
            }
            catch
            {
                // frp-binaries.json 只是版本号增强, 失败时退回版本名比较
            }
        }

        return new AppReleaseInfo(tag!, ParseAppVersion(tag!), versionCode, publishedAt, releaseUrl, body);
    }

    static string? CleanReleaseBody(string? body)
    {
        if (string.IsNullOrWhiteSpace(body)) return null;

        var cleaned = HtmlCommentPattern.Replace(body, string.Empty).Trim();
        return cleaned.Length == 0 ? null : cleaned;
    }

    static async Task<long?> FetchVersionCodeAsync(string url)
    {
        using var response = await Http.GetAsync(url).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();

        var json = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
        using var document = JsonDocument.Parse(json);

        return document.RootElement.TryGetProperty("applicationVersion", out var versionElement) &&
               versionElement.TryGetInt64(out var versionCode)
            ? versionCode
            : null;
    }

    static string? ParseAppVersion(string tag)
    {
        var match = TagVersionPattern.Match(tag);
        return match.Success ? match.Groups["version"].Value : null;
    }

    static void SaveNotifiedTag(string tag)
    {
        try
        {
            var settings = FrpSettingsStore.Load();
            settings.NotifiedUpdateTag = tag;
            FrpSettingsStore.Save(settings);
        }
        catch
        {
            // 保存失败最多导致下次重复提示一次
        }
    }

    static void ShowToast(string message)
    {
#if ANDROID
        MainThread.BeginInvokeOnMainThread(() =>
        {
            try
            {
                var context = global::Android.App.Application.Context;
                global::Android.Widget.Toast.MakeText(context, message, global::Android.Widget.ToastLength.Short)?.Show();
            }
            catch
            {
                // Toast 仅用于提示, 失败不影响功能
            }
        });
#endif
    }

    void RaiseChanged() => Changed?.Invoke();

    static HttpClient CreateHttpClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd(UserAgent);
        client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return client;
    }
}
