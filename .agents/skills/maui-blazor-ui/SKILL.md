---
name: maui-blazor-ui
description: "Use when changing UI text, localization, language switching, or responsive layout in the frp_android MAUI Blazor app. Covers the resx + L.T string workflow, LanguageService subscriptions, Android notification text, and one-line card layouts. Do not use for general Blazor, Bootstrap, or CSS questions outside this repo."
---

# MAUI Blazor UI in frp_android

The UI is Blazor Hybrid with Bootstrap, primary target Android phones. Two recurring problem areas: localization and keeping controls on one line in both languages.

## Localization architecture

- `src/Resources/Strings.resx` = neutral English (fallback); `src/Resources/Strings.zh-Hans.resx` = Chinese. Resource base name is `FrpAndroid.Resources.Strings`.
- Keys are constants in `K` (`src/Services/Localization.cs`). Never pass raw string literals as keys.
- Use `L.T(K.Key)` and `L.T(K.Key, args)`. Blazor and Android native code share the same entry point.
- `LanguageService` is a singleton created in `MauiProgram` before `FrpManager`; it resolves `system` / `zh` / `en` to an explicit `CultureInfo` and raises the static `Changed` event.
- `system`: every `zh*` locale (including `zh-Hant`) maps to Simplified Chinese; all others fall back to English.
- Language is persisted as the `Language` field in `frp_settings.json`; `MainActivity.OnResume` re-detects the system language in `system` mode.
- Android notification channel names are immutable after first creation; notification title/status text do follow the current language. Historical logs are not retranslated.

## Adding a string

1. Add a constant to `K`.
2. Add the same key to both resx files (English in neutral, Chinese in `zh-Hans`).
3. Replace the literal with `L.T(K.TheKey)`; use format arguments for dynamic values.
4. Rebuild and confirm the `zh-Hans` satellite assembly is produced.

## Lifecycle pitfall

- Any component subscribing to `LanguageService.Changed` must declare `@implements IDisposable` and unsubscribe in `Dispose`. Without the interface, `Dispose` is never called (this bug existed in `Frp.razor`).
- Refresh from the event with `InvokeAsync(StateHasChanged)`.

## Startup ordering pitfall

- `LanguageService` must exist before `FrpManager` is constructed, because manager messages are localized at creation time. Keep its DI registration first in `MauiProgram`.

## No-wrap layout rules

Goal: control groups stay on one line in both languages without clipping the card.

- Wrap tight pairs (button + hint) in `d-flex align-items-center gap-2 text-nowrap`; the group may wrap as a whole, but never splits internally.
- Put `text-truncate` and `min-width:0` on the flexible text so narrow screens show an ellipsis instead of wrapping.
- Card headers: no `flex-wrap`; title uses `text-nowrap flex-shrink-0`; badge uses `text-truncate` + `min-width:0`; only the config select shrinks (`max-width:180px; min-width:0`).
- Keep English labels short (`Keep alive`, `Background & notification access`). Long translations break phone layouts, not the CSS.
- Reference implementation: the top card and the two profile card headers in `Frp.razor`.

## Checklist

- [ ] New text is in both resx files and referenced through `K`.
- [ ] Event subscribers implement `IDisposable` and unsubscribe.
- [ ] Language switch re-renders immediately without restarting services.
- [ ] Both languages checked at phone width; no unintended wrapping.
- [ ] Build passes with only the known pre-existing warnings.
