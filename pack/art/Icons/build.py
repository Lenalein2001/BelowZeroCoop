"""Build the Eleven Below Zero inventory renders. Blender 5.3, +Z up, front -Y.
Studio modelling units are pixels at an orthographic field width of 128.
All geometry is procedural except the pack's own BZP1 fallback pistol.
"""
import bpy
import bmesh
import math
import sys
import struct
from mathutils import Vector
from pathlib import Path
from math import sin, cos, pi

args = sys.argv[sys.argv.index('--')+1:]
out, pistol = map(Path, args[:2])
only = set(args[2:])
bpy.ops.wm.read_factory_settings(use_empty=True)
sc = bpy.context.scene
sc.render.engine = 'CYCLES'
sc.cycles.samples = 16
sc.cycles.use_denoising = True
sc.cycles.max_bounces = 3
sc.cycles.seed = 111
sc.render.film_transparent = True
sc.display_settings.display_device = 'sRGB'
sc.render.resolution_x = sc.render.resolution_y = 384
sc.render.resolution_percentage = 100
sc.render.image_settings.file_format = 'PNG'
sc.render.image_settings.color_mode = 'RGBA'
sc.render.image_settings.color_depth = '8'
sc.render.image_settings.compression = 35
sc.view_settings.view_transform = 'AgX'
sc.view_settings.look = 'AgX - Very High Contrast'
sc.world = bpy.data.worlds.new('Icy water')
sc.world.use_nodes = True
sc.world.node_tree.nodes.get('Background').inputs[0].default_value = (.19, .28, .52, 1)
sc.world.node_tree.nodes.get('Background').inputs[1].default_value = .46

def make_material(name, rgb, rough=.27, metal=.28, glow=0):
    m = bpy.data.materials.new(name)
    m.use_nodes = True
    v = m.node_tree.nodes.get('Principled BSDF').inputs
    color = [pow(c/255,2.2) for c in bytes.fromhex(rgb)] + [1]
    v['Base Color'].default_value = color
    v['Roughness'].default_value = rough
    v['Metallic'].default_value = metal
    if glow:
        v['Emission Color'].default_value = color
        v['Emission Strength'].default_value = glow
    return m

navy = make_material('Abyss','12355B',.24,.46)
black = make_material('Rubber','252C39',.39,.24)
glass = make_material('Windshield','0A355A',.15,.42)
steel = make_material('Anodized steel','738AA6',.22,.7)
blue = make_material('Ceramic blue','087BAB',.27,.23)
pale = make_material('Ice trim','C8E7F5',.19,.47)
white = make_material('Porcelain','E3DDD6',.29,.34)
charcoal = make_material('Titanium','354059',.25,.62)
cyan = make_material('Signal','0DD8E9',.22,.09,.75)
mint = make_material('Aqua','20FFCE',.29,.08,.75)
gold = make_material('Amber','FFA100',.24,.32,.72)
yellow = make_material('Thruster','FFCA12',.22,.22,.85)
warm = make_material('Safety','E15C08',.27,.22)
hot = make_material('Bright','A2FAFF',.25,.1,1.1)

def new(thing, name, data):
    obj = bpy.data.objects.new(name, data)
    sc.collection.objects.link(obj)
    obj.location = thing
    return obj

def lamp(pos,energy,width,height,rgb):
    light = bpy.data.lights.new('Softbox','AREA')
    light.energy = energy
    light.shape = 'RECTANGLE'
    light.size = width
    light.size_y = height
    light.color = rgb
    n = new(pos,'Studio',light)
    n.rotation_euler = (-n.location).to_track_quat('-Z','Y').to_euler()

lamp((-110,-130,170),315000,174,88,(.96,.97,1))
lamp((121,-95,42),136000,25,210,(.53,.69,1))
lamp((30,94,99),353000,167,40,(.35,.69,1))
lamp((-140,24,10),174000,30,163,(.64,.96,1))
lamp((5,-98,-97),38000,120,26,(.3,.57,1))
lamp((0,-134,49),47200,41,20,(.48,.67,1))
cam = new((0,-550,0),'Inventory camera',bpy.data.cameras.new('Ortho'))
sc.camera=cam
cam.rotation_euler=(pi/2,0,0)
cam.data.type='ORTHO'
cam.data.ortho_scale=128
cam.data.clip_end=1200
objlist=[]

