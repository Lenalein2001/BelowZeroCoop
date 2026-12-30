"""Run one Integration.exe test with the installed Mono VM. No game/player entry point."""
import ctypes as C
from pathlib import Path
import os
import shutil
import sys

game, scratch, mode = Path(sys.argv[1]), Path(sys.argv[2]), sys.argv[3]
if mode not in {"settings", "vortex", "steam", "updates", "ports", "readouts", "managed", "dependencies", "bridge", "guestbridge", "nautilus", "hooks", "loader", "startup", "gameplay", "pistol", "sortbulk", "workshop", "autosort", "custom", "docks", "model", "survival"}:
    raise ValueError(mode)
work = Path(__file__).resolve().parents[1]
vm = game / "MonoBleedingEdge"
managed = game / "SubnauticaZero_Data" / "Managed"
stage = scratch / "mono"
lib = stage / "lib" / "mono" / "4.5"
lib.mkdir(parents=True, exist_ok=True)
# Only framework files go on the VM's automatic search path. Integration
# supplies the game libraries and throwing substitutes for Unity native imports.
for file in managed.glob("*.dll"):
    if file.name.startswith(("System.", "Mono.")) or file.name in {"mscorlib.dll","netstandard.dll","Microsoft.CSharp.dll"}:
        dest = lib / file.name
        if not dest.exists():
            shutil.copyfile(file, dest)
exe = work / "tests" / "bin" / "Integration" / "Release" / "net472" / "Integration.exe"
mp = Path(sys.argv[4]) if len(sys.argv)>4 else Path(os.environ["APPDATA"]) / ".botbenson" / "Subnautica Below Zero" / "Game"
bep = game / ("BepInEx.solo" if (game / "BepInEx.solo").exists() else "BepInEx")
if len(sys.argv)>6:
    bep = Path(sys.argv[6]).resolve(strict=True)
elif mode == "guestbridge":
    raise ValueError("Supply the guest runtime folder after the plugin path.")
pack = Path(sys.argv[5]) if len(sys.argv)>5 else work / "src" / "bin" / "BelowZeroCoopMods" / "Release" / "net472"
args = [exe, mode, pack, mp / "Core", mp / "Dependencies", mp / "Plugins", managed, mp,
        bep / "plugins" / "SubnauticaMap_BZ"]
os.environ["BZ_TEST_SCRATCH"] = str(scratch)
os.environ["MONO_PATH"] = str(lib)
os.chdir(stage)
C.windll.kernel32.SetErrorMode(0x0003)
runtime = C.CDLL(str(vm / "EmbedRuntime" / "mono-2.0-bdwgc.dll"))
P, S = C.c_void_p, C.c_char_p
def method(name, result, *params):
    fn = getattr(runtime, name)
    fn.argtypes, fn.restype = params, result
    return fn

method("mono_set_dirs", None, S, S)(bytes(stage / "lib"), bytes(vm / "etc"))
method("mono_config_parse", None, S)(None)
domain = method("mono_jit_init_version", P, S, S)(b"BelowZeroOfflineChecks", b"v4.0.30319")
if not domain:
    raise RuntimeError("Mono initialization failed")
assembly = method("mono_domain_assembly_open", P, P, S)(domain, bytes(exe))
if not assembly:
    raise RuntimeError("Integration harness missing")
argv = (S * (len(args)+1))(*(str(a).encode() for a in args), None)
result = method("mono_jit_exec", C.c_int, P, P, C.c_int, C.POINTER(S))(domain, assembly, len(args), argv)
method("mono_jit_cleanup", None, P)(domain)
sys.exit(result)
