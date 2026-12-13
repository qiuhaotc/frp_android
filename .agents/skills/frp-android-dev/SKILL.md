---
name: frp-android-dev
description: "Use when developing the frp_android repository: a MAUI Blazor Android app that runs bundled frpc/frps binaries, with a profile library, shared settings, foreground service, and APK publishing. Covers architecture, profile switching semantics, settings migration, build/release commands, and known pitfalls. Do not use for general MAUI, Blazor, or C# questions unrelated to this repo."
---

# frp_android Development Guide

## Current state

- Android-only MAUI Blazor hybrid app (`net10.0-android`); runs `libfrpc.so` / `libfrps.so` from the native library directory.
- Profile library and switching are already implemented; do not rebuild them.
- Chinese/English switching is already implemented; see the `maui-blazor-ui` skill before touching UI text.

## Key files

| Area | File |
| --- | --- |
| Main UI page | `src/Components/Pages/Frp.razor` |
| Layout / nav | `src/Components/Layout/` |
| Core process + profile manager | `src/Services/FrpManager.cs` |
| Settings store | `src/Services/FrpSettings.cs` (`FrpSettingsStore`, `frp_settings.json`) |
| Localization | `src/Services/Localization.cs` (`K`, `L.T`, `LanguageService`) |
| Android foreground service | `src/Platforms/Android/FrpForegroundService.cs` |
| Activity / auto-start | `src/Platforms/Android/MainActivity.cs` |
| DI setup | `src/MauiProgram.cs` |
| Binary fetch + publish | `build/Get-FrpBinaries.ps1`, `src/Publish-Android.ps1` |

## Build and verify

```powershell
cd src
dotnet build FrpAndroid.csproj -f net10.0-android
```

- The build runs `build/Get-FrpBinaries.ps1` before compiling and caches binaries under `src/obj/frp/<version>/<abi>/`.
- Pre-existing warnings: CA1416, obsolete `MauiApplication.Services`, nullable `Build()`. Do not treat them as regressions.
- Release (the script already passes the AOT flag):

```powershell
./Publish-Android.ps1 -PackageFormat apk
```

  Default AOT fails on this machine with `The specified response file can not be read`; use `-p:RunAOTCompilation=false`. This is a toolchain issue, not a code issue.
- Outputs: `src/bin/<Configuration>/net10.0-android/publish/*.apk` or `*.aab`.
- Release uses an assembly store; verify packaged resources by scanning `lib/<abi>/libassembly-store.so` for `zh-Hans/FrpAndroid.resources.dll`.
- `adb` is not on PATH here; device smoke tests are manual.

## Profile library invariants

- One profile per file: `AppData/configs/frpc/<guid>.toml` and `AppData/configs/frps/<guid>.toml`. IDs are GUIDs (`N` format); display names live in settings, so rename never touches files.
- Start passes `-c "<profile path>"` directly. Do not reintroduce fixed `frpc.toml` / `frps.toml`.
- `FrpManager` construction migrates legacy files: old configs become the default profile, `frp_boot_opts.json` merges into settings, then the legacy files are deleted.
- Missing selected profile falls back to the first name-sorted profile; deleting the last profile recreates a default one.
- Names are trimmed, unique per type, max 64 chars; import collisions get a numeric suffix.
- User-driven dropdown change = switch; if that process is running, stop -> switch -> restart only the process that was running.
- Programmatic selection (new / save-as / import) never restarts a running process.
- Save writes the file only; if that profile is running, log "restart to apply" instead of restarting.
- Deleting a running profile is refused.
- Unsaved editor changes require confirmation before new / load / switch / delete-current.
- Footer contract: `[New] [Save] [Actions v] [Start] [Stop]`; the actions select has a placeholder and resets after executing.

## Settings rules

- Single state file: `AppData/frp_settings.json` via `FrpSettingsStore.Load()/Save()`. Do not add another JSON file.
- Always load-modify-save. Never construct a fresh `FrpSettings` and save it, or other fields are lost.
- `Language` is owned by `LanguageService`; `FrpManager.SaveSettings()` re-reads it before writing. Copy this merge pattern for new fields.
- `MainActivity` and auto-start read the same store; keep one source of truth.

## Pitfalls

- Do not add a second settings or config source.
- Do not auto-restart on save or on programmatic selection.
- Keep the `-c` path quoted; `chmod 755` on the binary is already handled in `FrpManager.StartProcess`.
- Run builds from `src`, otherwise the binary fetch path is wrong.