def mesh(mat,verts,faces,radius=0):
    m = bpy.data.meshes.new(mat.name)
    m.from_pydata(verts,[],faces)
    bm = bmesh.new()
    bm.from_mesh(m)
    bmesh.ops.recalc_face_normals(bm, faces=list(bm.faces))
    if radius:
        bmesh.ops.bevel(bm, geom=list(bm.edges), offset=radius, segments=4,
                        affect='EDGES', clamp_overlap=True, profile=.57)
    bm.to_mesh(m)
    bm.free()
    m.update()
    assert not m.validate()
    o = new((0,0,0),mat.name,m)
    m.materials.append(mat)
    for face in m.polygons:
        face.use_smooth=True
    if radius:
        o.modifiers.new('Face highlights','WEIGHTED_NORMAL').weight=60
    objlist.append(o)
    return o

def group(n=0, tilt=0, spin=0, yaw=0, shift=(0,0,0)):
    from mathutils import Euler
    rot=Euler((tilt,spin,yaw)).to_matrix()
    for o in objlist[n:]:
        o.location = rot @ o.location + Vector(shift)
        o.rotation_euler = (rot @ o.rotation_euler.to_matrix()).to_euler()

def body(mat,x,y,z,w,d,h,r=2):
    vs=[(x+i*w/2, y+j*d/2, z+k*h/2) for i in (-1,1) for j in (-1,1) for k in (-1,1)]
    return mesh(mat,vs,[(0,1,3,2),(4,5,7,6),(0,1,5,4),(2,3,7,6),(0,4,6,2),(1,5,7,3)],r)

def plate(mat,x,y,z,outline,d=4,r=.7):
    n=len(outline)
    vs=[(x+a,y+v*d/2,z+b) for v in (-1,1) for a,b in outline]
    return mesh(mat,vs,[tuple(range(n)),tuple(range(n,2*n)),
              *((i,(i+1)%n,(i+1)%n+n,i+n) for i in range(n))],r)

def pod(mat,x,y,z,a,b,c,p=.89):
    # Superellipsoids for the pressurized canopy and rounded clamshells.
    def f(t): return math.copysign(abs(t)**p,t)
    n=48
    m=24
    vs=[(x,y,z-c),(x,y,z+c)]
    for j in range(1,m):
        u=pi*(j/m-.5)
        for i in range(n):
            angle=2*pi*i/n
            vs.append((x+a*f(cos(u))*f(cos(angle)),y+b*f(cos(u))*f(sin(angle)),z+c*f(sin(u))))
    fs=[]
    for i in range(n):
        k=2+i
        h=2+(i+1)%n
        fs.extend([(0,k,h),(1,k+n*(m-2),h+n*(m-2))])
        for j in range(m-2):
            q=j*n
            fs.append((k+q,h+q,h+q+n,k+q+n))
    return mesh(mat,vs,fs)

def barrel(mat,start,end,r,r2=None,bevel=.6):
    a=Vector(start)
    b=Vector(end)
    d=b-a
    q=d.to_track_quat('Z','Y')
    vs=[]
    n=32
    for v,radius in ((a,r),(b,r if r2 is None else r2)):
        for i in range(n):
            angle=2*pi*i/n
            vs.append(tuple(v+q@Vector((radius*cos(angle),radius*sin(angle),0))))
    return mesh(mat,vs,[tuple(range(n)),tuple(range(n,2*n)),
             *((i,(i+1)%n,(i+1)%n+n,i+n) for i in range(n))],min(bevel, d.length*.32))

def cap(mat,x,y,z,r,d):
    return barrel(mat,(x,y+.5*d,z),(x,y-.5*d,z),r)

def tubes(mat,pts,r=.65):
    curve=bpy.data.curves.new('Conduit','CURVE')
    curve.dimensions='3D'
    curve.bevel_depth=r
    curve.bevel_resolution=3
    curve.resolution_u=4
    curve.use_fill_caps=True
    spline=curve.splines.new('POLY')
    spline.points.add(len(pts)-1)
    for p,v in zip(spline.points,pts):
        p.co=(*v,1)
    o=new((0,0,0),mat.name,curve)
    o.data.materials.append(mat)
    objlist.append(o)
    return o

