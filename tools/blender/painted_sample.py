# The smallest land painted in Blender for the game, to copy from: a field, a path, a stream, trees, flowers and a lamp (headless):
#   blender -b --factory-startup --python tools/blender/painted_sample.py -- --out .scratch/target --export .
# It writes data/layouts/painted_sample.json and .land, and its models to assets/painted_sample. Import once afterwards.
import os, sys
sys.path.insert(0, os.path.dirname(__file__))
from game_level import *

HALF, LIFT = 24, 3.0
PATH, STREAM = line((-24, -8), (-10, -9), (0, -6), (10, -8), (24, -6)), line((9, 26), (12, 14), (10, 4), (13, -8), (11, -26))
def path(x, y): return smooth(1.05, 0.6, away(x, y, PATH) + flat_noise(x, y, 1.3, 5) * 0.3)
def height(x, y):
    bank = away(x, y, STREAM) + flat_noise(x, y, 0.5, 9) * 0.4
    return flat_noise(x, y, 0.11, 2.5) * 0.7 * smooth(1.6, 7, bank) - 1.05 * smooth(2.6, 0.9, bank) - 0.07 * path(x, y)
def turf(x, y): return smooth(0.75, 0.15, path(x, y)) * (height(x, y) > land.water + 0.12)
land = Land(height, path, [PATH], STREAM, -0.42)

root = os.path.abspath(arg("--export", ".")); models = os.path.join(root, "assets", "painted_sample"); os.makedirs(models, exist_ok=True)
level = Level("painted_sample", land, HALF, LIFT, "res://assets/painted_sample", "painted_far")
for k in range(400):
    x, y = rng.uniform(-HALF + 1, HALF - 1, 2); at = np.array([x]), np.array([y])
    in_field, in_view = -17 < x < 4 and -11 < y < 7, x > -14 and y < -4  # the cameras look in from the south
    if in_field or in_view or away(*at, PATH)[0] < 2.6 or away(*at, STREAM)[0] < 3.6: continue
    if all(math.dist(level.at(x, y), i["at"]) > 4.6 for i in level.instances): level.grow("painted_tree", x, y, rng.uniform(0.8, 1.1), k * 2.4, 0.1)
lx, ly = 5.0, -3.6; lz = land.z(lx, ly); lamp(lx, ly, lz, 1.0); bpy.context.view_layer.update()
piece(models, "lamp", [o for o in scene.objects if o.type == "MESH"], (lx, ly, lz))
level.place("lamp", "lamp", lx, ly, lz, light={"at": [0, 1.1, 0.35], "color": "#74dcff", "energy": 1.5, "range": 6})
flowers(land, "Daisies", (-20, 20, -20, 20), 3000, "e6e2cf", "e0b95a", 0.3, 0.12, 21); daisies = scene.objects["Daisies"]
daisies.data.materials[0] = game_material("Petals_Meadow"); piece(models, "flowers", [daisies]); level.place("flowers", "flowers", 0, 0, 0)
stream = water(land); lay(stream); brook(models, level, stream, "Day")
level.write(os.path.join(root, "data", "layouts"), turf, lambda x, y: land.color(x, y, greens=("2c6a56", "458650", "6ba552", "98bd5a", "c3cc72")), texels=256)
