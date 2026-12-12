#!/usr/bin/env python3
# host/source-hash.py's loader_hash: the identity of everything the loader is built from (RDR2Coop.cpp,
# hooks.h, every file under third_party/minhook), so a release never ships a loader built before a change
# to any of them. Whitespace-only edits keep it; any other edit, or an added file, changes it.
#   py -I host/tests/test_source_hash.py
import importlib.util, os, subprocess, sys, tempfile, unittest

HOST = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..")
spec = importlib.util.spec_from_file_location("source_hash", os.path.join(HOST, "source-hash.py"))
sh = importlib.util.module_from_spec(spec)
spec.loader.exec_module(sh)


def make_tree(root):
    files = {
        "RDR2Coop.cpp": "int main() {\n  return 0;\n}\n",
        "hooks.h": "// hooks\nnamespace hooks {}\n",
        "third_party/minhook/include/MinHook.h": "#pragma once\nint MH;\n",
        "third_party/minhook/src/hook.c": "int hook;\n",
        "third_party/minhook/src/hde/hde64.c": "int hde;\n",
    }
    for rel, text in files.items():
        path = os.path.join(root, *rel.split("/"))
        os.makedirs(os.path.dirname(path), exist_ok=True)
        with open(path, "w", newline="") as f:
            f.write(text)
    return files


def write(root, rel, text):
    with open(os.path.join(root, *rel.split("/")), "w", newline="") as f:
        f.write(text)


class LoaderHash(unittest.TestCase):
    def setUp(self):
        self.tmp = tempfile.TemporaryDirectory()
        self.root = self.tmp.name
        make_tree(self.root)
        self.base = sh.loader_hash(self.root)

    def tearDown(self):
        self.tmp.cleanup()

    def test_is_a_sha256(self):
        self.assertRegex(self.base, r"^[0-9a-f]{64}$")

    def test_same_tree_same_hash(self):
        self.assertEqual(self.base, sh.loader_hash(self.root))

    def test_loader_source_change_changes_it(self):
        write(self.root, "RDR2Coop.cpp", "int main() { return 1; }\n")
        self.assertNotEqual(self.base, sh.loader_hash(self.root))

    def test_hooks_header_change_changes_it(self):
        write(self.root, "hooks.h", "// hooks\nnamespace hooks { int x; }\n")
        self.assertNotEqual(self.base, sh.loader_hash(self.root))

    def test_minhook_change_changes_it(self):
        write(self.root, "third_party/minhook/src/hook.c", "int hook2;\n")
        self.assertNotEqual(self.base, sh.loader_hash(self.root))

    def test_added_minhook_file_changes_it(self):
        write(self.root, "third_party/minhook/src/extra.c", "int extra;\n")
        self.assertNotEqual(self.base, sh.loader_hash(self.root))

    def test_whitespace_only_change_keeps_it(self):
        write(self.root, "hooks.h", "// hooks\r\n\r\nnamespace   hooks  {}\r\n")
        write(self.root, "third_party/minhook/src/hook.c", "int   hook;\n\n")
        self.assertEqual(self.base, sh.loader_hash(self.root))

    def test_file_content_moving_between_files_changes_it(self):
        write(self.root, "hooks.h", "")
        write(self.root, "RDR2Coop.cpp", "int main() {\n  return 0;\n}\n// hooks\nnamespace hooks {}\n")
        self.assertNotEqual(self.base, sh.loader_hash(self.root))

    def test_stray_files_are_ignored(self):
        # Editor and build leftovers under third_party/minhook must not make a good loader look stale.
        for rel in ("third_party/minhook/.DS_Store", "third_party/minhook/Thumbs.db",
                    "third_party/minhook/src/hook.o", "third_party/minhook/src/__pycache__/x.pyc",
                    "third_party/minhook/.hidden/a.c"):
            os.makedirs(os.path.dirname(os.path.join(self.root, *rel.split("/"))), exist_ok=True)
            write(self.root, rel, "junk\n")
        self.assertEqual(self.base, sh.loader_hash(self.root))

    def test_licence_and_cpp_files_count(self):
        write(self.root, "third_party/minhook/LICENSE.txt", "licence\n")
        with_licence = sh.loader_hash(self.root)
        self.assertNotEqual(self.base, with_licence)
        write(self.root, "third_party/minhook/src/extra.cpp", "int x;\n")
        self.assertNotEqual(with_licence, sh.loader_hash(self.root))

    def test_missing_file_is_an_error(self):
        os.remove(os.path.join(self.root, "hooks.h"))
        with self.assertRaises(FileNotFoundError):
            sh.loader_hash(self.root)

    def test_command_line_prints_it(self):
        out = subprocess.run([sys.executable, "-I", os.path.join(HOST, "source-hash.py"), "--loader", self.root],
                             capture_output=True, text=True, check=True).stdout.strip()
        self.assertEqual(out, self.base)

    def test_single_file_mode_still_works(self):
        path = os.path.join(self.root, "RDR2Coop.cpp")
        out = subprocess.run([sys.executable, "-I", os.path.join(HOST, "source-hash.py"), path],
                             capture_output=True, text=True, check=True).stdout.strip()
        self.assertEqual(out, sh.source_hash(path))

    def test_the_real_tree_hashes(self):
        self.assertRegex(sh.loader_hash(HOST), r"^[0-9a-f]{64}$")


if __name__ == "__main__":
    unittest.main()
