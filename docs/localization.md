# Generated localization

The content generator accepts `.aibou-locale.json` additional files and emits a
static class with nested group classes and strongly typed string accessors.
Culture data is checked during compilation; no runtime catalog cache is built.

```json
{
  "namespace": "Game",
  "className": "Strings",
  "fallbackCulture": "en",
  "cultures": {
    "en": {
      "Hero": {
        "Title": "Welcome, {name}!",
        "Enemies": {
          "one": "{count} enemy",
          "other": "{count} enemies"
        }
      }
    },
    "ar": {
      "Hero": {
        "Title": "مرحباً، {name}!",
        "Enemies": {
          "zero": "{count} أعداء",
          "one": "{count} عدو",
          "two": "{count} عدوان",
          "few": "{count} أعداء",
          "many": "{count} عدواً",
          "other": "{count} عدو"
        }
      }
    }
  }
}
```

Each culture must define the same nested keys, message kind, and named
placeholders. Message placeholders become `string` parameters, while plural
messages require the `int count` placeholder and generate an `int count`
parameter. Literal braces are escaped as `{{` and `}}`. Nested groups become
nested static classes, so the generated accessors read
`Strings.Hero.Title("Mina")` and `Strings.Hero.Enemies(3)`.

Accessors without a localization service use `CultureInfo.CurrentCulture`:
`Strings.Hero.Title(name)`. Overloads accept an explicit `CultureInfo` or an
`ILocalizationService`; the service overload resolves through its
`CurrentCulture`, `TryGet`, and normal registered-table fallback chain. Service
string-table keys are dotted paths (`Hero.Title`) and plural variants add their
CLDR category (`Hero.Enemies.few`). When a service has no matching string, the
generated catalog provides the configured fallback.

Explicit-culture and current-thread lookups prefer an exact culture, then the
most-specific configured parent tag (for example `zh-Hant-TW` → `zh-Hant` →
`zh`), and finally the declared fallback culture. Plural accessors select categories by language:
Arabic supports zero/one/two/few/many/other; Slavic and other common rules are
selected by language, with one/other as the default. Compilation fails for
missing or extra keys, placeholder mismatches, invalid schemas, incomplete
plural forms, and generated-name collisions (`AIBOUCFG005`/`AIBOUCFG006`).

Formatting scans the selected pattern into one result string and copies
placeholder spans directly; it does not allocate a `params` array, box plural
counts, or keep a culture/key cache. A no-placeholder lookup returns its
existing catalog string. Formatting necessarily allocates the returned string.
