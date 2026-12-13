using System.Text.Json;
using System.Text.RegularExpressions;
using Android.Content.PM;
using AApp = Android.App.Application;

namespace FrpAndroid.Services;

public class FrpManager
{
    // 单独放置正则常量 (使用 verbatim + 双反斜杠 正确转义)
    static readonly Regex AnsiRegex = new(@"\x1B\[[0-9;]*[A-Za-z]", RegexOptions.Compiled);

    const string LegacyBootOptionsFileName = "frp_boot_opts.json";
    const int MaxProfileNameLength = 64;

    public const string FrpcTemplate = "serverAddr = \"127.0.0.1\"\nserverPort = 7000\n\n[[proxies]]\nname = \"test-tcp\"\ntype = \"tcp\"\nlocalIP = \"127.0.0.1\"\nlocalPort = 22\nremotePort = 6000\n";
    public const string FrpsTemplate = "bindPort = 7000\n";

    readonly string _appDataDir;
    System.Diagnostics.Process? _frpcProc;
    System.Diagnostics.Process? _frpsProc;
    string? _frpcRunningProfileId;
    string? _frpsRunningProfileId;

    readonly object _logLock = new();
    readonly object _settingsLock = new();
    readonly List<string> _logBuffer = new(1024);
    const int MaxLogs = 1000;
    FrpSettings _settings = new();

    public FrpManager()
    {
        _appDataDir = FileSystem.AppDataDirectory;
        Directory.CreateDirectory(_appDataDir);
        LoadSettingsWithMigration();
    }

    string GetNativeLibDir()
    {
        try
        {
            var ctx = AApp.Context;
            ApplicationInfo ai = ctx.PackageManager!.GetApplicationInfo(ctx.PackageName!, PackageInfoFlags.SharedLibraryFiles);
#pragma warning disable CA1422
            return ai.NativeLibraryDir!; // /data/app/.../lib/<abi>
#pragma warning restore CA1422
        }
        catch (Exception ex)
        {
            AddLog(FrpType.Frpc, L.T(K.ErrNativeLibDir, ex.Message));
            return _appDataDir;
        }
    }

    string GetBinaryPath(FrpType type) => Path.Combine(GetNativeLibDir(), type == FrpType.Frpc ? "libfrpc.so" : "libfrps.so");

    // ---------- 设置与迁移 ----------

    void LoadSettingsWithMigration()
    {
        _settings = FrpSettingsStore.Load();
        _settings.FrpcProfiles ??= new List<FrpProfile>();
        _settings.FrpsProfiles ??= new List<FrpProfile>();

        try
        {
            MigrateLegacyFiles();
        }
        catch (Exception ex)
        {
            AddLog(FrpType.Frpc, L.T(K.ErrMigrateConfigs, ex.Message));
        }

        EnsureSelections();
        SaveSettings();
    }

    void MigrateLegacyFiles()
    {
        var legacyFrpc = Path.Combine(_appDataDir, "frpc.toml");
        var legacyFrps = Path.Combine(_appDataDir, "frps.toml");
        var legacyBoot = Path.Combine(_appDataDir, LegacyBootOptionsFileName);

        if (_settings.FrpcProfiles.Count == 0)
        {
            var content = File.Exists(legacyFrpc) ? File.ReadAllText(legacyFrpc) : FrpcTemplate;
            var profile = new FrpProfile { Id = NewProfileId(), Name = L.T(K.DefaultProfileName) };
            WriteProfileFile(FrpType.Frpc, profile.Id, content);
            _settings.FrpcProfiles.Add(profile);
        }

        if (_settings.FrpsProfiles.Count == 0)
        {
            var content = File.Exists(legacyFrps) ? File.ReadAllText(legacyFrps) : FrpsTemplate;
            var profile = new FrpProfile { Id = NewProfileId(), Name = L.T(K.DefaultProfileName) };
            WriteProfileFile(FrpType.Frps, profile.Id, content);
            _settings.FrpsProfiles.Add(profile);
        }

        if (File.Exists(legacyBoot))
        {
            try
            {
                var dto = JsonSerializer.Deserialize<LegacyBootOptions>(File.ReadAllText(legacyBoot), FrpSettingsStore.JsonOptions);
                if (dto != null)
                {
                    _settings.AutoStartFrpc = dto.Frpc;
                    _settings.AutoStartFrps = dto.Frps;
                }
            }
            catch (Exception ex)
            {
                AddLog(FrpType.Frpc, L.T(K.ErrMigrateBoot, ex.Message));
            }
        }

        // 迁移完成后清理旧的固定配置文件, 避免出现两套状态源
        TryDeleteFile(legacyFrpc);
        TryDeleteFile(legacyFrps);
        TryDeleteFile(legacyBoot);
    }