def chevrons(x,y,z,n,w=19,h=29):
    for i in range(n):
        x1=x+(i-(n-1)/2)*w*.83
        for mat,off,scale in [(navy,.6,1.15),(gold,0,1)]:
            v=[(-.5,.5),(.04,.5),(.55,0),(.04,-.5),(-.5,-.5),(.00,0)]
            plate(mat,x1,y+off,z,[(-a*w*scale,b*h*scale) for a,b in v],.88 if off else 1.7,.45)

def drive(mk):
    # A three-quarter cab, outboard drive pods and tiered wake fins.
    for i in reversed(range(2)):
        lead=43-6*i
        tail=7
        for lane in (-1,1):
            z=6+lane*11
            plate(blue if i==0 else navy,-4,38+i*3,z,
                  [(-20,-2),(lead,-2),(lead+tail,3),(lead,6),(-13,6)],2,.7)
            plate(cyan,-4,35+i*3,z+1,
                  [(-16,-1),(lead,-1),(lead+tail,3),(lead,3),(-11,3)],1,.35)
    n=len(objlist)
    pod(navy,0,5,-2,31,26,32,.60)
    pod(blue,0,2,2,31,24,30,.61)
    pod(navy,0,-12,-12,28,17,18,.66)
    pod(blue,0,-15,-12,27,17,16,.68)
    pod(pale,0,-12,9,24.5,15,23,.74)
    pod(cyan,0,-13,9,23,15,21.5,.74)
    pod(glass,0,-16,9,22.4,14.2,20.5,.74)
    pod(navy,0,1,29,25,18,4,.78)
    body(gold,0,-10,32.8,14,6,2.4,.9)
    body(navy,0,-31,-16,16,3,5,1.2)
    for i in (-1,0,1):
        cap(hot,4*i,-32.8,-16,1,1.4)
    for side in (-1,1):
        x=side*33
        barrel(blue,(x,15,3),(x,-8,3),9,9,1.8)
        cap(pale,x,-9,3,7.8,3)
        cap(navy,x,-10.5,3,6.6,3)
        cap(blue,x,-12,3,4,1.3)
        cap(cyan,x,-12.7,3,2.3,.9)
        cap(navy,21*side,-26,-17,5.2,4.5)
        cap(hot,21*side,-28.3,-17,3.8,1.2)
    group(n,.32,.0,-.66,(-8,0,-5))
    chevrons(28 if mk==2 else 20,-64,-27,mk,19,33)

def regulator():
    # A marine pack with charge bars and a recessed kinetic impeller.
    body(navy,-8,0,0,53,9,94,4)
    body(cyan,-8,-4,0,51,4,92,1.9)
    body(navy,-8,-6,0,44,3,85,1.1)
    body(hot,-8,0,49,22,6,6,1)
    meter=['005A23','007E2E','049936','009D34','02BC40','16D64C','52E256','9FFF85']
    for i, tint in enumerate(meter):
        col=make_material('Charge',tint,.3,.08,.50)
        body(col,-8,-9,-34+10*i,35,3,6 if i<6 else 3.8,1)
    for radius,y,mat in [(25,-14,navy),(23,-16,gold),(19,-18,navy)]:
        cap(mat,15,y,-16,radius,3)
    for i in range(5):
        n=len(objlist)
        plate(yellow,0,-20,0,[(-6,4),(-4,15),(4,16),(2,9),(3,3)],2,.7)
        group(n,spin=2*pi*i/5,shift=(15,0,-16))
    cap(steel,15,-21,-16,5.8,2)
    cap(hot,15,-22,-16,3.5,2)


def trim(mat,x,y,z,width,height,depth,r):
    # Thick moulded recess with continuous rounded corners.
    coords=[]
    for xa,za,a in [(1,1,0),(-1,1,pi/2),(-1,-1,pi),(1,-1,1.5*pi)]:
        for i in range(10):
            ang=a+i*pi/18
            coords.append((xa*(width/2-r)+cos(ang)*r,za*(height/2-r)+sin(ang)*r))
    return plate(mat,x,y,z,coords,depth,min(depth*.25,.3))

