# Wooden trestle bridge for a road over a river, generated in Blender (headless):
#   blender -b --factory-startup --python tools/blender/make_bridge.py -- --out assets/props/bridge.glb --length 14
#
# Runs along +x, centred, with the top of its deck at the origin's height: a river's "bridge" lays it level with the
# road. A slightly humped deck of planks, side beams, railings, and trestles down into the water.
import bpy, bmesh, math, os, random, sys
from mathutils import Matrix, Vector

args = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
def arg(name, default):
    return args[args.index(name) + 1] if name in args else default
out = os.path.abspath(arg("--out", "assets/props/bridge.glb"))
length, width, hump = float(arg("--length", "14")), float(arg("--width", "4.4")), float(arg("--hump", "0.5"))
rng = random.Random(int(arg("--seed", "1")))

bpy.ops.wm.read_factory_settings(use_empty=True)

def material(name, color):
    m = bpy.data.materials.new(name)
    bsdf = m.node_tree.nodes["Principled BSDF"]
    bsdf.inputs["Base Color"].default_value = (*color, 1)
    bsdf.inputs["Roughness"].default_value = 0.85
    return m

mats = [material("Plank_A", (0.46, 0.29, 0.15)), material("Plank_B", (0.39, 0.24, 0.12)),
        material("Plank_C", (0.52, 0.34, 0.18)), material("Beam", (0.24, 0.14, 0.08))]
bm = bmesh.new()

def deck(x):
    return hump * (1 - (2 * x / length) ** 2)

def box(centre, size, mat, rot_y=0.0, rot_z=0.0):
    ret = bmesh.ops.create_cube(bm, size=1.0)
    m = Matrix.Translation(centre) @ Matrix.Rotation(rot_z, 4, "Z") @ Matrix.Rotation(rot_y, 4, "Y") @ Matrix.Diagonal((*size, 1))
    bmesh.ops.transform(bm, matrix=m, verts=ret["verts"])
    for f in {f for v in ret["verts"] for f in v.link_faces}:
        f.material_index = mat

def beam(a, b, thick, mat=3):
    """A square beam between two points in one x-z plane."""
    d = b - a
    box((a + b) / 2, (d.length + thick * 0.5, thick, thick), mat, rot_y=-math.atan2(d.z, d.x))

plank, gap = 0.42, 0.05
x = -length / 2
while x + plank <= length / 2 + 0.01:
    c = x + plank / 2
    box(Vector((c, rng.uniform(-0.05, 0.05), deck(c) - 0.06 + rng.uniform(-0.015, 0.015))),
        (plank, width + rng.uniform(-0.15, 0.15), 0.12), rng.randrange(3), rot_y=4 * hump * 2 * c / length ** 2,
        rot_z=rng.uniform(-0.02, 0.02))
    x += plank + gap

spans = 6
stops = [-length / 2 + 0.2 + i * (length - 0.4) / spans for i in range(spans + 1)]
for side in (-1, 1):
    y = side * (width / 2 - 0.12)
    for a, b in zip(stops, stops[1:]):
        beam(Vector((a, y, deck(a) - 0.3)), Vector((b, y, deck(b) - 0.3)), 0.3)
        beam(Vector((a, y, deck(a) + 1.0)), Vector((b, y, deck(b) + 1.0)), 0.17)
        beam(Vector((a, y, deck(a) + 0.52)), Vector((b, y, deck(b) + 0.52)), 0.1)
    for i, s in enumerate(stops):
        tall = 1.35 if i in (0, spans) else 1.12
        box(Vector((s, y, deck(s) + tall / 2 - 0.1)), (0.24, 0.24, tall + 0.2), 3)
for i in (2, 4):
    s = stops[i]
    for side in (-1, 1):
        box(Vector((s, side * (width / 2 - 0.25), deck(s) - 3.3)), (0.36, 0.36, 6.2), 3)
    box(Vector((s, 0, deck(s) - 0.5)), (0.32, width + 0.4, 0.32), 3)

me = bpy.data.meshes.new("Bridge")
bm.to_mesh(me)
bm.free()
for m in mats:
    me.materials.append(m)
ob = bpy.data.objects.new("Bridge", me)
bpy.context.scene.collection.objects.link(ob)
os.makedirs(os.path.dirname(out), exist_ok=True)
bpy.ops.export_scene.gltf(filepath=out, export_format="GLB", export_yup=True)
print(f"[make_bridge] {out}: {len(me.polygons)} faces, {length} m")