    void EnsureSelections()
    {
        if (_settings.FrpcProfiles.All(p => p.Id != _settings.SelectedFrpcId))
        {
            _settings.SelectedFrpcId = _settings.FrpcProfiles
                .OrderBy(p => p.Name, StringComparer.Ordinal)
                .FirstOrDefault()?.Id;
        }

        if (_settings.FrpsProfiles.All(p => p.Id != _settings.SelectedFrpsId))
        {
            _settings.SelectedFrpsId = _settings.FrpsProfiles
                .OrderBy(p => p.Name, StringComparer.Ordinal)
                .FirstOrDefault()?.Id;
        }
    }

    void SaveSettings()
    {
        lock (_settingsLock)
        {
            try
            {
                // 语言设置由 LanguageService 维护, 更新提示版本由 UpdateService 维护,
                // 写入前先合并, 避免相互覆盖
                var persisted = FrpSettingsStore.Load();
                _settings.Language = persisted.Language;
                _settings.NotifiedUpdateTag = persisted.NotifiedUpdateTag;
                FrpSettingsStore.Save(_settings);
            }
            catch (Exception ex)
            {
                AddLog(FrpType.Frpc, L.T(K.ErrSaveSettings, ex.Message));
            }
        }
    }

    // ---------- 配置库 ----------

    public string GetTemplate(FrpType type) => type == FrpType.Frpc ? FrpcTemplate : FrpsTemplate;

    public IReadOnlyList<FrpProfile> GetProfiles(FrpType type)
    {
        lock (_settingsLock)
        {
            return ProfileList(type)
                .OrderBy(p => p.Name, StringComparer.Ordinal)
                .ToList();
        }
    }

    public FrpProfile? GetProfile(FrpType type, string id)
    {
        lock (_settingsLock)
        {
            return ProfileList(type).FirstOrDefault(p => p.Id == id);
        }
    }

    public FrpProfile? GetSelectedProfile(FrpType type)
    {
        lock (_settingsLock)
        {
            var list = ProfileList(type);
            var selected = list.FirstOrDefault(p => p.Id == SelectedIdOf(type));
            if (selected != null) return selected;

            selected = list.OrderBy(p => p.Name, StringComparer.Ordinal).FirstOrDefault();
            if (selected == null) return null;

            SetSelectedId(type, selected.Id);
            SaveSettings();
            return selected;
        }
    }

    public string GetSelectedProfileId(FrpType type) => GetSelectedProfile(type)?.Id ?? string.Empty;

    public (bool ok, string error) SelectProfile(FrpType type, string id)
    {
        lock (_settingsLock)
        {
            if (ProfileList(type).All(p => p.Id != id)) return (false, L.T(K.ErrProfileNotFound));

            SetSelectedId(type, id);
            SaveSettings();
            return (true, string.Empty);
        }
    }

    public string GetProfilePath(FrpType type, string id)
    {
        var folder = type == FrpType.Frpc ? "frpc" : "frps";
        return Path.Combine(_appDataDir, "configs", folder, id + ".toml");
    }

    public string ReadProfile(FrpType type, string id)
    {
        var path = GetProfilePath(type, id);
        if (!File.Exists(path)) return string.Empty;

        return File.ReadAllText(path);
    }

    public (bool ok, string error) SaveProfile(FrpType type, string id, string content)
    {
        try
        {
            WriteProfileFile(type, id, content);
            return (true, string.Empty);
        }
        catch (Exception ex)
        {
            return (false, L.T(K.ErrSaveProfile, ex.Message));
        }
    }

