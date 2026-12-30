"""Read installed BZ game assets in place. Tested with UnityPy 1.25.4."""
from pathlib import Path
import json
import re
import struct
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
assert all(i not in entries for i in range(28501, 28514))
for tid, (name, equipment) in sources.items():
    assert entries[tid]["equipmentType"] == equipment, name
    bundle, = bundles.glob(name.lower() + ".prefab_*.bundle")
    assert bundle.name.encode() in catalog, name
    objects = list(UnityPy.load(str(bundle)).objects)
    assert any(o.type.name == "GameObject" and o.peek_name() == name for o in objects), name
    assert any(o.type.name == "MeshRenderer" for o in objects), name
    print("PASS model reference", name)

# These are runtime aliases. No images or meshes are extracted for distribution.
atlas, = bundles.glob("atlases_*.bundle")
items, = [a for a in UnityPy.load(str(atlas)).objects
          if a.type.name == "SpriteAtlas" and a.peek_name() == "Items"]
names = {s.lower() for s in items.read_typetree()["m_PackedSpriteNamesToIndex"]}
required = {name.lower() for name, _ in sources.values()} | {"locker", "smalllocker", "pictureframe"}
assert required <= names, required - names
print("PASS stock Items atlas contains all five upgrade and three furniture aliases")

frame, = bundles.glob("pictureframe.prefab_*.bundle")
assert frame.name.encode() in catalog
objects = list(UnityPy.load(str(frame)).objects)
by_id = {o.path_id: o for o in objects}
go = {o.peek_name():o.path_id for o in objects if o.type.name == "GameObject"}
scripts = {}
for o in objects:
    if o.type.name != "MonoBehaviour":
        continue
    raw = o.get_raw_data()
    script = by_id[struct.unpack_from("<q", raw, 20)[0]].read_typetree()["m_ClassName"]
    scripts[script] = (struct.unpack_from("<q", raw, 4)[0], raw)
for script in ("TechTag", "Constructable", "ConstructableBounds", "PrefabIdentifier", "PictureFrame"):
    assert scripts[script][0] == go["PictureFrame"]
assert struct.unpack_from("<i", scripts["Constructable"][1], 32)[0] == 1526
assert struct.unpack_from("<q", scripts["Constructable"][1], 40)[0] == go["mesh"]
renderer = by_id[struct.unpack_from("<q", scripts["PictureFrame"][1], 36)[0]].read_typetree()
assert renderer["m_GameObject"]["m_PathID"] == go["Screen"]
handler, events = scripts["GenericHandTarget"]
assert handler == go["Trigger"] and b"OnHandClick" in events and b"OnHandHover" in events
screen, = [o.read_typetree() for o in objects if o.type.name == "RectTransform"]
assert screen["m_GameObject"]["m_PathID"] == go["Screen"]
assert screen["m_LocalRotation"]["y"] == 1 and screen["m_LocalRotation"]["w"] == 0
assert abs(screen["m_LocalPosition"]["z"] - .0125) < .00001
width, height = (screen["m_LocalScale"][k] for k in ("x", "y"))
assert abs(width / height - 840 / 450) < .01
colliders = [o.read_typetree() for o in objects if o.type.name == "BoxCollider"]
assert {box["m_IsTrigger"] for box in colliders} == {True, False}
for box in colliders:
    assert box["m_GameObject"]["m_PathID"] == handler
    for axis, length in (("x", width), ("y", height)):
        assert abs(box["m_Center"][axis]) + length / 2 < box["m_Size"][axis] / 2
print("PASS native wall mount, preview model, screen aspect ratio, hand targets and full collider coverage")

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
