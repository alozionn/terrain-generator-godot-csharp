# A target scene as a level for the game: its models as gltf, its land (heights, painted colours, where grass grows) as one
# file, and a layout that says where everything stands. Blender's x, y, z become the level's x, height, -z.
from painted import *

def game_material(name, image=None, cut=False):
    """Vertex colours times the painted texture, as gltf can say it."""
    m = bpy.data.materials.new(name); m.use_nodes = True
    nodes, links = m.node_tree.nodes, m.node_tree.links; skin = nodes["Principled BSDF"]; skin.inputs["Roughness"].default_value = 0.95
    if image:
        tex = nodes.new("ShaderNodeTexImage"); tex.image = image; links.new(tex.outputs["Color"], skin.inputs["Base Color"])
        if cut:
            step = nodes.new("ShaderNodeMath"); step.operation = "GREATER_THAN"; step.inputs[1].default_value = 0.5
            links.new(tex.outputs["Alpha"], step.inputs[0]); links.new(step.outputs[0], skin.inputs["Alpha"])
    return m

REMADE = {}
def remade(m, glows):
    """The game's version of a material from painted(): the game's own shaders are picked by its name (Leaves_, Bark_, Glow_)."""
    image, glow = m.get("image"), m.get("glow")
    if m.name.startswith(("Water_", "Petals_")): return m
    kind = glows if glow else "Leaves_Painted" if image == LEAF.name else "Bark_Painted" if m.name.startswith("Bark") else f"Paint_{image}" if image else "Paint_Plain"
    if kind not in REMADE: REMADE[kind] = game_material(kind, bpy.data.images[image] if image else None, image == LEAF.name)
    return REMADE[kind]

def piece(folder, name, objects, origin=(0, 0, 0), local=False, glows="Glow_Still"):
    """Joins objects into one model file. Plain colours go into the vertices; a glow keeps its phase and strength in its uvs."""
    twins = []
    for k, ob in enumerate(objects):
        me = ob.data.copy(); me.transform(Matrix.Identity(4) if local else Matrix.Translation(-Vector(origin)) @ ob.matrix_world)
        slots = list(me.materials); n = len(me.loops)
        loops = np.empty(n, int); me.loops.foreach_get("vertex_index", loops)
        color, old = np.ones((n, 4), np.float32), me.color_attributes.get("Color")
        if old is not None:
            raw = np.empty(len(old.data) * 4, np.float32); old.data.foreach_get("color", raw); raw = raw.reshape(-1, 4)
            color = raw[loops] if old.domain == "POINT" else raw
        uv = np.zeros((n, 2), np.float32)
        if me.uv_layers: me.uv_layers[0].uv.foreach_get("vector", ravel := np.empty(n * 2, np.float32)); uv = ravel.reshape(-1, 2)
        slot, sides = np.empty(len(me.polygons), int), np.empty(len(me.polygons), int)
        me.polygons.foreach_get("material_index", slot); me.polygons.foreach_get("loop_total", sides); slot = np.repeat(slot, sides)
        for i, m in enumerate(slots):
            if m.get("flat"): color[slot == i, :3] = srgb(m["flat"])
            if m.get("glow"): color[slot == i, :3] = srgb(m["glow"]); uv[slot == i] = (k * 0.618 % 1, m["strength"])
        while me.color_attributes: me.color_attributes.remove(me.color_attributes[0])
        while me.uv_layers: me.uv_layers.remove(me.uv_layers[0])
        me.color_attributes.new("Color", "FLOAT_COLOR", "CORNER").data.foreach_set("color", color.ravel())
        me.uv_layers.new(name="UVMap").uv.foreach_set("vector", uv.ravel())
        for i, m in enumerate(slots): me.materials[i] = remade(m, glows)
        twin = bpy.data.objects.new(name, me); scene.collection.objects.link(twin); twins.append(twin)
    bpy.ops.object.select_all(action="DESELECT")
    for t in twins: t.select_set(True)
    bpy.context.view_layer.objects.active = twins[0]
    if len(twins) > 1: bpy.ops.object.join()
    twins[0].data.color_attributes.active_color = twins[0].data.color_attributes["Color"]
    bpy.ops.export_scene.gltf(filepath=os.path.join(folder, name + ".gltf"), export_format="GLTF_SEPARATE", use_selection=True, export_yup=True,
                              export_normals=True, export_vertex_color="ACTIVE", export_all_vertex_colors=False)
    bpy.data.objects.remove(twins[0])