    public (bool ok, string error, FrpProfile? profile) CreateProfile(FrpType type, string name, string content)
    {
        lock (_settingsLock)
        {
            var clean = (name ?? string.Empty).Trim();
            var error = ValidateProfileName(type, clean, null);
            if (error != null) return (false, error, null);

            var profile = new FrpProfile { Id = NewProfileId(), Name = clean };
            try
            {
                WriteProfileFile(type, profile.Id, content ?? string.Empty);
            }
            catch (Exception ex)
            {
                return (false, L.T(K.ErrCreateProfile, ex.Message), null);
            }

            ProfileList(type).Add(profile);
            SetSelectedId(type, profile.Id);
            SaveSettings();
            return (true, string.Empty, profile);
        }
    }

    public (bool ok, string error, FrpProfile? profile) ImportProfile(FrpType type, string fileName, string content)
    {
        var baseName = Path.GetFileNameWithoutExtension(fileName ?? string.Empty).Trim();
        baseName = new string(baseName.Where(c => !char.IsControl(c)).ToArray());
        if (string.IsNullOrWhiteSpace(baseName)) baseName = L.T(K.ImportedProfileName);
        if (baseName.Length > MaxProfileNameLength) baseName = baseName[..MaxProfileNameLength];

        lock (_settingsLock)
        {
            var name = baseName;
            var index = 2;
            while (ProfileList(type).Any(p => string.Equals(p.Name, name, StringComparison.Ordinal)))
            {
                var suffix = "-" + index;
                var maxBase = MaxProfileNameLength - suffix.Length;
                var trimmedBase = baseName.Length > maxBase ? baseName[..maxBase] : baseName;
                name = trimmedBase + suffix;
                index++;
            }

            return CreateProfile(type, name, content);
        }
    }

    public (bool ok, string error) RenameProfile(FrpType type, string id, string newName)
    {
        lock (_settingsLock)
        {
            var profile = ProfileList(type).FirstOrDefault(p => p.Id == id);
            if (profile == null) return (false, L.T(K.ErrProfileNotFound));

            var clean = (newName ?? string.Empty).Trim();
            var error = ValidateProfileName(type, clean, id);
            if (error != null) return (false, error);

            profile.Name = clean;
            SaveSettings();
        }

        OnProfilesChanged?.Invoke(this, EventArgs.Empty);
        return (true, string.Empty);
    }

    public (bool ok, string error) DeleteProfile(FrpType type, string id)
    {
        lock (_settingsLock)
        {
            var profile = ProfileList(type).FirstOrDefault(p => p.Id == id);
            if (profile == null) return (false, L.T(K.ErrProfileNotFound));
            if (IsProfileRunning(type, id)) return (false, L.T(K.ErrProfileRunning));

            try
            {
                var path = GetProfilePath(type, id);
                if (File.Exists(path)) File.Delete(path);
            }
            catch (Exception ex)
            {
                return (false, L.T(K.ErrDeleteProfileFile, ex.Message));
            }

            ProfileList(type).Remove(profile);

            if (ProfileList(type).Count == 0)
            {
                var replacement = new FrpProfile { Id = NewProfileId(), Name = L.T(K.DefaultProfileName) };
                try
                {
                    WriteProfileFile(type, replacement.Id, GetTemplate(type));
                    ProfileList(type).Add(replacement);
                    SetSelectedId(type, replacement.Id);
                }
                catch (Exception ex)
                {
                    return (false, L.T(K.ErrRecreateDefault, ex.Message));
                }
            }
            else if (SelectedIdOf(type) == id)
            {
                var next = ProfileList(type)
                    .OrderBy(p => p.Name, StringComparer.Ordinal)
                    .First();
                SetSelectedId(type, next.Id);
            }

            SaveSettings();
            return (true, string.Empty);
        }
    }

    public (bool frpc, bool frps) GetAutoStartOptions()
    {
        lock (_settingsLock)
        {
            return (_settings.AutoStartFrpc, _settings.AutoStartFrps);
        }
    }

    public void SaveAutoStartOptions(bool frpc, bool frps)
    {
        lock (_settingsLock)
        {
            _settings.AutoStartFrpc = frpc;
            _settings.AutoStartFrps = frps;
            SaveSettings();
        }
    }

