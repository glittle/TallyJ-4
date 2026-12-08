# Shared i18n for a .NET backend + Vue frontend

A reusable pattern from [TallyJ v4](https://github.com/glittle/TallyJ-4): one JSON catalog, used by Vue and ASP.NET Core. No `.resx`, no duplicated string tables.

This is the architecture TallyJ actually ships, plus the few traps you should not copy blindly.

---

## The idea

Keep **one source of truth**: flat JSON files next to the Vue app.

- Vue-i18n loads them (nested at runtime).
- The API reads the **same folder** from disk via `IStringLocalizer`.
- The browser sends `Accept-Language` on every request so server-side strings match the UI.

You are not “sharing resources” by copying files into the C# project. You are pointing the API at the frontend locale directory.

```
frontend/src/locales/
  en/auth.json          ← edit here
  en/common.json
  fr/auth.json          ← translators; not English placeholders
  bundled/              ← generated; gitignored; frontend prod only
backend/appsettings.json
  Localization:ResourcesPath = "../frontend/src/locales"
```

---

## File format: flat dotted keys, rich leaves

Keys stay flat dotted strings. Each message leaf is `{ t, s, w }`, not a bare string and not a nested message tree:

```json
{
  "common.appTitle": {
    "t": "TallyJ v4",
    "s": "source",
    "w": "2026-09-23T17:00:00Z"
  },
  "auth.errors.invalidCredentials": {
    "t": "Invalid email or password",
    "s": "source",
    "w": "2026-09-23T17:00:00Z"
  }
}
```

`t` is the text. `s` is `source` for English (and for string leaves in a root shared file such as `common.json`). Other locales use `ai`, `human`, or `approved`. `w` is when that text was last set (ISO-8601 UTC). See `docs/i18n-rich-entries-upgrade.md` for the AI overwrite rules.

Why flat keys:

- The C# localizer looks up `"auth.errors.invalidCredentials"` as a key and returns `t`. It does not deserialize the file as `Dictionary<string, string>`.
- Vue-i18n wants nested objects of strings, so the frontend unwraps each leaf to `t`, then runs `flatToNested()` (split on `.`) before `createI18n`.
- A key cannot be both a leaf and a parent prefix. `people.notifyWhatsApp` as a button label plus `people.notifyWhatsApp.textNotSet` as an error makes `flatToNested` throw. Use a sibling leaf (`people.notifyWhatsAppSend`) or a different parent.

If you store nested JSON (`{ "auth": { "errors": { ... } } }`), the C# localizer will not find keys. If you store only nested Vue files, you have two catalogs again. Production `bundled/{lang}.json` is the unwrapped text catalog (no `s` / `w`). Do not point the API at that bundle.

Group files by area (`auth.json`, `tally.json`, `errors.json`). Merge all `*.json` in a locale folder into one catalog. Duplicate keys: first wins; log a warning.

---

## Two ways to use a key

Pick one per string. Mixing them on the same key is how you get double-translation or untranslated keys in the UI.

### 1. Server looks up the JSON (auth errors, emails, TOTP issuer, report section titles)

```csharp
return (false, _localizer["auth.errors.invalidCredentials"], null);
```

Use this when the **API must emit a human string**: login failure, password-reset email, authenticator issuer name, a heading written into a generated document.

### 2. Server returns the key; Vue translates (most UI)

```csharp
public const string BallotsNeedReview = "elections.stageChangeError.ballotsNeedReview";
```

```ts
t(dto.messageKey, dto.parameters)
```

Use this when the client already has vue-i18n. The API stays language-agnostic. Pass interpolation values as a dictionary (or a small `|count=3` suffix if you must keep a single string).

TallyJ uses (1) for auth and tally section labels, and (2) for election-stage errors, import warnings, and tally progress. (2) is the default for new UI.

---

## Frontend (Vue 3 + vue-i18n)

- `legacy: false`, `fallbackLocale: "en"`, `$t()` / `useI18n().t()` / `<i18n-t>`.
- English loaded eagerly; other locales lazy.
- Preferred language: `localStorage`, else `navigator.languages`, else `en`.
- Every API call sets `Accept-Language` from the current locale.
- Production build **merges** per-locale JSON files into `locales/bundled/{lang}.json` (one chunk per language) **after unwrapping** to text. Dev loads the per-file sources and unwraps at runtime. Never edit `bundled/`.
- RTL: `:lang(ar), :lang(fa) { direction: rtl }`.

Adding a string:

1. Add it **only** under `locales/en/<area>.json` as `{ "t": "...", "s": "source", "w": "<now, ISO-8601 UTC>" }`.
2. Use `$t('area.foo')` or `t('area.foo', { name })`.
3. Do not paste English into `fr/`, `es/`, … as a placeholder. Empty/missing is better: it is obvious what still needs translation.

---

## Backend (ASP.NET Core, no .resx)

A small custom `IStringLocalizer` stack reads `{ResourcesPath}/{culture}/*.json`, merges, and caches. Publish copies `frontend/src/locales/<lang>/*.json` to `locales/<lang>/` beside the app (`CopyToPublishDirectory` on the backend project). The loader uses that `locales` folder first (beside the content root, then beside the application base), then the configured dev path. A missing culture directory is skipped with a debug log so a host with no catalog still starts. A key missing from the requested culture falls back to the default culture. An empty `SupportedCultures` list means every culture folder in the catalog.

```json
"Localization": {
  "ResourcesPath": "../frontend/src/locales",
  "DefaultCulture": "en"
}
```

Leave `SupportedCultures` empty. TallyJ then uses every culture folder in the catalog, so `Accept-Language` follows the files that were published. Set the array only when the host should accept a shorter list than the folders on disk.

Wire-up:

- `Configure<JsonLocalizationOptions>(configuration.GetSection("Localization"))`
- `services.AddJsonLocalization()`
- `app.UseRequestLocalization(...)` from those options

Notes that matter if you copy this:

- `IStringLocalizer<T>` is a **global catalog**. The type argument is unused (not per-class `.resx`).
- Missing key: try the default culture, then return the key with `ResourceNotFound = true`. TallyJ does that in `JsonLocalizationProvider`, so a Persian request for a key that exists only in English returns the English text instead of the key.
- An empty `SupportedCultures` list is intentional. `SupportedCultureResolver` fills it from the catalog folders before `UseRequestLocalization`. A non-empty list is used as given and is not replaced by the folders.
- The API host must **actually have that folder**. TallyJ copies it on `dotnet publish` to `locales/<lang>/` and does not copy it into the build output, so `dotnet run` keeps reading the dev tree. A relative `../frontend/src/locales` works on a laptop; it will not exist in a published API zip unless that copy step is there.

Root `locales/common.json` (language names, feature flags) is frontend-only. The backend only reads `{lang}/*.json`.

---

## Interpolation: do not mix placeholders

| Side | Syntax | Example |
|------|--------|---------|
| Vue (vue-i18n) | named | `"Are you sure you want to delete {item}?"` |
| C# `IStringLocalizer` | `string.Format` | `"Are you sure you want to delete {0}?"` |

Shared strings used on **both** sides should be unparameterized, or you maintain two keys.

Parameterized UI strings: keep them Vue-only, or use pattern (2) and send `{ item: name }` from the API.

If you call `_localizer["common.confirmDelete", itemName]` on a `{item}` string, `string.Format` will not fill it (and `{0}` in Vue will not either).

---

## Validation

A node script (`validate:i18n`) that:

- Parses every JSON file (skips generated `bundled/`)
- Requires each message leaf to be `{ t, s, w }` with a non-empty `t`, an allowed `s`, and an ISO-8601 UTC `w`
- Rejects bare strings in source files
- Rejects duplicate keys in a file and across files in one locale
- Treats `en` as the reference key set (keys, not `t` text):
  - A key in `en` that another locale does not have yet, including a file that exists only in English, is a non-failing per-locale count (`fr: 733 keys awaiting translation`). `fallbackLocale` is `en`, so the UI still shows English.
  - A key present in a non-English locale but absent from `en` is stale and fails the check.

Run it locally when you touch locales. The frontend Azure pipeline runs it before the production build.

TallyJ adds new strings to English only. Other languages are filled in a later translation pass. The validator follows that rule: it does not demand identical key sets, and it does not want English copied into `fr` / `es` / … as a placeholder.

---

## Minimal copy checklist

For a new .NET  + Vue repo:

1. `frontend/src/locales/en/*.json` — flat dotted keys, rich `{ t, s, w }` leaves, one file per area.
2. Vue: `flatToNested` → `createI18n`, fallback `en`, `Accept-Language` on the API client.
3. C#: `JsonStringLocalizer` reading `Localization:ResourcesPath`, `UseRequestLocalization`. An empty `SupportedCultures` list discovers the catalog folders. A missing key falls back to the default culture, then to the key.
4. Two call patterns: lookup vs return-the-key. Default to return-the-key for UI.
5. Unparameterized strings if both sides translate the same key.
6. `validate:i18n` with English as the reference: missing translations are a non-failing count, and keys absent from English fail.
7. Prod: merge-locales for Vue chunks; **copy or mount** the locale folder onto the API host.
8. Never edit generated `bundled/` output.

---

## What TallyJ files to look at

| Path | Why |
|------|-----|
| `frontend/src/locales/index.ts` | vue-i18n setup, `flatToNested`, lazy locales |
| `frontend/src/locales/validateLocaleCatalog.js` | locale checks (`en` is the reference); the CLI is `validate-translations.js` |
| `frontend/merge-locales.js` | prod bundle |
| `frontend/src/api/config.ts` | `Accept-Language` |
| `backend/Localization/*.cs` | custom JSON localizer |
| `backend/Program.cs` + `Program.AppPipeline.cs` | registration + request localization |
| `backend/appsettings.json` | `Localization:ResourcesPath` |
| `backend/Services/Auth/LocalAuthService.cs` | pattern 1 |
| `backend/Enumerations/ElectionStageMessageKeys.cs` | pattern 2 |

Existing TallyJ docs (`README`, `AGENTS.md`, `frontend/README.md`) cover **contributor policy** (English-only, don’t touch `bundled/`, run `validate:i18n`). They do not explain sharing. This note is that missing piece.

---

## Policy TallyJ uses for new strings

When adding user-facing text, add it **only** to English. Other languages are updated in a later translation pass. Do not fill `fr`/`es`/… with English — that hides real translation work.

That policy is independent of the sharing architecture. You can copy the architecture and still choose a different translation workflow.
