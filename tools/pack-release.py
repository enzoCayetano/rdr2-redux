"""Builds this fork's release on Windows, where tools/make-release.sh can't run (it needs mono, zig and
the private enRage build).

    python tools/pack-release.py            # build the mod, pack and sign everything into release/upload/
    python tools/pack-release.py --draft    # the same, then a draft GitHub release v<VERSION> with all of it

The loader (RDR2Coop.asi), script host, API port, compat DLLs and .NET runtime are copied from the
game folder's install, so that install has to be the current source: the script refuses when the
loader there wasn't built from the current host/RDR2Coop.cpp (build it with host/build.sh and deploy
before packing). The mod is built here; the ini and docs come from the repository, never from the
game folder (that ini holds your own settings).
The Windows installer (RDR2ReduxSetup.exe, tools/WinSetup) goes into the mod zip beside the files it installs.
Not packed from the game folder: the ScriptHookRDR2DotNet build and any stale enRage co-op patch;
the patch this repo ships comes from enrage-coop-patch/ (tools/make-enrage-patch.py).

Uploads: RDR2Redux-<v>.zip + .sig, RDR2Redux-Server-<v>.zip, RDR2Redux-Linux-Installer-<v>.zip,
RDR2Coop.net9.dll + .sig and latest.txt (the in-game update reads these; src/Mod/Updater.cs).
Publish the release as "latest", not a pre-release: the update check reads releases/latest.
"""
import argparse
import base64
import hashlib
import os
import re
import shutil
import subprocess
import sys
import zipfile

REPO = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
GAME = os.environ.get("RDR2_GAME", r"C:\Program Files (x86)\Steam\steamapps\common\Red Dead Redemption 2")
KEY = os.environ.get("RELEASE_KEY", os.path.expanduser(os.path.join("~", ".config", "rdr2-coop", "release-signing.pem")))
N = "RDR2Redux"                 # top folder in every zip
STAGE = os.path.join(REPO, "release", ".stage")
UP = os.path.join(REPO, "release", "upload")
BUILT = os.path.join(REPO, "src", "bin", "Release", "net9.0", "RDR2Coop.dll")
BUILT_CORE = os.path.join(REPO, "api", "Core", "bin", "Release", "net9.0", "RDR2Coop.Core.dll")
PATCH_DIR = os.path.join(REPO, "enrage-coop-patch")
SETUP = os.path.join(REPO, "tools", "WinSetup", "bin", "Release", "net48")
SKIP = {"RDR2Coop.dll.orig", "RDR2Coop.dll.prev", "RDR2Coop.Core.dll.prev", "enrage-coop-patch", "backup"}   # backup: the player's own checkpoint, never shipped
OPENSSL = shutil.which("openssl") or (r"C:\Program Files\Git\usr\bin\openssl.exe" if os.path.exists(r"C:\Program Files\Git\usr\bin\openssl.exe") else "openssl")


def run(*args, **kw):
    return subprocess.run(args, cwd=REPO, check=True, **kw)


def read(path):
    return open(os.path.join(REPO, path), encoding="utf-8").read().replace("\r\n", "\n")


def check_loader():
    # The loader is copied from this machine's game folder, not built here, so the copy must come from the
    # current loader sources (host/RDR2Coop.cpp, host/hooks.h and third_party/minhook): build.sh bakes in
    # their hash. Rebuild and deploy it before packing, or the release ships a loader without the latest change.
    import importlib.util
    spec = importlib.util.spec_from_file_location("source_hash", os.path.join(REPO, "host", "source-hash.py"))
    mod = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(mod)
    want = mod.loader_hash(os.path.join(REPO, "host"))
    asi = os.path.join(GAME, "RDR2Coop.asi")
    marker = ("RDR2COOP_SRC=" + want).encode()
    if not os.path.isfile(asi) or marker not in open(asi, "rb").read():
        sys.exit(f"the installed loader ({asi}) isn't built from the current loader sources: "
                 "run host/build.sh and deploy it to the game folder (tools/ingame.py deploy), then pack again")


