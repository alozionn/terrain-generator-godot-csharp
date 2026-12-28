# The painted tree on its own, to judge its shape and bark by day and at dusk (headless):
#   blender -b --factory-startup --python tools/blender/painted_tree.py -- --out .scratch/target [--light dusk|day] [--size 1600]
import os, sys
sys.path.insert(0, os.path.dirname(__file__))
from painted import *

def height(x, y):
    p = np.stack([x * 0.22, y * 0.22, np.zeros_like(x) + 2.5], -1)
    return noise(p) * 0.45 * smooth(1.5, 6, np.hypot(x, y)) + 0.12 * np.exp(-(x * x + y * y) / 5)
def color(x, y):
    return evening(ramp(MEADOW, patches(x, y) - 0.3 * np.exp(-(x * x + y * y) / 6)), 0.46)
def at(x, y):
    return x, y, float(height(np.array([x]), np.array([y]))[0])

tree()
blades = grass(height, color, rng.uniform(-17, 17, 150000), rng.uniform(-9, 23, 150000)); blades.visible_shadow = False
for ob, through in ((ground(height, color, 24), 0), (blades, 0.25)):
    ob.data.materials.append(painted(ob.name, through=through)); rest_set.objects.link(ob)
if DUSK:
    sky("8583ea", 0.6)
    both("moon", "SUN", (-8, -1.5, 7), "aeb0ff", 4.8, aim=(0, 0, 0))
    both("fire", "POINT", (-2.1, -2.1, 1.2), "ffa766", 620, size=0.35)
    both("lamp", "POINT", (2.9, -1.8, 1.6), "8cecff", 100, size=0.2); both("lamp2", "POINT", (-3.6, -0.9, 1.35), "8cecff", 60, size=0.2)
    fire(*at(-2.1, -2.1)); lamp(*at(2.9, -1.8), 1.4); lamp(*at(-3.6, -0.9), 1.1); lamp(*at(3.5, -1.2), 1.0)
else:
    sky("a9cdf2", 0.75)
    both("sun", "SUN", (-5, -4, 8), "fff0cf", 3.6, aim=(0, 0, 0))
kind = "dusk" if DUSK else "day"
shoot(f"tree_{kind}_board", 38, 22, (0.1, 0, 2.9), 50)
shoot(f"tree_{kind}_near", 8, 17.5, (0.1, 0, 3.2), 42)
bpy.ops.wm.save_as_mainfile(filepath=os.path.join(OUT, f"tree_{kind}.blend"))