def cabinet(floor,role):
    # Cases fit the vanilla 0.8 x 1.5 metre and 1.3 x 1.86 metre envelopes.
    w=66 if floor else 73
    h=109 if floor else 93
    d=30 if floor else 29
    trim(black,0,1,0,w,h,d,6)
    trim(charcoal,0,0,0,w-1,h-2,d,6)
    trim(steel,0,-13,0,w,h-1,4,6)
    if floor:
        trim(navy,0,-15,0,w-2,h-3,4,5)
        for side in (-1,1):
            trim(black,side*15.3,-17,0,30,99,4,4)
            trim(navy,side*15.3,-18,0,28,95,4,4)
            trim(charcoal,side*15.3,-20,0,25,91,2,4)
            for z in (-38,39):
                body(steel,side*16,-21,z,30,3.8,5.6,1.25)
                body(white,side*16,-23,z+.7,29,1.4,3.7,.58)
                body(navy,side*6,-23.7,z,3.3,1.4,3.3,.55)
            body(steel,side*4,-21,-8,2.2,3,14,1)
            for j in range(3):
                body(black,side*18,-21,-20-j*4,17,1.4,2,.48)
                body(blue,side*18,-21.7,-20.3-j*4,17,1.1,.64,.2)
        for side in (-1,1):
            body(steel,side*33,0,0,2,d-2,h-11,.85)
            for z in (-39,39):
                body(black,side*33,0,z,2.8,d,7,1)
    else:
        trim(black,0,-15,0,72,92,4,6)
        trim(white,0,-17,0,70,91,5,6)
        trim(white,0,-19.5,0,65,86,1.55,5)
        body(white,0,-20,26,65,1,18,.48)
        body(white,0,-20,-26,65,1,18,.48)
        for side in (-1,1):
            for z in (-32,32):
                body(steel,side*36,0,z,3,25,6,1.2)
                body(black,side*36,0,z,4,10,3,.75)
        for i in range(3):
            body(steel,0,-20.7,-27-i*4,31,1.42,1.8,.47)
    accent={'input':gold,'receive':mint,'dock':cyan}[role]
    trim(white if floor else steel,0,-24,7,53,35,3.7,5)
    trim(black,0,-26,7,51,33,3,4)
    trim(navy,0,-27.5,7,47,29,1.5,3.5)
    # LED status strip above the inset touch display.
    body(accent,0,-25,27,34,2,2.1,.6)
    if role=='input':
        # One shipment routed to three bins.
        for x in (-13,0,13):
            tubes(yellow,[(0,-29,18),(0,-29,10),(x,-29,10),(x,-29,5)],1.9)
            plate(yellow,x,-29,5,[(-5,1),(5,1),(0,-6)],2,.45)
    elif role=='receive':
        plate(make_material('Receiver','0FF5A8',.22,.09,.38),0,-29,8,[(-15,8),(15,8),(15,4),(4,-4),(4,-9),(-4,-11),(-4,-4),(-15,4)],2,.48)
        body(mint,0,-30.3,14,26,1,1.2,.36)
    else:
        tubes(cyan,[(-15,-29,8),(-15,-29,0),(15,-29,0),(15,-29,8)],2)
        plate(hot,0,-29,9,[(-3,10),(3,10),(3,4),(10,4),(0,-5),(-10,4),(-3,4)],2,.55)
        for side in (-1,1):
            body(navy,side*38,4,0,11,26,69,4.7)
            body(steel,side*38,-5,0,10,11,63,4)
            body(black,side*38,-10,0,9,7,56,3)
            body(cyan,side*38,-13,0,4,3,40,1.5)
            for z in (-28,28): body(warm,side*38,-9,z,10,10,7,2)
    for x in (-19,19):
        cap(steel,x,-29,-4,1.65,2)
        cap(hot,x,-30,-4,.79,1)
    group(0,tilt=.155,spin=-.01,yaw=.54 if floor else -.49)