    public bool IsProfileRunning(FrpType type, string id)
    {
        if (!IsRunning(type)) return false;

        var runningId = type == FrpType.Frpc ? _frpcRunningProfileId : _frpsRunningProfileId;
        return runningId == id;
    }

    public string? GetRunningProfileName(FrpType type)
    {
        if (!IsRunning(type)) return null;

        var runningId = type == FrpType.Frpc ? _frpcRunningProfileId : _frpsRunningProfileId;
        if (string.IsNullOrEmpty(runningId)) return null;

        return GetProfile(type, runningId)?.Name;
    }

    // ---------- 内部工具 ----------

    List<FrpProfile> ProfileList(FrpType type)
        => type == FrpType.Frpc ? _settings.FrpcProfiles : _settings.FrpsProfiles;

    string? SelectedIdOf(FrpType type)
        => type == FrpType.Frpc ? _settings.SelectedFrpcId : _settings.SelectedFrpsId;

    void SetSelectedId(FrpType type, string? id)
    {
        if (type == FrpType.Frpc) _settings.SelectedFrpcId = id;
        else _settings.SelectedFrpsId = id;
    }

    string? ValidateProfileName(FrpType type, string name, string? excludeId)
    {
        if (string.IsNullOrWhiteSpace(name)) return L.T(K.ErrNameEmpty);
        if (name.Length > MaxProfileNameLength) return L.T(K.ErrNameTooLong, MaxProfileNameLength);

        var duplicated = ProfileList(type).Any(p =>
            p.Id != excludeId && string.Equals(p.Name, name, StringComparison.Ordinal));
        if (duplicated) return L.T(K.ErrNameExists);

        return null;
    }

    static string NewProfileId() => Guid.NewGuid().ToString("N");

