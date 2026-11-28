#!/usr/bin/env python3
"""Checks DSX's translation files, as the pull request check does.

Usage: python .github/scripts/check_translations.py [Translations folder] [--base <the PR base's Translations folder>]
Needs PyYAML (pip install pyyaml). Exits with 1 when a file fails a check.

The rules match the translation audits in DSX itself, so a file that passes here also loads in DSX:
- every file is valid YAML, one "key: value" line per string, each key declared once;
- a language has exactly the keys of en-US.yml, with its own CLDR plural forms for a count;
- a text keeps the placeholders of its English text ({0}, {Name}, %s);
- a string in verified/<language>.yml has the same value in <language>.yml;
- with --base, a value the pull request changes is in verified/<language>.yml, so DSX imports it as a native fix;
- glossary/<language>.yml is a list of entries with en, term and an optional note.
"""
import argparse
import os
import re
import sys
from collections import Counter
from pathlib import Path

import yaml

PLURAL_FORMS = {"zero", "one", "two", "few", "many", "other"}
# The CLDR cardinal categories DSX reads for each language (DSX's PluralText.Categories); one and other elsewhere.
CATEGORIES = {
    "ru": ["one", "few", "many", "other"],
    "uk": ["one", "few", "many", "other"],
    "pl": ["one", "few", "many", "other"],
    "ro": ["one", "few", "other"],
    "he": ["one", "two", "other"],
    "ar": ["zero", "one", "two", "few", "many", "other"],
    "ja": ["other"],
    "ko": ["other"],
    "zh": ["other"],
}
PLACEHOLDER = re.compile(r"%[sifd]|\{[A-Za-z0-9_]+\}")
KEY_LINE = re.compile(r"[^#\s][^:]*:(?:\s|$)")
GLOSSARY_FIELDS = {"en", "term", "note"}


class Loader(yaml.BaseLoader):
    """Reads every value as text, and fails on a key declared twice (DSX would keep only the first)."""

    def construct_mapping(self, node, deep=False):
        seen = set()
        for key_node, _ in node.value:
            key = self.construct_object(key_node)
            if key in seen:
                raise yaml.constructor.ConstructorError(
                    None, None, f"{key} is declared twice", key_node.start_mark)
            seen.add(key)
        return super().construct_mapping(node, deep)


def categories(language):
    return CATEGORIES.get(language.split("-")[0].lower(), ["one", "other"])


def names_one_number(language, form):
    """A form for one number may say it in words and leave the count out, except ru/uk one (21, 31...) and fr/pt one (0)."""
    code = language.split("-")[0].lower()
    return form in ("zero", "two") or (form == "one" and code not in ("ru", "uk", "fr", "pt"))


def split_plural(key):
    base, _, form = key.rpartition(".")
    return (base, form) if base and form in PLURAL_FORMS else (None, None)


def placeholders(text):
    found = PLACEHOLDER.findall(text)
    # %s-style placeholders keep their order; numbered and named ones may move.
    return [p for p in found if p[0] == "%"] + sorted(p for p in found if p[0] == "{")


INVALID = object()


def parse(path, errors):
    """The file's YAML (None when it has none), or INVALID after recording why it can't be read."""
    try:
        return yaml.load(path.read_text(encoding="utf-8-sig"), Loader=Loader)
    except UnicodeDecodeError:
        errors.append((path, 1, "Save this file as UTF-8."))
    except yaml.YAMLError as error:
        mark = getattr(error, "problem_mark", None)
        problem = getattr(error, "problem", None) or str(error).splitlines()[0]
        errors.append((path, mark.line + 1 if mark else 1, f"Not valid YAML: {problem}."))
    return INVALID


def load_strings(path, errors):
    """{key: (text, line)} for a file of "key: value" lines, or None when it isn't one."""
    data = parse(path, errors)
    if data is INVALID:
        return None
    if data is None:
        return {}
    if not isinstance(data, dict):
        errors.append((path, 1, 'Write one string per line: key: "text".'))
        return None

    lines = {}
    for number, line in enumerate(path.read_text(encoding="utf-8-sig").splitlines(), 1):
        stripped = line.strip()
        if not stripped or stripped.startswith("#") or stripped == "---":
            continue
        if KEY_LINE.match(line):
            lines.setdefault(line.split(":", 1)[0].strip(), number)
        else:
            errors.append((path, number, 'Keep each string on one line: key: "text". Write \\n for a line break.'))

    strings = {}
    for key, value in data.items():
        line = lines.get(key, 1)
        if isinstance(value, str):
            strings[key] = (value, line)
        else:
            errors.append((path, line, f'{key}: put the text in double quotes, key: "text".'))
    return strings


def expected_keys(language, english):
    keys = set()
    for key in english:
        base, form = split_plural(key)
        if base is None:
            keys.add(key)
        elif form == "other":
            keys.update(f"{base}.{category}" for category in categories(language))
    return keys


