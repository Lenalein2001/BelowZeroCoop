"""Optional offline check of an installed Tech Pistol bundle. Requires UnityPy.

    py -3.11 art/Pistol/check_local.py PATH_TO_BUNDLE

Read-only. Never import the original mod assembly or export its assets.
"""
from pathlib import Path
import hashlib
import math
import sys
import UnityPy
from UnityPy.helpers.MeshHelper import MeshHandler


def verify(path):
    source = (Path(__file__).resolve().parents[2] / "src/Shared/PistolModel.cs").read_text(encoding="utf-8-sig")
    digest = hashlib.sha256(path.read_bytes()).hexdigest().upper()
    expected = (Path(__file__).resolve().parents[2] / "src/Shared/PistolArtwork.cs").read_text(encoding="utf-8-sig")
    assert digest in expected and str(path.stat().st_size) in expected
    bundle = UnityPy.load(str(path))
    assert [a.unity_version for a in bundle.assets] == ["2019.4.36f1"]
    assert set(bundle.container) == {"assets/techpistol/techpistol.prefab", "assets/techpistol/icon.png"}
    icon = next(o.read() for o in bundle.objects if o.type.name == "Texture2D" and o.read().m_Name == "Icon")
    assert icon.image.size == (128, 128)
    assert next(t.read_typetree()["ikAimLeftArm"] for t in bundle.objects
                if t.type.name == "MonoBehaviour" and t.read(check_read=False).m_Script.read().m_ClassName == "PistolBehaviour") == 0
    transforms = {o.read().m_GameObject.read().m_Name: o.read()
                  for o in bundle.objects if o.type.name == "Transform"}
    gun = transforms["GunMain"]
    assert gun.m_Father.read().m_GameObject.read().m_Name == "HandGun"
    assert transforms["HandGun"].m_Father.read().m_GameObject.read().m_Name == "TechPistol"
    parts = {
        "GunMain": ("scifihandgun_4", 250, 220),
        "GunCylinder": ("scifihandgun_0", 133, 84),
        "GunTriggerCover": ("scifihandgun_1", 50, 28),
        "GunTrigger": ("scifihandgun_2", 76, 60),
        "TargetDisplay": ("rifle2", 96, 56),
    }
    filters = {o.read().m_GameObject.read().m_Name: o.read()
               for o in bundle.objects if o.type.name == "MeshFilter"}
    assert filters.keys() == parts.keys()
    surfaces = {o.read().m_GameObject.read().m_Name: o.read()
                for o in bundle.objects if o.type.name == "MeshRenderer"}
    point = transforms["Point"]
    assert point.m_Father.read().m_GameObject.read().m_Name == 'GunCylinder'
    origin = apply(transforms["GunCylinder"], values(point.m_LocalPosition))
    assert math.dist(origin, (0, 1.536, .9763)) < 1e-5
    # Compare the intended grip in the source model with BZ's native wrist.
    def place(pos):
        x, y, z = (a-b for a, b in zip(pos, origin))
        return x+.0064501, -.1343-z, .00578+y

    assert math.dist(place((0, 1.440, .744)), (.0064501, .098, -.09022)) < 1e-5
    vertices_checked = faces_checked = 0
    for name, (identifier, count, triangles) in parts.items():
        assert '"' + name + '"' in source
        part = transforms[name]
        if name != "GunMain":
            assert part.m_Father.read().m_GameObject.read().m_Name == "GunMain"
        mesh = filters[name].m_Mesh.read()
        assert mesh.m_IsReadable and mesh.m_Name == identifier
        handler = MeshHandler(mesh)
        handler.process()
        assert len(handler.m_Vertices) == len(handler.m_UV0) == len(handler.m_Normals) == len(handler.m_Tangents) == count
        faces = handler.get_triangles()[0]
        assert len(faces) == triangles and all(0 <= i < count for f in faces for i in f)
        surface = surfaces[name].m_Materials[0].read()
        assert surface.m_Name == "SciFiHandGun"
        vertices = [place(apply(part, p[:3])) for p in handler.m_Vertices]
        assert all(abs(x) < .060 and -.159 < y < .14 and -.16 < z < .113 for x, y, z in vertices)
        vertices_checked += len(vertices)
        faces_checked += len(faces)
    assert (vertices_checked, faces_checked) == (605, 448)
    textures = dict(surface.m_SavedProperties.m_TexEnvs)
    for slot in ("_MainTex", "_BumpMap", "_SpecTex", "_Illum"):
        texture = textures[slot].m_Texture.read()
        assert slot in source and (texture.m_Width, texture.m_Height) == (1024, 1024)
    print("PASS local icon, five render parts, 605 vertices, 448 faces, four maps, aperture and grip")


def values(p):
    return p.x, p.y, p.z


def apply(t, v):
    x, y, z = (a*b for a, b in zip(v, values(t.m_LocalScale)))
    r = t.m_LocalRotation
    u, v, w = values(r)
    a, b, c = v*z-w*y, w*x-u*z, u*y-v*x
    return (t.m_LocalPosition.x + x + 2*(r.w*a + v*c-w*b),
            t.m_LocalPosition.y + y + 2*(r.w*b + w*a-u*c),
            t.m_LocalPosition.z + z + 2*(r.w*c + u*b-v*a))


if __name__ == "__main__":
    verify(Path(sys.argv[1]))
