# The painted tree as a model for the game: leaf cards and trunk in one mesh, light and dark in its vertex colours,
# leaf sprays and bark in textures (headless):
#   blender -b --factory-startup --python tools/blender/make_painted_tree.py -- --light day --out assets/trees
import os, sys
sys.path.insert(0, os.path.dirname(__file__))
from game_level import *

# fresher than the target scenes: the game grades its picture and its sun is warm, which turned those greens olive
GAME_GREENS = ("0f4a44", "1f6c4c", "378f45", "68b03f", "a4cc4c")
crown_ob = leaves("PaintedTree", masses, GAME_GREENS, evenly=0)
wood, image = trunk()
crown_ob.data.materials.append(game_material("Leaves_Painted", LEAF, True))
wood.data.materials.append(game_material("Bark_Painted", image))
for ob in (crown_ob, wood):
    ob.data.uv_layers[0].name = "UVMap"
    ob.data.color_attributes.active_color = ob.data.color_attributes["Color"]
bpy.ops.object.select_all(action="DESELECT")
wood.select_set(True); crown_ob.select_set(True); bpy.context.view_layer.objects.active = crown_ob
bpy.ops.object.join()
# the roots run out level: sunk a little, so that they still end in the ground on a slope
crown_ob.data.transform(Matrix.Translation((0, 0, -0.2)))
bpy.ops.export_scene.gltf(filepath=os.path.join(OUT, "painted_tree.glb"), export_format="GLB", use_selection=True,
                          export_yup=True, export_normals=True, export_vertex_color="ACTIVE", export_all_vertex_colors=False)
for name in ("leaf_spray.png", "bark.png"): os.remove(os.path.join(OUT, name))