def check_key():
    out = subprocess.check_output([OPENSSL, "rsa", "-in", KEY, "-noout", "-modulus"], stderr=subprocess.DEVNULL)
    modulus = base64.b64encode(bytes.fromhex(out.decode().strip().split("=", 1)[1])).decode()
    if modulus not in read(os.path.join("src", "Net", "UpdateCheck.cs")):
        sys.exit(f"{KEY} isn't the key in src/Net/UpdateCheck.cs: players would refuse this release")
    pub = os.path.join(STAGE, "release-key.pub")
    subprocess.check_call([OPENSSL, "rsa", "-in", KEY, "-pubout", "-out", pub], stderr=subprocess.DEVNULL)
    return pub


def sign(path, pub):
    subprocess.check_call([OPENSSL, "dgst", "-sha256", "-sign", KEY, "-out", path + ".sig", path])
    subprocess.check_call([OPENSSL, "dgst", "-sha256", "-verify", pub, "-signature", path + ".sig", path],
                          stdout=subprocess.DEVNULL)


def check_private(path):
    # Nothing we ship may carry the build machine's paths (a debug path names the home folder).
    # The folder's name alone is no good: the release URLs carry enzoCayetano, which contains it.
    user = os.path.basename(os.path.expanduser("~")).lower()
    data = open(path, "rb").read().lower()
    for needle in (user + "\\", user + "/"):
        for enc in ("ascii", "utf-16-le"):
            if needle.encode(enc) in data:
                sys.exit(f"privacy: {path} contains the home folder's path, not releasing")


def zipdir(root, out, executable=()):
    with zipfile.ZipFile(out, "w", zipfile.ZIP_DEFLATED, compresslevel=9) as z:
        for d, _, files in os.walk(os.path.join(root, N)):
            for f in sorted(files):
                p = os.path.join(d, f)
                info = zipfile.ZipInfo.from_file(p, os.path.relpath(p, root).replace("\\", "/"))
                info.compress_type = zipfile.ZIP_DEFLATED
                if f in executable:
                    info.external_attr = 0o755 << 16
                with open(p, "rb") as fh:
                    z.writestr(info, fh.read())


def bundle_hash():
    # Everything an update that isn't the mod dll replaces: the Api, Core, the enRage co-op patch and the
    # .NET runtime. Tracked repo files only (git ls-files leaves out bin/ and obj/); test projects don't
    # ship, so they don't count.
    files = [os.path.join(REPO, rel) for rel in
             subprocess.check_output(["git", "ls-files", "--", "api", "enrage-coop-patch", "host"], cwd=REPO, text=True).splitlines()
             if "Tests" not in rel]
    for d, _, names in os.walk(os.path.join(GAME, "RDR2Coop", "runtime")):
        files += [os.path.join(d, f) for f in names]
    h = hashlib.sha256()
    for p in sorted(files):
        if not os.path.isfile(p):
            continue   # tracked but deleted here
        h.update(os.path.relpath(p, REPO).replace("\\", "/").encode() + b"\0" + hashlib.sha256(open(p, "rb").read()).digest())
    return h.hexdigest()


def check_bundle(api):
    # A release that changes the loader, Core, the Api or the runtime must raise the Api version in
    # latest.txt: that line is what tells installed mods to take the full update (Updater.NeedsZip).
    # Without the bump, players on older installs would never get the change. Returns the digest to
    # write once the pack has finished.
    digest = bundle_hash()
    lock = os.path.join(REPO, "tools", "bundle.lock")
    if os.path.isfile(lock):
        parts = open(lock, encoding="utf-8").read().split()
        if len(parts) == 3 and parts[2] != digest and parts[1] == api:
            sys.exit(f"the Api, Core, runtime, loader or enRage patch changed since the last release but the Api version is still "
                     f"{api}: raise <Version> in api/Api/RDR2Coop.Api.csproj so installed mods take the full update, then pack again")
    return digest


