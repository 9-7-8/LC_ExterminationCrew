"""python -I tools/package_release.py
Builds the mod in Release, checks the DLL has no test code, then makes the Thunderstore-format package
release/Extermination_Crew-<version>.zip. It never posts anything. With --check it stops after the build and the test-code check."""
import glob, json, os, re, struct, subprocess, sys, zipfile

R = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
at = lambda *p: os.path.join(R, *p)
src = at("src", "ExterminationCrew")
version = re.search(r"<Version>([0-9.]+)</Version>", open(os.path.join(src, "ExterminationCrew.csproj"), encoding="utf-8").read()).group(1)
assert f'Version = "{version}"' in open(os.path.join(src, "Plugin.cs"), encoding="utf-8").read(), "Plugin.cs has another version"
assert re.search(rf"^## {re.escape(version)}$", open(at("release", "CHANGELOG.md"), encoding="utf-8").read(), re.M), "no changelog entry for " + version
# A mod has to do something when it's installed
assert 'Config.Bind("General", "Enabled", true,' in open(os.path.join(src, "Plugin.cs"), encoding="utf-8").read(), "it's off by default"

manifest = {
    "name": "Extermination_Crew",
    "version_number": version,
    "website_url": "https://github.com/9-7-8/LC_ExterminationCrew",
    "description": "Hunt monsters for scrap: every kill drops vanilla scrap, half the floor scrap, monsters stop spawning at 10 PM, and a crew that clears a moon gets a reward in silver bars by dropship at the Company. Terminal count, API.",
    "dependencies": ["BepInEx-BepInExPack-5.4.2305", "9_7_8-Silver_Bars-0.1.0"],
}
assert len(manifest["description"]) <= 250, len(manifest["description"])

with open(at("release", "icon.png"), "rb") as f:
    assert struct.unpack(">II", f.read(24)[16:24]) == (256, 256), "the icon must be 256x256"

dll = os.path.join(src, "bin", "Release", "netstandard2.1", "ExterminationCrew.dll")
subprocess.run(["dotnet", "build", "-c", "Release", src, "-v", "q", "-nologo"], check=True)
for s in glob.glob(os.path.join(src, "*.cs")) + [os.path.join(src, "ExterminationCrew.csproj")]:
    assert os.path.getmtime(dll) >= os.path.getmtime(s), "build again: " + os.path.basename(s) + " is newer than the DLL"

# No test harness in a release build (Thunderstore's rule).
TEST_WORDS = ("Compare", "SelfTest", "TestLog", "Smoke")
ilspy = os.path.join(os.path.expanduser("~"), ".dotnet", "tools", "ilspycmd")
listing = subprocess.run([ilspy, "-l", "c", dll], capture_output=True, text=True, check=True).stdout
classes = [l.split(None, 1)[1] for l in listing.splitlines() if l.startswith("Class ")]
assert "ExterminationCrew.Plugin" in classes, "ilspycmd listed no classes: " + listing
test_code = [c for c in classes if any(w in c for w in TEST_WORDS)]
assert not test_code, "the release DLL has test code: " + ", ".join(test_code)
# and in the decompiled code: no test flags
code = subprocess.run([ilspy, dll], capture_output=True, text=True, encoding="utf-8", errors="replace")
assert code.returncode == 0 and "class Plugin" in code.stdout, "ilspycmd could not decompile the DLL: " + code.stderr[-300:]
found = sorted(set(re.findall(r"--ec-test|--ec-company|EC FACT|EC PASS|SelfTest|NoHurt|EndOfDayChecks", code.stdout)))
assert not found, "the release DLL has test code in it: " + ", ".join(found)
print("no test code in the release DLL (" + str(len(classes)) + " classes)")
if "--check" in sys.argv: sys.exit(0)

out = at("release", f"Extermination_Crew-{version}.zip")
with zipfile.ZipFile(out, "w", zipfile.ZIP_DEFLATED) as z:
    z.writestr("manifest.json", json.dumps(manifest, indent=2))
    for name in ("icon.png", "README.md", "CHANGELOG.md"): z.write(at("release", name), name)
    z.write(at("LICENSE"), "LICENSE")
    z.write(dll, "BepInEx/plugins/ExterminationCrew/ExterminationCrew.dll")
    z.write(os.path.join(src, "monsters.json"), "BepInEx/plugins/ExterminationCrew/monsters.json")   # the monster database (MonsterDatabase.cs)
print("PACKAGE", out, os.path.getsize(out) // 1024, "KB; description", len(manifest["description"]), "characters")
expected = {"manifest.json", "icon.png", "README.md", "CHANGELOG.md", "LICENSE", "BepInEx/plugins/ExterminationCrew/ExterminationCrew.dll", "BepInEx/plugins/ExterminationCrew/monsters.json"}
with zipfile.ZipFile(out) as z:
    assert set(z.namelist()) == expected, z.namelist()   # nothing from the game or other mods
    for i in z.infolist():
        print("  ", i.filename, i.file_size)
        data = z.read(i).lower()
        for word in (b"is" + b"abe", b"ix" + b"ora", b"herr" + b"ick"):
            assert word not in data and word.decode().encode("utf-16-le") not in data, (i.filename, "contains a private name")
print("no private names in the package")
