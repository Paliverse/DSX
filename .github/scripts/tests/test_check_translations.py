"""Proves the translation check: python -m unittest discover -s .github/scripts/tests"""
import shutil
import sys
import tempfile
import unittest
from pathlib import Path

HERE = Path(__file__).resolve().parent
sys.path.insert(0, str(HERE.parent))

from check_translations import check  # noqa: E402


class CheckTranslationsTests(unittest.TestCase):
    def setUp(self):
        self.root = Path(tempfile.mkdtemp())
        self.addCleanup(shutil.rmtree, self.root)
        shutil.copytree(HERE / "fixtures" / "ok", self.root, dirs_exist_ok=True)

    def edit(self, name, old, new):
        path = self.root / name
        text = path.read_text(encoding="utf-8")
        self.assertIn(old, text)
        path.write_text(text.replace(old, new), encoding="utf-8")

    def messages(self, base=None):
        return "\n".join(f"{path.name}:{line}: {message}" for path, line, message in check(self.root, base))

    def test_exported_files_pass(self):
        self.assertEqual([], check(HERE.parents[2] / "Translations"))

    def test_fixture_passes(self):
        self.assertEqual("", self.messages())

    def test_missing_key_fails(self):
        self.edit("pt-BR.yml", 'Greeting: "Olá, {0}"\n', "")
        self.assertIn("Missing Greeting", self.messages())

    def test_broken_placeholder_fails(self):
        self.edit("pt-BR.yml", '"Olá, {0}"', '"Olá, {O}"')
        self.assertIn("pt-BR.yml:1: Greeting: keep the placeholders of en-US.yml ({0}), found {O}.", self.messages())

    def test_verified_key_changed_alone_fails(self):
        self.edit("pt-BR.yml", '"Resposta tátil"', '"Hápticos"')
        self.assertIn("pt-BR.yml:2: Haptics is verified", self.messages())

    def test_verified_key_changed_with_its_snapshot_passes(self):
        self.edit("pt-BR.yml", '"Resposta tátil"', '"Resposta háptica"')
        self.edit("verified/pt-BR.yml", '"Resposta tátil"', '"Resposta háptica"')
        self.assertEqual("", self.messages())

    def test_native_fix_without_verified_entry_fails_against_the_base(self):
        self.edit("pt-BR.yml", '"Olá, {0}"', '"Oi, {0}"')
        self.assertEqual("", self.messages())
        self.assertIn("pt-BR.yml:1: Greeting changed: add it to verified/pt-BR.yml", self.messages(HERE / "fixtures" / "ok"))

    def test_native_fix_with_verified_entry_passes_against_the_base(self):
        self.edit("pt-BR.yml", '"Olá, {0}"', '"Oi, {0}"')
        self.edit("verified/pt-BR.yml", 'Haptics:', 'Greeting: "Oi, {0}"\nHaptics:')
        self.assertEqual("", self.messages(HERE / "fixtures" / "ok"))

    def test_invalid_yaml_fails(self):
        self.edit("pt-BR.yml", '"Olá, {0}"', '"Olá, {0}')
        self.assertIn("pt-BR.yml:2: Not valid YAML", self.messages())

    def test_duplicate_key_fails(self):
        self.edit("pt-BR.yml", 'Haptics: "Resposta tátil"\n', 'Haptics: "Resposta tátil"\nHaptics: "Hápticos"\n')
        self.assertIn("Haptics is declared twice", self.messages())

    def test_plural_form_the_language_lacks_fails(self):
        self.edit("ja-JP.yml", "profiles.Count.other", 'profiles.Count.one: "{0}"\nprofiles.Count.other')
        self.assertIn("profiles.Count.one: ja-JP counts use only the forms other.", self.messages())

    def test_glossary_entry_without_term_fails(self):
        self.edit("glossary/pt-BR.yml", '  term: "Resposta tátil"\n', "")
        self.assertIn("pt-BR.yml:1: Each entry has en", self.messages())


if __name__ == "__main__":
    unittest.main()