def changelog_section(version):
    text = read("CHANGELOG.md")
    if f"\n## {version} " not in text:
        sys.exit(f"CHANGELOG.md has no '## {version} ' entry")
    return text.split(f"\n## {version} ", 1)[1].split("\n", 1)[1].split("\n## ", 1)[0].strip("\n")


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--draft", action="store_true", help="create a draft GitHub release v<VERSION> with the uploads")
    ap.add_argument("--no-build", action="store_true", help="pack the DLL already in src/bin")
    a = ap.parse_args()

    version = read("VERSION").strip()
    section = changelog_section(version)
    check_loader()
    if not a.no_build:
        run("dotnet", "build", os.path.join("src", "RDR2Coop.csproj"), "-c", "Release", "-f", "net9.0", "-nologo", "-v", "q")
        run("dotnet", "build", os.path.join("tools", "WinSetup", "RDR2CoopSetup.csproj"), "-c", "Release", "-nologo", "-v", "q")
    check_private(BUILT)
    check_private(BUILT_CORE)
    check_private(os.path.join(SETUP, "RDR2ReduxSetup.exe"))

    shutil.rmtree(STAGE, ignore_errors=True)
    shutil.rmtree(UP, ignore_errors=True)
    os.makedirs(STAGE)
    os.makedirs(UP)
    pub = check_key()

    main_dir = os.path.join(STAGE, "main", N)
    os.makedirs(os.path.join(main_dir, "scripts"))
    shutil.copy2(os.path.join(GAME, "RDR2Coop.asi"), main_dir)
    shutil.copytree(os.path.join(GAME, "RDR2Coop"), os.path.join(main_dir, "RDR2Coop"),
                    ignore=lambda d, names: [n for n in names if n in SKIP or ".old-" in n or n.endswith((".log", ".bak", ".orig", ".prev", ".version", ".state"))])
    shutil.copy2(BUILT, os.path.join(main_dir, "RDR2Coop", "RDR2Coop.dll"))
    shutil.copy2(BUILT_CORE, os.path.join(main_dir, "RDR2Coop", "RDR2Coop.Core.dll"))
    patch = os.path.join(PATCH_DIR, "NemesisMod.coop.patch")
    if not os.path.isfile(patch):
        sys.exit("enrage-coop-patch/NemesisMod.coop.patch is missing: run tools/make-enrage-patch.py")
    check_private(patch)
    shutil.copytree(PATCH_DIR, os.path.join(main_dir, "RDR2Coop", "enrage-coop-patch"))
    shutil.copy2(os.path.join(REPO, "RDR2Coop.ini"), os.path.join(main_dir, "scripts", "RDR2Coop.ini"))
    shutil.copy2(os.path.join(REPO, "README-PLAYERS.txt"), main_dir)
    shutil.copy2(os.path.join(REPO, "INSTALL-GUIDE.md"), os.path.join(main_dir, "INSTALL-GUIDE.txt"))
    shutil.copy2(os.path.join(REPO, "CHANGELOG.md"), os.path.join(main_dir, "CHANGELOG.txt"))
    shutil.copy2(os.path.join(REPO, "LICENSE"), os.path.join(main_dir, "LICENSE.txt"))
    shutil.copy2(os.path.join(REPO, "NOTICE"), os.path.join(main_dir, "NOTICE.txt"))
    open(os.path.join(main_dir, "VERSION.txt"), "w").write(version + "\n")
    for f in ("RDR2ReduxSetup.exe", "RDR2ReduxSetup.exe.config"):   # it installs the files above from its own folder
        shutil.copy2(os.path.join(SETUP, f), main_dir)
    shutil.copy2(os.path.join(REPO, "tools", "WinSetup", "README-WINDOWS.txt"), main_dir)

    server_dir = os.path.join(STAGE, "server", N, "server")
    os.makedirs(server_dir)
    for f in ("relay.py", "setup-server.sh", "rdr2coop-relay.service", "README-SERVER.md"):
        shutil.copy2(os.path.join(REPO, "server", f), server_dir)

    tools_dir = os.path.join(STAGE, "tools", N)
    os.makedirs(tools_dir)
    for f in ("setup.py", "prepare-prefix.sh"):
        shutil.copy2(os.path.join(REPO, f), tools_dir)
    open(os.path.join(tools_dir, "README-INSTALLER.txt"), "w", newline="\n").write(
        "RDR2 Redux - Linux installer (optional download)\n"
        "==============================================================\n"
        "Unpack this in the same place as the main RDR2 Redux download: it goes into\n"
        "the same RDR2Redux folder.\n\n"
        "  setup.py           Linux (Steam + Proton) installer: python3 setup.py\n"
        "                     Installs ScriptHookRDR2 if missing (downloaded from its\n"
        "                     official site, checksum-checked), the co-op mod and its\n"
        "                     settings. The mod brings its own .NET.\n"
        "                     python3 setup.py --uninstall takes it out again.\n"
        "  prepare-prefix.sh  Gives a fresh Proton prefix .NET 4.8; only the\n"
        "                     ScriptHookRDR2DotNet setup needs it.\n")

    mod_zip = os.path.join(UP, f"RDR2Redux-{version}.zip")
    zipdir(os.path.join(STAGE, "main"), mod_zip)
    sign(mod_zip, pub)   # the ScriptHookRDR2DotNet build moves onto the loader from this zip (Updater.MoveToLoader)
    shutil.copy2(mod_zip, os.path.join(UP, "RDR2Redux-Latest.zip"))
    zipdir(os.path.join(STAGE, "server"), os.path.join(UP, f"RDR2Redux-Server-{version}.zip"), {"relay.py", "setup-server.sh"})
    zipdir(os.path.join(STAGE, "tools"), os.path.join(UP, f"RDR2Redux-Linux-Installer-{version}.zip"), {"setup.py", "prepare-prefix.sh"})

    shutil.copy2(BUILT, os.path.join(UP, "RDR2Coop.net9.dll"))
    sign(os.path.join(UP, "RDR2Coop.net9.dll"), pub)
    proto = re.search(r"public const int Version = (\d+);", read(os.path.join("src", "Net", "Protocol.cs"))).group(1)
    api = re.search(r"<Version>(.*)</Version>", read(os.path.join("api", "Api", "RDR2Coop.Api.csproj"))).group(1)
    bundle = check_bundle(api)
    first = section.split("- ", 1)[1].split("\n- ", 1)[0]
    notes = " ".join(line.strip() for line in first.split("\n"))
    open(os.path.join(UP, "latest.txt"), "w", newline="\n", encoding="utf-8").write(f"{version}\n{proto}\n{notes}\napi {api}\n")
    shutil.rmtree(STAGE)
    open(os.path.join(REPO, "tools", "bundle.lock"), "w", newline="\n", encoding="utf-8").write(f"api {api} {bundle}\n")

    for f in sorted(os.listdir(UP)):
        p = os.path.join(UP, f)
        print(f"{os.path.getsize(p):>10}  {f}  sha256 {hashlib.sha256(open(p, 'rb').read()).hexdigest()[:16]}")

    if a.draft:
        notes_path = os.path.join(REPO, "release", "notes.md")
        open(notes_path, "w", encoding="utf-8", newline="\n").write(
            f"Based on [RDR2 Co-op](https://github.com/BigCheeseThe3st/rdr2-coop) 0.9.0-beta.8.7; this fork isn't made "
            f"or supported by its author, so please report problems "
            f"[here](https://github.com/enzoCayetano/rdr2-redux/issues).\n\n"
            f"### Downloads\n"
            f"- **Don't want to deal with GitHub?** Use the **[One-Click Download & Interactive Setup Guide](https://enzocayetano.github.io/rdr2-redux/)**.\n"
            f"- **First time installing or stuck on CGNAT / port forwarding?** Follow the step-by-step [Install & Playit / Tailscale Guide](https://github.com/enzoCayetano/rdr2-redux/blob/main/INSTALL-GUIDE.md) (also included in the zip as `INSTALL-GUIDE.txt`).\n"
            f"- `RDR2Redux-{version}.zip` (also published as `RDR2Redux-Latest.zip`): the mod. On Windows, extract it anywhere and double-click `RDR2ReduxSetup.exe` "
            f"(see `README-WINDOWS.txt`): it finds the game, installs ScriptHookRDR2 and sets your co-op options in a simple setup window. By hand: "
            f"`RDR2Coop.asi` and the `RDR2Coop` folder go in the game folder and `scripts/RDR2Coop.ini` in the game's "
            f"`scripts` folder (keep your own ini if you have one), with ScriptHookRDR2 installed.\n"
            f"- `RDR2Redux-Server-{version}.zip`: the standalone server (optional).\n"
            f"- `RDR2Redux-Linux-Installer-{version}.zip`: `python3 setup.py` for Steam + Proton (unpack beside the mod zip).\n"
            f"- `RDR2Coop.net9.dll`, `latest.txt` and the `.sig` files are for the in-game update.\n\n"
            f"### Changes\n{section}\n")
        run("gh", "release", "create", f"v{version}", "-R", "enzoCayetano/rdr2-redux", "--draft", "--title", f"RDR2 Redux {version}",
            "--notes-file", notes_path, *[os.path.join(UP, f) for f in sorted(os.listdir(UP))])
        print(f"draft v{version} created: check it, then publish it as latest (not a pre-release)")


if __name__ == "__main__":
    main()
