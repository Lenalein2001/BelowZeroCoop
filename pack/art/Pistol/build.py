"""Blender 5.3: blender -b --factory-startup --python art/Pistol/build.py

Original pressure-sealed tool, dimensioned in millimetres. +X fires, Z is up.
The origin is the beam socket. No game mesh or texture is an input.
"""
from pathlib import Path
import math
import struct
import bpy
import bmesh
from mathutils import Vector

HERE = Path(__file__).resolve().parent
OUT = HERE.parents[1] / 'src' / 'Pistol' / 'TechPistol.mesh'
bpy.ops.wm.read_factory_settings(use_empty=True)
# sRGB, gloss, metallic, emission. These slots travel with the geometry.
palette = [
    ('Porcelain', 'e2edf2', 165, 34, 0),
    ('Carbon', '1d2c3b', 87, 30, 0),
    ('Titanium', '547389', 181, 178, 0),
    ('Pulse', '3cebff', 201, 28, 2),
    ('Rescue', 'ff9e21', 141, 18, 0),
    ('Arc', 'd4ffff', 220, 0, 3),
]
white, black, steel, cyan, amber, hot = range(6)
parts = []


def part(vertices, faces, slot, bevel):
    mesh = bpy.data.meshes.new('Casting')
    mesh.from_pydata(vertices, [], faces)
    bm = bmesh.new()
    bm.from_mesh(mesh)
    bmesh.ops.recalc_face_normals(bm, faces=list(bm.faces))
    if bevel:
        bmesh.ops.bevel(bm, geom=list(bm.edges), offset=bevel*.88, segments=2,
                        affect='EDGES', clamp_overlap=True, profile=0.56)
    bm.to_mesh(mesh)
    bm.free()
    mesh.update()
    assert not mesh.validate()
    obj = bpy.data.objects.new(palette[slot][0], mesh)
    bpy.context.collection.objects.link(obj)
    for face in mesh.polygons:
        face.use_smooth = True
    normal = obj.modifiers.new('Panel normals', 'WEIGHTED_NORMAL')
    normal.weight = 50
    parts.append((obj, slot))


def shell(slot, outline, width, bevel=1.5, center=0):
    """Side profile of an injection moulded part, extruded across the tool."""
    n = len(outline)
    rings = [(x, center + side * width / 2, z) for side in (-1, 1) for x, z in outline]
    sides = [(i, (i+1) % n, (i+1) % n+n, i+n) for i in range(n)]
    part(rings, [tuple(range(n)), tuple(range(n, 2*n)), *sides], slot, bevel)


def pad(slot, x, z, length, height, width, bevel, y=0, rake=0):
    a, b = length / 2, height / 2
    shell(slot, [(x-a-rake, z-b), (x+a-rake, z-b),
                 (x+a+rake, z+b), (x-a+rake, z+b)], width, bevel, y)


def lathe(slot, x, y, z, radius, length, axial=False, bevel=1, count=24):
    verts = []
    for side in (-1, 1):
        for i in range(count):
            angle = 2 * math.pi * i / count
            a, b = radius * math.cos(angle), radius * math.sin(angle)
            c = side * length / 2
            verts.append((x+c, y+a, z+b) if axial else (x+a, y+c, z+b))
    walls = [(i, (i+1) % count, (i+1) % count+count, i+count) for i in range(count)]
    part(verts, [tuple(range(count)), tuple(range(count, 2*count)), *walls], slot, bevel)


# The grip rake follows the donor tool's rear-hand centreline. A continuous
# dark chassis carries the segmented glove pads, keyed base and trigger.
shell(black, [(-353, -47), (-281, -52), (-311, -154), (-364, -147)], 40, 6)
shell(steel, [(-362, -143), (-309, -149), (-298, -166), (-306, -176),
              (-367, -172), (-376, -162)], 50, 4)
pad(black, -336, -173, 53, 8, 41, 2)
for side in (-1, 1):
    for i in range(4):
        pad(steel, -315-i*6, -72-i*19, 42, 14, 5, 2, side*20, 2)
    pad(cyan, -335, -159, 38, 6, 3, 1.2, side*25, 1)
    pad(black, -335, -159, 47, 11, 3, 1.4, side*24)
shell(black, [(-289, -96), (-230, -91), (-208, -64), (-209, -45),
              (-194, -45), (-198, -67), (-225, -103), (-294, -108)], 19, 3)
shell(steel, [(-275, -50), (-254, -52), (-265, -70), (-261, -83),
              (-274, -76)], 16, 2)
shell(amber, [(-269, -56), (-253, -56), (-261, -70), (-259, -79),
              (-266, -73)], 18, 1.5)

# Insulated spine and pressure casing with a keyed service door.
shell(black, [(-389, -27), (-389, 32), (-366, 53), (-269, 59),
              (-216, 43), (-109, 38), (-87, 19), (-93, -23),
              (-125, -41), (-213, -42), (-247, -60), (-350, -61)], 72, 7)
