"""Read the installed game assets in place. Requires UnityPy 1.25.2."""
from pathlib import Path
import json
import re
import sys
import UnityPy

data = Path(sys.argv[1]) / "SubnauticaZero_Data"
addressables = data / "StreamingAssets" / "aa"
bundles = addressables / "StandaloneWindows64"
catalog = (addressables / "catalog.json").read_bytes().lower()
sources = {
    2115: ("ExosuitJetUpgradeModule", 14),
    2117: ("ExosuitThermalReactorModule", 14),
    2131: ("SeaTruckUpgradeAfterburner", 19),
    2133: ("SeaTruckUpgradeEnergyEfficiency", 19),
    2135: ("SeaTruckUpgradeHorsePower", 19),
}

assets = UnityPy.load(str(data / "resources.assets"))
text = next(o.read().m_Script for o in assets.objects if o.type.name == "TextAsset" and o.peek_name() == "TechData")
text = re.sub(r"//[^\n]*", "", text)
entries = {e["techType"]: e for e in json.loads(re.sub(r",\s*([}\]])", r"\1", text))["entries"]}
assert all(i not in entries for i in range(28501, 28506))
for tid, (name, equipment) in sources.items():
    assert entries[tid]["equipmentType"] == equipment, name
    bundle, = bundles.glob(name.lower() + ".prefab_*.bundle")
    assert bundle.name.encode() in catalog, name
    objects = list(UnityPy.load(str(bundle)).objects)
    assert any(o.type.name == "GameObject" and o.peek_name() == name for o in objects), name
    assert any(o.type.name == "MeshRenderer" for o in objects), name
    print("PASS model reference", name)

ui, = bundles.glob("main.unity_*.bundle")
objects = UnityPy.load(str(ui))
slots = {}
for obj in objects.objects:
    if obj.type.name != "MonoBehaviour":
        continue
    raw = obj.get_raw_data()
    if not re.search(rb"ExosuitModule[1-4]|ExosuitArmLeft|ExosuitArmRight|SeaTruckModule[1-4]", raw):
        continue
    obj_id = int.from_bytes(raw[4:12], "little", signed=True)
    go = obj.assets_file.objects[obj_id].read()
    rt = go.m_Component[0].component.read()
    assert abs(rt.m_AnchorMin.x - 0.5) < 0.01 and abs(rt.m_AnchorMin.y - 0.5) < 0.01
    slots[go.m_Name] = (rt.m_AnchoredPosition.x, rt.m_AnchoredPosition.y, rt.m_SizeDelta.x, rt.m_SizeDelta.y, rt.m_Father.path_id)

for vehicle in ("SeaTruck", "Exosuit"):
    boxes = [slots[vehicle + "Module" + str(i)] for i in range(1, 5)]
    if vehicle == "Exosuit":
        boxes += [slots["ExosuitArmLeft"], slots["ExosuitArmRight"]]
    for i in (0, 2):
        a, b = boxes[i:i+2]
        assert a[2:] == b[2:]
        x, y = (a[0]+b[0])/2, (a[1]+b[1])/2
        for ox, oy, w, h, parent in boxes:
            assert parent == a[4]
            assert max(abs(ox-x) - (a[2]+w)/2, abs(oy-y) - (a[3]+h)/2) > 18.9
        boxes.append((x, y, *a[2:]))
    print("PASS two non-overlapping passive slot positions", vehicle)
print("UNVERIFIED in-game lighting, icons, final layout and interaction")