def pistol_icon():
    # Read the pack's own compiled mesh, including its exported split normals.
    with pistol.open('rb') as f:
        magic, count, slots=struct.unpack('<4sHB',f.read(7))
        assert magic==b'BZP1' and slots==6
        verts=[]
        normals=[]
        for x,y,z,nx,ny,nz in struct.iter_unpack('<3h3b',f.read(9*count)):
            verts.append((x/80,y/80,z/80))
            normals.append(Vector((nx,ny,nz)).normalized())
        m=bpy.data.meshes.new('Pistol')
        faces=[]
        indices=[]
        for i in range(slots):
            r,g,b,gloss,metal,glow,n=struct.unpack('<6BH',f.read(8))
            mat=make_material('Gun finish',bytes([r,g,b]).hex(),1-gloss/255,metal/255,glow)
            m.materials.append(mat)
            faces.extend(struct.iter_unpack('<3H',f.read(n*2)))
            indices.extend([i]*(n//3))
        assert not f.read(1)
    m.from_pydata(verts,[],faces)
    for face,idx in zip(m.polygons,indices):
        face.material_index=idx
        face.use_smooth=True
    m.normals_split_custom_set_from_vertices(normals)
    assert not m.validate()
    objlist.append(new((0,0,0),'Pistol',m))
    group(0,tilt=.03,spin=-.19,yaw=-.70)


def prawn(jets):
    # Suit is assembled around the hip axis. The side visible to the camera
    # carries the extra ceramic joint guards and paired thrust nozzles.
    n=len(objlist)
    pod(navy,0,0,13,16,20,20,.78)
    pod(black,0,0,34,21,24,10,.63)
    pod(blue,0,-1,35,22,25,9,.65)
    pod(pale,0,0,38,19,23,6,.71)
    pod(navy,0,0,40,15,19,5,.68)
    pod(blue,0,3,33,21,22,5,.8)
    pod(navy,0,-4,17,14.4,18,23,.70)
    pod(blue,0,-8,17,13,17,22,.80)
    pod(cyan,0,-10,17,12,16,20,.81)
    pod(glass,0,-11,17,11.4,16,19,.83)
    tubes(cyan,[(0,-26,13),(0,-26,23),(-3,-25,28)],.7)
    barrel(steel,(5,9,38),(7,10,52),.87,.59)
    for sgn in (-1,1):
        a=sgn
        x=a*18.5
        pod(navy,x,0,31,9,18,7,.71)
        pod(blue,x,0,32.5,9.3,18.3,6.6,.68)
        cap(black,x,-16,31,5,4)
        cap(steel,x,-18,31,3.8,2)
        cap(hot,x,-19,31,2.1,2.3)
        body(cyan,x,4,26,15,7,2,.9)
        arm=len(objlist)
        barrel(black,(x,0,27),(x,-1,7),3.7,3.3)
        barrel(steel,(x,0,23),(x,0,11),3.55)
        cap(navy,x,-2,7,4.4,6)
        barrel(charcoal,(x,-1,7),(x,-4,-12),3.4,3.8)
        barrel(white,(x,-3,3),(x,-4,-10),3.5,4.4)
        barrel(black,(x,-4,-10),(x,-4,-14),4.6)
        barrel(blue,(x,-4,-11),(x,-4,-13),4.9)
        for hand in (-1,1):
            tubes(steel,[(x+hand*2,-4,-14),(x+hand*4,-5,-19),(x+hand*2,-7,-22)],1.2)
        origin=Vector((x,0,27))
        for o in objlist[arm:]: o.location-=origin
        group(arm,tilt=(-.22 if a==1 else -.50) if jets else (.46 if a==1 else -.93),spin=-.10*sgn,shift=origin)
        # Hydraulic lines to the twin backpack thrusters.
        tubes(black,[(x,2,18),(a*17,17,19),(a*12,18,34)],1.1)
        barrel(black,(a*9,13,35),(a*9,21,21),5,6.8)
        barrel(steel,(a*9,16,31),(a*9,21,22),5.6,7)
        barrel(navy,(a*9,21,23),(a*9,23,19),7,8)
        barrel(hot,(a*9,23,19),(a*9,24,17),6)
    body(black,0,1,-1,27,19,14,5.5)
    body(steel,0,-1,-1,25,18,12,5)
    for side in (-1,1):
        off=side*12
        knee_y=(-15 if side>0 else -5) if jets else (-23 if side>0 else 5)
        knee_z=-22 if jets else (-19 if side>0 else -24)
        ankle_y=(10 if side>0 else 16) if jets else (-23 if side>0 else 30)
        ankle_z=(-42 if side>0 else -36) if jets else (-47 if side>0 else -39)
        hip=Vector((off,1,-2))
        knee=Vector((off,knee_y,knee_z))
        foot=Vector((off,ankle_y,ankle_z))
        cap(black,off,-3,0,8.5,14)
        pod(black,off,1,-4,7.5,12,9)
        barrel(black,hip,knee,6.9,5.5)
        barrel(white,hip.lerp(knee,.09),hip.lerp(knee,.82),7,6)
        barrel(steel,hip.lerp(knee,.14),hip.lerp(knee,.23),7.3,7.2)
        barrel(navy,hip.lerp(knee,.74),hip.lerp(knee,.87),6.6,6.45)
        barrel(black,knee-Vector((6,0,0)),knee+Vector((6,0,0)),6)
        barrel(steel,knee+Vector((4*side,0,0)),knee+Vector((7*side,0,0)),5)
        barrel(blue,knee+Vector((7*side,0,0)),knee+Vector((8*side,0,0)),3.9)
        barrel(cyan,knee+Vector((8*side,0,0)),knee+Vector((8.5*side,0,0)),1.9)
        barrel(black,knee,foot,4.5,3.25)
        barrel(white,knee.lerp(foot,.12),knee.lerp(foot,.68),5.2,4.2)
        barrel(steel,knee.lerp(foot,.63),knee.lerp(foot,.73),4.8,4.4)
        barrel(blue,knee.lerp(foot,.75),knee.lerp(foot,.84),4,3.2)
        barrel(steel,foot-Vector((4,0,0)),foot+Vector((4,0,0)),3.4)
        t=len(objlist)
        body(black,0,-1,-2,9,17,4,1.3)
        for k in (-1,1):
            body(steel,k*3.1,-7,-2.9,3.8,10,3.3,1.2)
            body(pale,k*3.1,-10,-3.7,3.7,5,2,.8)
        group(t,tilt=.25 if jets else -.54 if side<0 else 0,shift=foot)
    group(n,tilt=.20 if jets else .18,spin=-.13 if jets else -.21,yaw=-.94 if jets else -.91)
    if jets:
        # Parallel vapor plumes curl away from the back of the suit.
        for x,z in [(14,15),(26,16)]:
            for i in range(3):
                col=[blue,cyan,hot][i]
                n=len(objlist)
                plate(col,0,-30-i,z,[(i*1.6,0),(12-i*1.8,0),(6, -45+10*i)],2,.45)
                group(n,spin=-.28,shift=(x-12,0,0))
            for j in range(9):
                t=3.1*j
                c=(x+10+(1.35*j)+sin(j*3.3)*9,21,z-26-t)
                r=(.52+.47*(j%4))
                pod(cyan,*c,r,r,r)
            for i in (0,1) if x==26 else ():
                n=len(objlist)
                plate(gold,0,-44,0,[(-10,-5),(0,3),(10,-5),(10,1),(0,9),(-10,1)],2,.5)
                group(n,spin=-.28,shift=(x+17,0,-13-i*10))
    else:
        for i in range(3):
            plate(cyan,27,16,4-i*11,[(-9,-1),(22-i*6,-1),(29-i*6,2),(-9,2)],2,.4)
        chevrons(-32,-52,-31,2,17,29)


def finish(name,fill=111):
    # Fit the projected bounds to the native sprite's occupied area.
    bpy.context.view_layer.update()
    if name=='TechPistol':
        bounds=[o.matrix_world @ v.co for o in objlist for v in o.data.vertices]
    else:
        bounds=[obj.matrix_world @ Vector(v) for obj in objlist for v in obj.bound_box]
    for axis in (0,2):
        low=min(p[axis] for p in bounds)
        high=max(p[axis] for p in bounds)
        cam.location[axis]=(low+high)*.5
        if axis==0: span=high-low
        else: span=max(span,high-low)
    cam.data.ortho_scale=128*span/fill
    sc.render.filepath=str(out/('BZ'+name+'.png'))
    bpy.ops.render.render(write_still=True)
    for obj in objlist:
        bpy.data.objects.remove(obj,do_unlink=True)
    objlist.clear()

def icon(name,draw,*args,fill=111):
    if not only or name in only:
        draw(*args)
        finish(name,fill)

icon('SeatruckDrive1',drive,1)
icon('SeatruckDrive2',drive,2)
icon('SeatruckRegulator',regulator,fill=106)
icon('PrawnJets2',prawn,True,fill=116)
icon('PrawnStride',prawn,False,fill=113)
icon('AutoSorter',cabinet,False,'input',fill=106)
icon('SortTarget',cabinet,False,'receive',fill=106)
icon('StandingSorter',cabinet,True,'input',fill=107)
icon('StandingTarget',cabinet,True,'receive',fill=107)
icon('DockUnloader',cabinet,False,'dock',fill=108)
icon('TechPistol',pistol_icon,fill=109)
