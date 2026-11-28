# DSX translations

This folder holds DSX's English text and its translations into 18 languages. AI translated every language, and native speakers make them right. If you speak one of these languages, I'd welcome your fixes.

## How it works

1. DSX's English text lives with its source code. Before each DSX update, I export the English text and every language to this folder.
2. You send fixes as pull requests. [CONTRIBUTING.md](CONTRIBUTING.md) shows how.
3. A check runs on every pull request: valid files, the same keys and placeholders as English, and every changed string recorded as verified. I review and merge the pull requests.
4. Merged fixes go back into DSX before its next update.

## Verified strings and glossaries

- **Verified strings.** Each string a native speaker fixes is recorded in `verified/<language>.yml`. AI translation never overwrites a verified string. It translates only new or changed English text.
- **Glossaries.** Each language has a glossary, `glossary/<language>.yml`: the terms its text always uses, for example Haptics = "Resposta tátil" in Portuguese (Brazil). AI translation follows it. To add or change a term, send a pull request that edits the glossary.

## Languages

| Language | Text | Glossary | Verified strings |
| --- | --- | --- | --- |
| Arabic | [ar.yml](ar.yml) | [glossary](glossary/ar.yml) | [verified](verified/ar.yml) |
| Chinese (Simplified) | [zh-Hans.yml](zh-Hans.yml) | [glossary](glossary/zh-Hans.yml) | [verified](verified/zh-Hans.yml) |
| Chinese (Traditional) | [zh-Hant.yml](zh-Hant.yml) | [glossary](glossary/zh-Hant.yml) | [verified](verified/zh-Hant.yml) |
| English (United Kingdom) | [en-GB.yml](en-GB.yml) | [glossary](glossary/en-GB.yml) | [verified](verified/en-GB.yml) |
| French | [fr.yml](fr.yml) | [glossary](glossary/fr.yml) | [verified](verified/fr.yml) |
| German | [de.yml](de.yml) | [glossary](glossary/de.yml) | [verified](verified/de.yml) |
| Hebrew | [he.yml](he.yml) | [glossary](glossary/he.yml) | [verified](verified/he.yml) |
| Italian | [it.yml](it.yml) | [glossary](glossary/it.yml) | [verified](verified/it.yml) |
| Japanese | [ja-JP.yml](ja-JP.yml) | [glossary](glossary/ja-JP.yml) | [verified](verified/ja-JP.yml) |
| Korean | [ko.yml](ko.yml) | [glossary](glossary/ko.yml) | [verified](verified/ko.yml) |
| Polish | [pl.yml](pl.yml) | [glossary](glossary/pl.yml) | [verified](verified/pl.yml) |
| Portuguese (Brazil) | [pt-BR.yml](pt-BR.yml) | [glossary](glossary/pt-BR.yml) | [verified](verified/pt-BR.yml) |
| Romanian | [ro.yml](ro.yml) | [glossary](glossary/ro.yml) | [verified](verified/ro.yml) |
| Russian | [ru.yml](ru.yml) | [glossary](glossary/ru.yml) | [verified](verified/ru.yml) |
| Spanish | [es.yml](es.yml) | [glossary](glossary/es.yml) | [verified](verified/es.yml) |
| Turkish | [tr.yml](tr.yml) | [glossary](glossary/tr.yml) | [verified](verified/tr.yml) |
| Ukrainian | [uk.yml](uk.yml) | [glossary](glossary/uk.yml) | [verified](verified/uk.yml) |
| Yiddish | [yi.yml](yi.yml) | [glossary](glossary/yi.yml) | [verified](verified/yi.yml) |

The English source is [en-US.yml](en-US.yml). To report an English mistake, open an [issue](https://github.com/Paliverse/DSX/issues).

Questions? Ask on [Discord](https://discord.gg/PUThpCFByn).