def placeholder_problem(language, key, text, english):
    """The English placeholders a text lost or added, or None when it keeps them."""
    base, form = split_plural(key)
    source = english.get(f"{base}.other" if base else key)
    if source is None or not text.strip():
        return None
    expected, actual = placeholders(source[0]), placeholders(text)
    if actual == expected:
        return None
    if base and names_one_number(language, form):
        if not Counter(actual) - Counter(expected):
            return None
    return expected, actual


def check_language(path, english, errors, base_path=None):
    language = path.stem
    strings = load_strings(path, errors)
    if strings is None:
        return

    expected = expected_keys(language, english)
    for key in sorted(expected - strings.keys()):
        errors.append((path, 1, f"Missing {key}: every key in en-US.yml needs a line here."))
    for key in sorted(strings.keys() - expected):
        base, _ = split_plural(key)
        if base and f"{base}.other" in english:
            message = f"{key}: {language} counts use only the forms {', '.join(categories(language))}."
        else:
            message = f"{key} is not in en-US.yml. Change only the text after the colon, never the key."
        errors.append((path, strings[key][1], message))

    for key, (text, line) in strings.items():
        problem = placeholder_problem(language, key, text, english)
        if problem:
            expected_text, actual_text = (" ".join(p) or "none" for p in problem)
            errors.append((path, line, f"{key}: keep the placeholders of en-US.yml ({expected_text}), found {actual_text}."))

    verified_path = path.parent / "verified" / path.name
    verified = (load_strings(verified_path, errors) if verified_path.exists() else {}) or {}
    for key, (text, line) in verified.items():
        if key not in strings:
            errors.append((verified_path, line, f"{key} is not in {path.name}."))
        elif strings[key][0] != text:
            errors.append((path, strings[key][1],
                           f"{key} is verified: a native speaker fixed it. To change it, "
                           f"change it in verified/{path.name} too, to the same text."))

    before = (load_strings(base_path, []) if base_path and base_path.exists() else {}) or {}
    for key, (text, line) in strings.items():
        if key in before and before[key][0] != text and key not in verified:
            errors.append((path, line, f"{key} changed: add it to verified/{path.name} with the same text, "
                                       "so DSX keeps your fix."))


def check_glossary(path, errors):
    if parse(path, errors) is INVALID:
        return
    node = yaml.compose(path.read_text(encoding="utf-8-sig"), Loader=Loader)
    if node is None:
        return
    if not isinstance(node, yaml.SequenceNode):
        errors.append((path, 1, 'A glossary is a list of entries: - en: "..." with term: "...".'))
        return
    for item in node.value:
        fields = {}
        if isinstance(item, yaml.MappingNode):
            fields = {k.value: v.value for k, v in item.value
                      if isinstance(k, yaml.ScalarNode) and isinstance(v, yaml.ScalarNode)}
        if (len(fields) != len(getattr(item, "value", [])) or not fields.keys() <= GLOSSARY_FIELDS
                or not fields.get("en", "").strip() or not fields.get("term", "").strip()):
            errors.append((path, item.start_mark.line + 1,
                           'Each entry has en: "..." and term: "...", and may have note: "...".'))


def check(root, base=None):
    """Every problem in a Translations folder, as (path, line, message); base is the PR base's folder, if any."""
    root = Path(root)
    errors = []
    english = load_strings(root / "en-US.yml", errors)
    if english is None:
        return errors
    for path in sorted(root.glob("*.yml")):
        if path.name != "en-US.yml":
            check_language(path, english, errors, Path(base) / path.name if base else None)
    for path in sorted((root / "verified").glob("*.yml")):
        if not (root / path.name).exists():
            errors.append((path, 1, f"There is no {path.name} for these verified strings."))
    for path in sorted((root / "glossary").glob("*.yml")):
        check_glossary(path, errors)
    return errors


def main(argv):
    parser = argparse.ArgumentParser(description="Checks DSX's translation files.")
    parser.add_argument("folder", nargs="?", default=Path(__file__).resolve().parents[2] / "Translations")
    parser.add_argument("--base", help="the Translations folder of the pull request's base, to require verified fixes")
    args = parser.parse_args(argv[1:])
    errors = check(args.folder, args.base)
    in_actions = os.environ.get("GITHUB_ACTIONS") == "true"
    for path, line, message in errors:
        name = Path(os.path.relpath(path)).as_posix()
        if in_actions:
            escaped = message.replace("%", "%25").replace("\r", "%0D").replace("\n", "%0A")
            print(f"::error file={name},line={line}::{escaped}")
        else:
            print(f"{name}:{line}: {message}")
    print(f"{len(errors)} problem(s) found." if errors else "All translation files pass.")
    return 1 if errors else 0


if __name__ == "__main__":
    sys.exit(main(sys.argv))
