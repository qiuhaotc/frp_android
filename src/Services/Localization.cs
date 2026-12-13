using System.Globalization;
using System.Resources;

namespace FrpAndroid.Services;

public enum AppLanguage
{
    System,
    Chinese,
    English
}

// 资源 key 收口, 避免调用处拼写错误
public static class K
{
    public const string Title = "Title";
    public const string About = "About";
    public const string ProjectHome = "ProjectHome";
    public const string OK = "OK";
    public const string Cancel = "Cancel";
    public const string Save = "Save";
    public const string New = "New";
    public const string Load = "Load";
    public const string SaveAs = "SaveAs";
    public const string Rename = "Rename";
    public const string Delete = "Delete";
    public const string Import = "Import";
    public const string Start = "Start";
    public const string Stop = "Stop";
    public const string Refresh = "Refresh";
    public const string ClearView = "ClearView";
    public const string Actions = "Actions";
    public const string BootAutoFrpc = "BootAutoFrpc";
    public const string BootAutoFrps = "BootAutoFrps";
    public const string SaveBoot = "SaveBoot";
    public const string ForegroundRun = "ForegroundRun";
    public const string ForegroundHint = "ForegroundHint";
    public const string FrpcConfig = "FrpcConfig";
    public const string FrpsConfig = "FrpsConfig";
    public const string NotRunning = "NotRunning";
    public const string Running = "Running";
    public const string RunningProfile = "RunningProfile";
    public const string LiveLogs = "LiveLogs";
    public const string NoLogs = "NoLogs";
    public const string ProfileNamePlaceholder = "ProfileNamePlaceholder";
    public const string EnterProfileName = "EnterProfileName";
    public const string NewProfile = "NewProfile";
    public const string RenameProfile = "RenameProfile";
    public const string DeleteProfile = "DeleteProfile";
    public const string DeleteProfileConfirm = "DeleteProfileConfirm";
    public const string DiscardTitle = "DiscardTitle";
    public const string DiscardMessage = "DiscardMessage";
    public const string PickTomlTitle = "PickTomlTitle";
    public const string LogBootSaved = "LogBootSaved";
    public const string LogForegroundRequested = "LogForegroundRequested";
    public const string LogSwitched = "LogSwitched";
    public const string LogRestarted = "LogRestarted";
    public const string LogReloaded = "LogReloaded";
    public const string LogSaved = "LogSaved";
    public const string LogSavedAs = "LogSavedAs";
    public const string LogCreated = "LogCreated";
    public const string LogRenamed = "LogRenamed";
    public const string LogDeleted = "LogDeleted";
    public const string LogRunningUsesOld = "LogRunningUsesOld";
    public const string LogRestartToApply = "LogRestartToApply";
    public const string LogUnsavedBeforeStart = "LogUnsavedBeforeStart";
    public const string LogStopped = "LogStopped";
    public const string ErrOnlyToml = "ErrOnlyToml";
    public const string ErrFileTooLarge = "ErrFileTooLarge";
    public const string ErrTomlInvalid = "ErrTomlInvalid";
    public const string LogImported = "LogImported";
    public const string ErrImportFailed = "ErrImportFailed";
    public const string ErrImportUnsupported = "ErrImportUnsupported";
    public const string NoProfileAvailable = "NoProfileAvailable";
    public const string ErrProfileNotFound = "ErrProfileNotFound";
    public const string ErrSaveProfile = "ErrSaveProfile";
    public const string ErrCreateProfile = "ErrCreateProfile";
    public const string ErrNameEmpty = "ErrNameEmpty";
    public const string ErrNameTooLong = "ErrNameTooLong";
    public const string ErrNameExists = "ErrNameExists";
    public const string ErrProfileRunning = "ErrProfileRunning";
    public const string ErrDeleteProfileFile = "ErrDeleteProfileFile";
    public const string ErrRecreateDefault = "ErrRecreateDefault";
    public const string AlreadyRunning = "AlreadyRunning";
    public const string ErrBinaryMissing = "ErrBinaryMissing";
    public const string ErrConfigMissing = "ErrConfigMissing";
    public const string ErrStartFailed = "ErrStartFailed";
    public const string ErrPermission = "ErrPermission";
    public const string ErrStartException = "ErrStartException";
    public const string StartOk = "StartOk";
    public const string ErrLogCapture = "ErrLogCapture";
    public const string Exited = "Exited";
    public const string StoppedState = "StoppedState";
    public const string ErrStopException = "ErrStopException";
    public const string DefaultProfileName = "DefaultProfileName";
    public const string ImportedProfileName = "ImportedProfileName";
    public const string ErrNativeLibDir = "ErrNativeLibDir";
    public const string ErrMigrateConfigs = "ErrMigrateConfigs";
    public const string ErrMigrateBoot = "ErrMigrateBoot";
    public const string ErrSaveSettings = "ErrSaveSettings";
    public const string ChannelName = "ChannelName";
    public const string ChannelDescription = "ChannelDescription";
    public const string NotificationTitle = "NotificationTitle";
    public const string Initializing = "Initializing";
    public const string StatusOff = "StatusOff";
    public const string StatusOn = "StatusOn";
    public const string FollowSystem = "FollowSystem";
    public const string NewVersionAvailable = "NewVersionAvailable";
    public const string View = "View";
    public const string Dismiss = "Dismiss";
    public const string CurrentVersion = "CurrentVersion";
    public const string LatestVersion = "LatestVersion";
    public const string CheckForUpdates = "CheckForUpdates";
    public const string Checking = "Checking";
    public const string UpToDate = "UpToDate";
    public const string ReleasedOn = "ReleasedOn";
    public const string OpenDownloadPage = "OpenDownloadPage";
    public const string UpdateCheckFailed = "UpdateCheckFailed";
    public const string NotCheckedYet = "NotCheckedYet";
    public const string ReleaseNotes = "ReleaseNotes";
}