shell(white, [(-394, 23), (-372, 51), (-309, 69), (-257, 65),
              (-224, 41), (-251, -31), (-278, -52), (-365, -49),
              (-394, -25)], 84, 6)
shell(steel, [(-365, 54), (-308, 74), (-259, 70), (-233, 52),
              (-237, 48), (-302, 61), (-365, 48)], 47, 3)
shell(black, [(-352, 58), (-313, 78), (-255, 74), (-242, 64),
              (-303, 65)], 34, 2)
pad(cyan, -289, 76, 33, 3, 12, 1)
shell(steel, [(-394, 31), (-379, 40), (-374, -40), (-397, -24)], 62, 4)
pad(black, -396, 3, 11, 47, 44, 4)
for i in range(3):
    pad(cyan, -402, -8+i*11, 3, 5, 25-i*4, 1)

# Opposed capacitor inspection windows. The stepped bezel protects the glass.
for radius, depth, slot in [(49, 88, black), (43, 95, steel), (38, 98, black),
                            (32, 101, cyan), (26, 104, steel), (22, 107, black),
                            (18, 109, cyan), (11, 111, hot)]:
    lathe(slot, -310, 0, 9, radius, depth, bevel=1.2, count=32)
for side in (-1, 1):
    pad(amber, -372, 0, 14, 26, 5, 2, side*42, 5)
    for x, z in [(-363, 34), (-362, -30), (-255, 31), (-266, -24)]:
        lathe(steel, x, side*42, z, 4.5, 3, bevel=.6, count=8)
        lathe(black, x, side*43.5, z, 2, 1, bevel=0, count=6)

# Twin shrouds around a recessed induction channel.
shell(white, [(-237, 38), (-213, 59), (-116, 52), (-92, 26), (-103, 13),
              (-218, 16), (-238, -24), (-245, -17)], 80, 4)
shell(steel, [(-231, -35), (-215, -11), (-105, -11), (-97, -25),
              (-123, -47), (-208, -53)], 78, 4)
for side in (-1, 1):
    pad(cyan, -164, 3, 112, 8, 5, 1.5, side*36)
    pad(amber, -162, 39, 68, 9, 4, 1.6, side*40, 4)
    for i in range(3):
        pad(black, -146-i*15, -29-i, 9, 18, 3, 1, side*39, 4)
pad(black, -152, 51, 84, 8, 29, 3)
for i in range(4):
    pad(steel, -177+i*16, 55, 10, 4, 23, 1.6)

# Focus coil, hot centre and separate upper and lower ceramic prongs.
for x, radius, length, slot in [(-99, 38, 29, black), (-91, 36, 8, cyan),
                                 (-83, 35, 10, steel), (-60, 22, 42, black),
                                 (-53, 23, 8, cyan), (-43, 23, 6, steel), (-37, 19, 9, cyan), (-30, 17, 11, steel),
                                 (-22, 13, 11, black), (-13, 10, 10, cyan),
                                 (-5, 6, 10, hot)]:
    lathe(slot, x, 0, 0, radius, length, True, 1.2)
for side in (-1, 1):
    def rail(slot, points, width, radius):
        shell(slot, [(x, side*z) for x, z in points], width, radius)
    rail(black, [(-87, 18), (-82, 40), (-29, 39), (-10, 29), (-14, 19)], 36, 3)
    rail(white, [(-80, 31), (-77, 44), (-34, 43), (-8, 30), (-12, 24), (-37, 30)], 40, 2)
    rail(cyan, [(-71, 23), (-68, 29), (-32, 29), (-14, 23), (-17, 20)], 37, 1)

