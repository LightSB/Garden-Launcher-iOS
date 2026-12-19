#!/usr/bin/env python3
"""Repack the upstream Standard (iOS 16-27) Garden Launcher IPA with a
locally compiled SDVModGarden framework binary (adds Simplified Chinese).

Why repack instead of a full build: the full packaging pipeline needs the
base SDViosport runtime IPA and patched runtime DLLs, which are not in this
repository. The upstream Standard release IPA already contains all of those,
so CI only recompiles the open-source native launcher (ModGarden/Embedded.m)
and swaps the framework binary, leaving every other file untouched.

Usage: repack_zh_ipa.py <upstream.ipa> <compiled SDVModGarden dylib> <output.ipa>
Signing is done by the caller (codesign ad-hoc in CI; users re-sign with
their own certificate / SideStore / AltStore as with the upstream IPA).
"""
import os
import shutil
import sys
import tempfile
import zipfile
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
import package_embedded as pe  # reuse prepare_binary (sig capacity etc.)

APP = "Payload/SDViOS.app/"
FW_BIN = APP + "Frameworks/SDVModGarden.framework/SDVModGarden"


def main() -> None:
    upstream, dylib, output = (Path(a) for a in sys.argv[1:4])
    with tempfile.TemporaryDirectory() as tmp:
        root = Path(tmp)
        with zipfile.ZipFile(upstream) as z:
            if FW_BIN not in z.NameToInfo:
                raise SystemExit(f"{FW_BIN} not found in {upstream}")
            modes = {i.filename: (i.external_attr >> 16) for i in z.infolist()}
            z.extractall(root)
        target = root / FW_BIN
        target.write_bytes(dylib.read_bytes())
        pe.prepare_binary(target, sig_capacity=48 * 1024)

        # Localize the two bundled C# mods by rewriting ldstr operands in
        # their DLLs (scripts/ilpatch, Mono.Cecil). Recompiling them in CI
        # is impossible (proprietary game DLL references), but IL string
        # replacement needs no references. SDVMobileControls picks en/vi via
        # GardenLang.L(en, vi): with language=zh it returns the en slot,
        # which we replace with Chinese; Vietnamese stays intact.
        import subprocess as sp

        ilpatch = Path(__file__).resolve().parent / "ilpatch"
        mod_dlls = [
            (APP + "Frameworks/SDVModGarden.framework/BundledMods/"
             "SDVMobileControls/SDVMobileControls.dll", "mobile_zh.json"),
            (APP + "Mods/SDViOSTouchControls/SDViOSTouchControls.dll",
             "touch_zh.json"),
            (APP + "Mods/SDViOSTouchControls/SDViOSTouchControlsMod.dll",
             "touch_zh.json"),
            # SMAPI console messages, including the boot-progress
            # lines ("Loading mods...", "Mods loaded and ready!").
            # The launcher's progress parser matches both the English
            # and Chinese forms, so translating them is safe.
            (APP + "Frameworks/SDVModGarden.framework/BundledSMAPI/"
             "StardewModdingAPI.dll", "smapi_zh.json"),
            # Main app assembly: the "game files not found" setup page
            # shown before PC game files are imported lives in
            # SDViOS.dll (AppDelegate), not in the ModGarden launcher.
            # It has no .aotdata (interpreted IL), so ldstr replacement
            # is the same safe operation as for the mods above.
            (APP + "SDViOS.dll", "setup_zh.json"),
        ]
        if shutil.which("dotnet") and ilpatch.is_dir():
            for rel, dict_name in mod_dlls:
                dll_path = root / rel
                if not dll_path.is_file():
                    print(f"ilpatch skipped, missing {rel}")
                    continue
                patched = dll_path.with_suffix(".patched.dll")
                # Extra args are assembly search dirs for Cecil:
                # SMAPI metadata references MonoGame (app root) and
                # smapi-internal DLLs when writing.
                sp.run(
                    ["dotnet", "run", "--project", str(ilpatch), "--",
                     str(dll_path), str(ilpatch / dict_name), str(patched),
                     str(root / APP),
                     str(root / APP / "Frameworks/SDVModGarden.framework"
                         / "BundledSMAPI" / "smapi-internal")],
                    check=True,
                )
                os.replace(patched, dll_path)
        else:
            print("ilpatch skipped: dotnet not available")

        # SMAPI's own i18n: upstream zh.json only translates the date
        # format (rest is TODO English). Ship a full translation so the
        # Generic Mod Config Menu SMAPI section is Chinese when the
        # game language is Chinese. Changing StardewModdingAPI.dll
        # above also changes its hash, which makes the launcher
        # re-sync smapi-internal (including this file) on next launch.
        zh_i18n_src = ilpatch / "smapi_i18n_zh.json"
        zh_i18n_dst = (root / APP / "Frameworks/SDVModGarden.framework"
                       / "BundledSMAPI" / "smapi-internal" / "i18n"
                       / "zh.json")
        if zh_i18n_src.is_file() and zh_i18n_dst.is_file():
            zh_i18n_dst.write_bytes(zh_i18n_src.read_bytes())
            print("SMAPI i18n zh.json replaced with full translation")
        else:
            print("SMAPI i18n zh.json not replaced (missing source/target)")

        app = root / APP
        # Ad-hoc sign inside-out so the IPA is installable by re-signing tools.
        import subprocess

        def sign(path: Path) -> None:
            # Upstream framework bundles may lack Info.plist, making codesign
            # reject the directory ("invalid or unsupported format for
            # signature"). Users re-sign the whole IPA anyway, so a failed
            # ad-hoc sign here is a warning, not a build failure.
            result = subprocess.run(
                ["codesign", "--force", "--sign", "-", "--timestamp=none", str(path)],
                capture_output=True,
                text=True,
            )
            if result.returncode != 0:
                print(f"codesign skipped for {path.name}: {result.stderr.strip()}")

        # Sign the replaced binary itself first.
        sign(target)
        for p in sorted(app.rglob("*"), key=lambda p: -len(p.parts)):
            if p.is_dir() and p.suffix in (".framework", ".appex", ".app"):
                sign(p)
            elif p.is_file() and p.suffix == ".dylib":
                sign(p)
        sign(app)

        pending = output.with_suffix(".building.ipa")
        with zipfile.ZipFile(pending, "w", compression=zipfile.ZIP_DEFLATED, compresslevel=9) as out:
            for p in sorted(root.rglob("*")):
                if not p.is_file():
                    continue
                name = p.relative_to(root).as_posix()
                entry = zipfile.ZipInfo.from_file(p, name)
                entry.compress_type = zipfile.ZIP_DEFLATED
                entry.create_system = 3
                mode = modes.get(name) or 0o100644
                if name == FW_BIN:
                    mode = 0o100755
                entry.external_attr = mode << 16
                out.writestr(entry, p.read_bytes(), compresslevel=9)
        with zipfile.ZipFile(pending) as check:
            assert check.testzip() is None
            assert FW_BIN in check.NameToInfo
        os.replace(pending, output)
        print(f"Wrote {output} ({output.stat().st_size / 1048576:.1f} MiB)")


if __name__ == "__main__":
    main()