    void WriteProfileFile(FrpType type, string id, string content)
    {
        var path = GetProfilePath(type, id);
        var folder = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(folder)) Directory.CreateDirectory(folder);
        File.WriteAllText(path, content ?? string.Empty);
    }

    static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path)) File.Delete(path);
        }
        catch
        {
        }
    }

    public bool IsRunning(FrpType t) => t == FrpType.Frpc ? _frpcProc is { HasExited: false } : _frpsProc is { HasExited: false };

    public Task<(bool ok, string message)> StartFrpcAsync()
    {
        if (IsRunning(FrpType.Frpc)) return Task.FromResult((true, L.T(K.AlreadyRunning, "frpc")));

        var profile = GetSelectedProfile(FrpType.Frpc);
        if (profile == null) return Task.FromResult((false, L.T(K.NoProfileAvailable)));

        var cfg = GetProfilePath(FrpType.Frpc, profile.Id);
        var bin = GetBinaryPath(FrpType.Frpc);
        _frpcProc = StartProcess(bin, cfg, FrpType.Frpc, out var msg);
        var ok = _frpcProc != null;
        if (ok) _frpcRunningProfileId = profile.Id;
        OnStateChanged?.Invoke(this, new FrpStateEvent(FrpType.Frpc, ok, msg));
        return Task.FromResult((ok, msg));
    }

    public Task<(bool ok, string message)> StartFrpsAsync()
    {
        if (IsRunning(FrpType.Frps)) return Task.FromResult((true, L.T(K.AlreadyRunning, "frps")));

        var profile = GetSelectedProfile(FrpType.Frps);
        if (profile == null) return Task.FromResult((false, L.T(K.NoProfileAvailable)));

        var cfg = GetProfilePath(FrpType.Frps, profile.Id);
        var bin = GetBinaryPath(FrpType.Frps);
        _frpsProc = StartProcess(bin, cfg, FrpType.Frps, out var msg);
        var ok = _frpsProc != null;
        if (ok) _frpsRunningProfileId = profile.Id;
        OnStateChanged?.Invoke(this, new FrpStateEvent(FrpType.Frps, ok, msg));
        return Task.FromResult((ok, msg));
    }

    System.Diagnostics.Process? StartProcess(string binaryPath, string configPath, FrpType type, out string message)
    {
        try
        {
            if (!File.Exists(binaryPath))
            {
                message = L.T(K.ErrBinaryMissing, binaryPath);
                return null;
            }
            if (!File.Exists(configPath))
            {
                message = L.T(K.ErrConfigMissing, configPath);
                return null;
            }
            try { Java.Lang.Runtime.GetRuntime().Exec(new[]{"/system/bin/chmod","755", binaryPath}); } catch { }
            var psi = new System.Diagnostics.ProcessStartInfo
            {
                FileName = binaryPath,
                Arguments = "-c \"" + configPath + "\"",
                WorkingDirectory = _appDataDir,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            var proc = System.Diagnostics.Process.Start(psi);
            if (proc == null)
            {
                message = L.T(K.ErrStartFailed);
                return null;
            }
            _ = Task.Run(()=>PumpLogsAsync(proc, type));
            message = L.T(K.StartOk);
            return proc;
        }
        catch (Exception ex)
        {
            message = ex.Message.Contains("ermission") ? L.T(K.ErrPermission, ex.Message) : L.T(K.ErrStartException, ex.Message);
            return null;
        }
    }

    async Task PumpLogsAsync(System.Diagnostics.Process proc, FrpType type)
    {
        try
        {
            while(!proc.HasExited)
            {
                var line = await proc.StandardOutput.ReadLineAsync();
                if (line == null) break; AddLog(type, line);
            }
            string? err; while((err = await proc.StandardError.ReadLineAsync())!=null) AddLog(type, err);
        }
        catch (Exception ex)
        {
            AddLog(type, L.T(K.ErrLogCapture, ex.Message));
        }
        finally
        {
            OnStateChanged?.Invoke(this, new FrpStateEvent(type, false, L.T(K.Exited)));
        }
    }

    public bool StopFrpc() => Stop(ref _frpcProc, FrpType.Frpc);
    public bool StopFrps() => Stop(ref _frpsProc, FrpType.Frps);

    bool Stop(ref System.Diagnostics.Process? p, FrpType type)
    {
        try
        {
            if (p is null) return false;
            if (!p.HasExited)
            {
                p.Kill();
                p.WaitForExit(2000);
            }
            p.Dispose();
            p = null;
            AddLog(type, L.T(K.StoppedState));
            OnStateChanged?.Invoke(this, new FrpStateEvent(type, false, L.T(K.StoppedState)));
            return true;
        }
        catch (Exception ex)
        {
            var msg = L.T(K.ErrStopException, ex.Message);
            AddLog(type, msg);
            OnStateChanged?.Invoke(this, new FrpStateEvent(type, false, msg));
            return false;
        }
    }

    void AddLog(FrpType type, string raw)
    {
        var cleaned = Sanitize(raw);
        lock(_logLock)
        {
            _logBuffer.Add($"[{DateTime.Now:HH:mm:ss}] [{type}] {cleaned}");
            if (_logBuffer.Count>MaxLogs) _logBuffer.RemoveRange(0,_logBuffer.Count-MaxLogs);
        }
        OnLog?.Invoke(this,new FrpLogEvent(type, cleaned));
    }

    static string Sanitize(string s)
    {
        if (string.IsNullOrEmpty(s)) return s;
        var noAnsi = AnsiRegex.Replace(s, string.Empty);
        var filtered = new string(noAnsi.Where(c => !char.IsControl(c) || c=='\n' || c=='\r' || c=='\t').ToArray());
        return filtered.TrimEnd('\r');
    }

    public IReadOnlyList<string> GetLogs(){ lock(_logLock) return _logBuffer.ToList(); }

    public event EventHandler<FrpLogEvent>? OnLog;
    public event EventHandler<FrpStateEvent>? OnStateChanged;
    public event EventHandler? OnProfilesChanged;
}

public enum FrpType { Frpc, Frps }
public class FrpLogEvent{ public FrpType Type {get;} public string Message {get;} public FrpLogEvent(FrpType t,string m){Type=t;Message=m;} }
public class FrpStateEvent{ public FrpType Type{get;} public bool Running{get;} public string? Info{get;} public FrpStateEvent(FrpType type,bool running,string? info){Type=type;Running=running;Info=info;} }

class LegacyBootOptions
{
    public bool Frpc { get; set; }
    public bool Frps { get; set; }
}