// 统一的取词入口; Blazor 与 Android 原生层共用
public static class L
{
    static readonly ResourceManager Rm = new("FrpAndroid.Resources.Strings", typeof(L).Assembly);

    public static CultureInfo Culture
        => LanguageService.Instance?.EffectiveCulture ?? CultureInfo.GetCultureInfo("en");

    public static string T(string key)
        => Rm.GetString(key, Culture) ?? key;

    public static string T(string key, params object?[] args)
        => string.Format(Culture, Rm.GetString(key, Culture) ?? key, args);
}

public sealed class LanguageService
{
    public static LanguageService? Instance { get; private set; }

    // 语言切换后通知所有已订阅界面重渲染
    public static event Action? Changed;

    static readonly CultureInfo ZhCulture = CultureInfo.GetCultureInfo("zh-Hans");
    static readonly CultureInfo EnCulture = CultureInfo.GetCultureInfo("en");

    AppLanguage setting;
    CultureInfo effective;

    public LanguageService()
    {
        Instance = this;
        setting = ParseSetting(FrpSettingsStore.Load().Language);
        effective = Resolve(setting);
    }

    public AppLanguage Setting => setting;

    public CultureInfo EffectiveCulture => effective;

    public bool IsChinese => effective.Name.StartsWith("zh", StringComparison.OrdinalIgnoreCase);

    // 供切换器展示: 跟随系统时括号里的实际语言
    public string EffectiveName => IsChinese ? "简体中文" : "English";

    public string SettingValue => ToSettingValue(setting);

    public void SetLanguage(string? value)
        => SetLanguage(ParseSetting(value));

    public void SetLanguage(AppLanguage language)
    {
        setting = language;
        SaveSetting();
        Apply(Resolve(language));
    }

    // 跟随系统时在回到前台后重新探测系统语言
    public void RefreshSystemLanguage()
    {
        if (setting != AppLanguage.System) return;

        Apply(ResolveSystem());
    }

    void Apply(CultureInfo culture)
    {
        if (string.Equals(effective.Name, culture.Name, StringComparison.OrdinalIgnoreCase)) return;

        effective = culture;
        Changed?.Invoke();
    }

    void SaveSetting()
    {
        try
        {
            var settings = FrpSettingsStore.Load();
            settings.Language = SettingValue;
            FrpSettingsStore.Save(settings);
        }
        catch
        {
            // 保存失败不影响当前会话
        }
    }

    static string ToSettingValue(AppLanguage language)
    {
        if (language == AppLanguage.Chinese) return "zh";
        if (language == AppLanguage.English) return "en";

        return "system";
    }

    static AppLanguage ParseSetting(string? value)
    {
        if (string.Equals(value, "zh", StringComparison.OrdinalIgnoreCase)) return AppLanguage.Chinese;
        if (string.Equals(value, "en", StringComparison.OrdinalIgnoreCase)) return AppLanguage.English;

        return AppLanguage.System;
    }

    static CultureInfo Resolve(AppLanguage language)
    {
        if (language == AppLanguage.Chinese) return ZhCulture;
        if (language == AppLanguage.English) return EnCulture;

        return ResolveSystem();
    }

    // 所有 zh* 变体(含 zh-Hant)统一映射到简体中文, 其余非英文系统回退英文
    static CultureInfo ResolveSystem()
        => SystemLanguageCode().StartsWith("zh", StringComparison.OrdinalIgnoreCase) ? ZhCulture : EnCulture;

    static string SystemLanguageCode()
    {
#if ANDROID
        try
        {
            var locales = global::Android.App.Application.Context.Resources?.Configuration?.Locales;
            var locale = locales?.Get(0) ?? Java.Util.Locale.Default;
            return locale?.Language ?? "en";
        }
        catch
        {
            return Java.Util.Locale.Default?.Language ?? "en";
        }
#else
        return CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
#endif
    }
}
