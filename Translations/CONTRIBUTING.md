# Contributing translations

DSX's translations started as AI translations, and native speakers make them right. Send me your fixes as a pull request. I review and merge them, and they ship in the next DSX update.

## The files

| File | What it is |
| --- | --- |
| `en-US.yml` | The English source. Please don't edit it. Report an English mistake as an [issue](https://github.com/Paliverse/DSX/issues). |
| `<language>.yml` | One language, for example `pt-BR.yml`. This is the file you fix. |
| `verified/<language>.yml` | Every string a native speaker fixed. AI translation never changes these strings. |
| `glossary/<language>.yml` | Terms your language always uses, for example Haptics = "Resposta tátil" in Portuguese (Brazil). |

## Fix a translation

1. Click **Fork** at the top of [github.com/Paliverse/DSX](https://github.com/Paliverse/DSX) to make your own copy.
2. On your fork's page, press <kbd>.</kbd> to open it in GitHub's web editor (github.dev).
3. Open `Translations/<language>.yml` and change the text after the colon. To find a string, search `en-US.yml` for the English text and use its key.
4. Add each string you changed to `Translations/verified/<language>.yml`, with the same key and the same text. This marks it verified, so AI translation never overwrites your fix.
5. In **Source Control**, write a short message and click **Commit & Push**.
6. Back on your fork's page, click **Contribute** > **Open pull request**.

If you use Git, the same steps apply: fork, edit both files, commit, push and open a pull request.

Example: in `pt-BR.yml`, you change

```yaml
hapticsPage.HapticMode.TriggerHaptics: "Gatilho para hápticos"
```

to

```yaml
hapticsPage.HapticMode.TriggerHaptics: "Gatilho para resposta tátil"
```

Then you add that second line to `verified/pt-BR.yml`.

## Rules for every string

- **Change only the text after the colon.** Never change, add or remove a key (the part before the colon). I add new keys in DSX and export them here.
- **Keep every placeholder**, like `{0}`, `{1}` or `{Name}`. DSX puts a value there, such as a number or a controller name. You may move a placeholder within the sentence, but don't translate, remove or add one.
- **Keep the double quotes** around the text. For a quote inside the text, write `\"`. For a line break, write `\n`.
- **Keep each string on one line.**

## Counts (plural forms)

A string with a count has one key per plural form of your language, as defined by [Unicode CLDR](https://www.unicode.org/cldr/charts/latest/supplemental/language_plural_rules.html): `.zero`, `.one`, `.two`, `.few`, `.many` and `.other`. Each file has exactly the forms its language uses:

| Language | Forms |
| --- | --- |
| Arabic (`ar`) | zero, one, two, few, many, other |
| Hebrew (`he`) | one, two, other |
| Polish, Russian, Ukrainian (`pl`, `ru`, `uk`) | one, few, many, other |
| Romanian (`ro`) | one, few, other |
| Japanese, Korean, Chinese (`ja-JP`, `ko`, `zh-Hans`, `zh-Hant`) | other |
| Every other language | one, other |

Japanese, Korean and Chinese have no `.one` forms on purpose: these languages don't change a word for a count, so `.other` covers every number.

A form for exactly one number (`.zero`, `.two`, and `.one` in most languages) may write the number as a word and leave out `{0}`. In Russian and Ukrainian, `.one` also covers 21, 31 and so on, and in French and Portuguese it also covers 0, so there it keeps `{0}`.

## Propose a glossary term

To add or change a term, send a pull request that edits `glossary/<language>.yml`:

```yaml
- en: "Haptics"
  term: "Resposta tátil"
  note: "Not \"Hápticos\"."
```

`note` is optional: use it to say when the term applies or what to avoid. Once I merge a term, AI translation follows it for new and changed text. You can also fix existing strings to use the term in the same pull request, and add them to `verified/<language>.yml`.

## Using an AI assistant

An AI assistant can write a first draft. It can't confirm that a translation is right, so every rule on this page still applies:

- Read every string it changed before you open the pull request. Only a fluent speaker can do this.
- Add only the strings you checked to `verified/<language>.yml`. DSX treats them as confirmed by a native speaker.
- Never let it rename a key. A find-and-replace across the file also changes keys that contain the word.
- Check a term against Microsoft's and Sony's wording for your language before you replace it everywhere.
- Keep each glossary entry to one English term, written as in `en-US.yml`, and one translation. Sentences, rules and several terms joined with slashes can't be matched.
- Keep pull requests small, and say in the description what you checked.

## Checks on your pull request

Every pull request runs the **Translations** check. It fails when:

- a file isn't valid YAML;
- a language's keys differ from `en-US.yml` (apart from its plural forms);
- a text's placeholders differ from the English text;
- a verified string changed without the same change in `verified/<language>.yml`;
- a string you changed isn't in `verified/<language>.yml`.

Each problem shows on its line in the **Files changed** tab. Fix it and push again; the check runs again on its own.

To run the check on your computer: `pip install pyyaml`, then `python .github/scripts/check_translations.py`. That run skips the last two rules. To check them too, as the pull request does, compare against a copy of `main`:

```
git fetch https://github.com/Paliverse/DSX.git main
git worktree add ../dsx-main FETCH_HEAD
python .github/scripts/check_translations.py Translations --base ../dsx-main/Translations
```

## Questions

Ask on [Discord](https://discord.gg/PUThpCFByn).