class Level:
    """What goes into the layout file: the land's size, single plants and stones, and models that stand on their own."""
    WOODED = {"reach": 1000, "spacing": 8, "hills": 16, "frequency": 0.007, "blend": 80, "foliage": [], "foliageReach": 170, "canopy": 6}  # the land beyond the map
    def __init__(self, name, land, half, lift, assets, woods):
        self.name, self.land, self.half, self.lift, self.assets, self.woods = name, land, half, lift, assets, woods
        self.instances, self.placements = [], []
    def at(self, x, y): return [round(x + self.half, 2), round(self.half - y, 2)]
    def grow(self, mesh, x, y, scale, turn, sink):
        self.instances.append({"mesh": mesh, "at": self.at(x, y), "scale": round(float(scale), 3), "yaw": round(math.degrees(turn) % 360, 1), "sink": round(float(sink), 3)})
    def place(self, name, model, x, y, z, turn=0.0, scale=1.0, light=None):
        p = {"id": name, "scene": f"{self.assets}/{model}.gltf", "at": self.at(x, y), "elevation": round(z + self.lift, 3), "rotation": round(turn % 360, 1), "scale": round(scale, 3)}
        self.placements.append(p | ({"light": light} if light else {}))
    def write(self, data, grass, color=None, spacing=0.25, texels=1024):
        """One file: the heights (float), how much grass grows (byte), and the ground's colours (sRGB bytes, a finer grid)."""
        def grid(n):
            g = np.linspace(0, 2 * self.half, n); x, z = np.meshgrid(g, g); return x.ravel() - self.half, self.half - z.ravel()
        color = color or self.land.color; samples = round(2 * self.half / spacing) + 1; x, y = grid(samples); heights = self.land.height(x, y)
        green = np.clip(grass(x, y), 0, 1); step = 2 * self.half / texels
        g = (np.arange(texels) + 0.5) * step; rows = []
        for lo in range(0, texels, 128):
            u, v = np.meshgrid(g, g[lo:lo + 128]); c = np.clip(color(u.ravel() - self.half, self.half - v.ravel()) * 0.75, 0, 1)
            rows.append(np.where(c <= 0.0031308, c * 12.92, 1.055 * np.maximum(c, 1e-6) ** (1 / 2.4) - 0.055))
        with open(os.path.join(data, self.name + ".land"), "wb") as f:
            f.write((heights + self.lift).astype("<f4").tobytes()); f.write((green * 255 + 0.5).astype(np.uint8).tobytes())
            f.write((np.concatenate(rows) * 255 + 0.5).astype(np.uint8).tobytes())
        lines = lambda items: "[\n" + ",\n".join("      " + json.dumps(i) for i in items) + "\n    ]"
        with open(os.path.join(data, self.name + ".json"), "w", newline="\n") as f:
            f.write(f'{{\n  "version": 1,\n  "id": "{self.name}",\n  // written by tools/blender/{self.name}.py --export: change it there\n'
                    f'  "surround": {json.dumps(self.WOODED | {"foliage": [self.woods]})},\n  "land": {{\n'
                    f'    "samples": {samples}, "texels": {texels},\n    "instances": {lines(self.instances)},\n    "placements": {lines(self.placements)}\n  }}\n}}\n')

def brook(models, level, stream, hour):
    """The water, with how deep it is in place of its colour (the game reads depth from the ground under it instead)."""
    land = level.land; v = np.empty(len(stream.data.vertices) * 3); stream.data.vertices.foreach_get("co", v); v = v.reshape(-1, 3)
    deep = np.clip(land.water - land.height(v[:, 0], v[:, 1]), 0, 1); shade = stream.data.color_attributes["Color"].data
    shade.foreach_set("color", np.c_[np.repeat(deep[:, None], 3, 1), np.ones(len(v))].ravel().astype(np.float32))
    stream.data.materials[0] = game_material("Water_" + hour); piece(models, "brook", [stream]); level.place("brook", "brook", 0, 0, 0)