# One record per split normal. Write signed twentieths of mm and SNORM8 normals.
def export():
    slots = [[] for _ in palette]
    records = {}
    graph = bpy.context.evaluated_depsgraph_get()
    for obj, slot in parts:
        data = obj.evaluated_get(graph).data
        data.calc_loop_triangles()
        for tri in data.loop_triangles:
            corners = [tuple(round(v*20) for v in data.vertices[i].co) for i in tri.vertices]
            if len(set(corners)) < 3:
                continue
            for loop in tri.loops:
                position = data.vertices[data.loops[loop].vertex_index].co
                normal = data.corner_normals[loop].vector
                record = tuple(round(v*20) for v in position) + tuple(round(v*127) for v in normal)
                slots[slot].append(records.setdefault(record, len(records)))
    with OUT.open('wb') as f:
        f.write(struct.pack('<4sHB', b'BZP1', len(records), len(slots)))
        for record in records:
            f.write(struct.pack('<3h3b', *record))
        for (_, rgb, gloss, metal, emission), indices in zip(palette, slots):
            f.write(bytes.fromhex(rgb))
            f.write(struct.pack('<3BH', gloss, metal, emission, len(indices)))
            f.write(struct.pack(f'<{len(indices)}H', *indices))
    print(len(records), 'vertices,', sum(map(len, slots)) // 3, 'triangles')


def import_mesh():
    with OUT.open('rb') as f:
        magic, count, slots = struct.unpack('<4sHB', f.read(7))
        assert magic == b'BZP1' and slots == len(palette)
        records = list(struct.iter_unpack('<3h3b', f.read(count * 9)))
        vertices = [Vector(r[:3])/20 for r in records]
        normals = [Vector(r[3:]).normalized() for r in records]
        triangles, materials, indices = [], [], []
        for slot in range(slots):
            r, g, b, gloss, metal, emission, n = struct.unpack('<6BH', f.read(8))
            assert n % 3 == 0 and n > 0
            faces = list(struct.iter_unpack('<3H', f.read(n*2)))
            for a, b1, c in faces:
                normal = (vertices[b1]-vertices[a]).cross(vertices[c]-vertices[a])
                assert normal.length > 1e-5 and normal.dot(normals[a]+normals[b1]+normals[c]) > 0, (a,b1,c,normal,vertices[a],vertices[b1],vertices[c],slot)
            triangles.extend(faces)
            indices.extend([slot]*len(faces))
            mat = bpy.data.materials.new(palette[slot][0])
            mat.use_nodes = True
            inputs = mat.node_tree.nodes.get('Principled BSDF').inputs
            color = [pow(v/255, 2.2) for v in (r, g, b)] + [1]
            inputs['Base Color'].default_value = color
            inputs['Metallic'].default_value = metal/255
            inputs['Roughness'].default_value = 1-gloss/255
            inputs['Emission Color'].default_value = color
            inputs['Emission Strength'].default_value = emission
            materials.append(mat)
        assert f.read() == b''
    mesh = bpy.data.meshes.new('Round trip')
    mesh.from_pydata(vertices, [], triangles)
    for mat in materials:
        mesh.materials.append(mat)
    for face, index in zip(mesh.polygons, indices):
        face.material_index = index
        face.use_smooth = True
    mesh.normals_split_custom_set_from_vertices(normals)
    assert not mesh.validate()
    return mesh


def preview(mesh):
    scene = bpy.context.scene
    scene.render.engine = 'CYCLES'
    scene.cycles.samples = 8
    scene.cycles.use_denoising = True
    scene.world = bpy.data.worlds.new('Studio')
    scene.world.color = (.14, .21, .29)
    scene.world.use_nodes = True
    world = scene.world.node_tree
    bg = world.nodes.get('Background')
    bg.inputs[0].default_value = (.31, .45, .58, 1)
    mix = world.nodes.new('ShaderNodeMixRGB')
    mix.inputs[1].default_value = (.31, .45, .58, 1)
    mix.inputs[2].default_value = (.015, .034, .059, 1)
    world.links.new(world.nodes.new('ShaderNodeLightPath').outputs['Is Camera Ray'], mix.inputs[0])
    world.links.new(mix.outputs[0], bg.inputs[0])
    for location, power, size, tint in [
            ((-180, -400, 600), 4500000, 500, (.90, .95, 1)),
            ((300, -70, 180), 1700000, 330, (1, .84, .64)),
            ((-160, 300, 240), 5200000, 360, (.44, .75, 1))]:
        bpy.ops.object.light_add(type='AREA', location=location)
        light = bpy.context.object
        light.rotation_euler = (-light.location).to_track_quat('-Z', 'Y').to_euler()
        light.data.energy = power
        light.data.shape = 'DISK'
        light.data.size = size
        light.data.color = tint
    bpy.ops.object.camera_add(location=(0, -1100, 0), rotation=(math.pi/2, 0, 0))
    scene.camera = bpy.context.object
    scene.camera.data.type = 'ORTHO'
    scene.camera.data.ortho_scale = 598
    scene.camera.data.clip_end = 3000
    for x, z, azimuth, tilt, scale in [(-35, 119, -.57, -.17, 1.1), (64, -108, 2.5, .28, .78)]:
        obj = bpy.data.objects.new('Pistol', mesh)
        bpy.context.collection.objects.link(obj)
        obj.rotation_euler = (tilt, -.14, azimuth)
        obj.scale = (scale,)*3
        obj.location = Vector((x, 0, z)) - obj.rotation_euler.to_matrix() @ Vector((-202, 0, -35))*scale
    scene.render.resolution_x = 900
    scene.render.resolution_y = 840
    scene.render.resolution_percentage = 100
    scene.render.filepath = str(HERE / 'Preview.png')
    bpy.ops.render.render(write_still=True)


export()
for obj, _ in parts:
    bpy.data.objects.remove(obj, do_unlink=True)
preview(import_mesh())
