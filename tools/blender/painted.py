# The painted look, shared by the target scenes: leaves, bark, ground, grass, lights and the finish of a render.
# Everything here is something Godot draws in real time: alpha-cut cards with painted sprays of small leaves, shaded by
# the normal of the leaf mass they lie on, light and dark baked per vertex; bark painted into a texture; fog by distance.
import bpy, json, math, os, sys
import numpy as np
from mathutils import Matrix, Vector

bpy.ops.wm.read_factory_settings(use_empty=True)
args = sys.argv[sys.argv.index("--") + 1:]
def arg(name, default):
    return args[args.index(name) + 1] if name in args else default
OUT, SIZE = os.path.abspath(arg("--out", ".scratch/target")), int(arg("--size", "1600"))
rng = np.random.default_rng(int(arg("--seed", "4")))
os.makedirs(OUT, exist_ok=True)

def srgb(text):
    c = np.array(list(bytes.fromhex(text))) / 255
    return np.where(c <= 0.04045, c / 12.92, ((c + 0.055) / 1.055) ** 2.4)
def unit(v):
    return v / np.maximum(np.linalg.norm(v, axis=-1, keepdims=True), 1e-9)
def smooth(a, b, x):
    t = np.clip((x - a) / (b - a), 0, 1)
    return t * t * (3 - 2 * t)
def ramp(colors, t):
    c = np.array([srgb(x) for x in colors]); t = np.clip(t, 0, 0.9999) * (len(c) - 1); i = t.astype(int)
    return c[i] + (c[i + 1] - c[i]) * (t - i)[:, None]
LATTICE = np.random.default_rng(1).random((32, 32, 32)) * 2 - 1
def noise(p):
    i = np.floor(p).astype(int); f = p - i; f = f * f * (3 - 2 * f); out = 0
    for k in range(8):
        o = np.array([k & 1, k >> 1 & 1, k >> 2])
        q = (i + o) % 32
        out = out + LATTICE[q[:, 0], q[:, 1], q[:, 2]] * np.prod(np.where(o, f, 1 - f), axis=1)
    return out

# --- the crown's masses: each a drooping shelf, thin at its edge, broken up by uneven smaller lumps ---
MASSES = [((-0.3, 0.05, 5.7), (1.9, 1.7, 1.25)), ((1.0, 0.25, 5.05), (1.75, 1.5, 1.0)), ((-1.65, 0.4, 4.8), (1.75, 1.5, 0.9)),
          ((-2.6, -0.3, 3.95), (1.5, 1.15, 0.7)), ((2.2, -0.2, 4.25), (1.7, 1.35, 0.85)), ((3.05, 0.3, 3.45), (1.15, 1.0, 0.55)),
          ((-0.35, -1.2, 4.75), (1.7, 1.15, 0.85)), ((1.45, -1.9, 3.2), (1.2, 1.0, 0.62)), ((0.2, 1.6, 4.6), (1.9, 1.4, 0.9))]
class Mass:
    def __init__(self, centre, radii):
        self.c, self.r = np.array(centre), np.array(radii)
        lumps = [(self.c, self.r)]
        for k in range(13):
            a = k * 2.4 + rng.uniform(-0.4, 0.4); up = rng.uniform(-0.25, 0.85)
            d = np.array([math.cos(a) * math.sqrt(1 - up * up), math.sin(a) * math.sqrt(1 - up * up), up])
            s = rng.uniform(0.2, 0.52)
            lumps.append((self.c + d * self.r * rng.uniform(0.7, 1.08), np.array([s * rng.uniform(0.8, 1.4), s, s * 0.62]) * self.r[0]))
        self.lc, self.lr = np.array([l[0] for l in lumps]), np.array([l[1] for l in lumps])
    def field(self, p):
        """Rough signed distance to the mass, metres, below zero inside; undersides are cut flat."""
        p = p + ((p[:, :2] - self.c[:2]) ** 2).sum(1)[:, None] * [0, 0, 0.3 / self.r[0]]  # the edges hang
        q = p[:, None] - self.lc
        r = np.where(q[..., 2:] < 0, self.lr * [1, 1, 0.38], self.lr)
        k0, k1 = np.linalg.norm(q / r, axis=-1), np.linalg.norm(q / r ** 2, axis=-1)
        d = k0 * (k0 - 1) / np.maximum(k1, 1e-6)
        return -0.09 * np.log(np.exp(-np.clip(d, -3, 6) / 0.09).sum(axis=1))
    def normal(self, p, e=0.05):
        return unit(np.stack([self.field(p + np.eye(3)[a] * e) - self.field(p - np.eye(3)[a] * e) for a in range(3)], -1))
    def surface(self, n):
        d = unit(rng.normal(size=(n, 3)))
        p = self.c + d * self.r * 2.2
        for _ in range(14):
            p = p - self.normal(p) * (self.field(p) * 0.8)[:, None]
        return p
masses = [Mass(np.array(c) * [1.06, 1.06, 1.12] - [0, 0, 0.35], np.array(r) * [0.86, 0.86, 0.8]) for c, r in MASSES]
def crown(p):
    return np.min([m.field(p) for m in masses], axis=0)
SKY = unit(np.array([[0, 0, 1], [0.8, 0, 0.7], [-0.8, 0, 0.7], [0, 0.8, 0.7], [0, -0.8, 0.7], [0.6, -0.6, 0.2], [-0.6, -0.6, 0.2]], float))
def openness(p, crown):
    """How much sky a point sees past the crown, 0 to 1."""
    total = np.zeros(len(p))
    for d in SKY:
        blocked = np.zeros(len(p))
        for s in (0.35, 0.8, 1.5, 2.4):
            blocked = np.maximum(blocked, smooth(0.05, -0.3, crown(p + d * s)))
        total += 1 - blocked
    return total / len(SKY)

# --- painted sprays of small leaves, four in one texture ---
def leaf_texture(cell=512):
    atlas = np.zeros((cell * 2, cell * 2, 4), np.float32); atlas[..., :3] = 0.8
    yy, xx = np.mgrid[0:cell, 0:cell] / cell
    r = np.random.default_rng(7)
    for tile in range(4):
        rgba = np.zeros((cell, cell, 4), np.float32); rgba[..., :3] = 0.8
        for k in range(70):  # drawn from the tip back to the root, so upper leaves lie over lower ones
            v = 0.86 - 0.72 * k / 69 + r.uniform(-0.05, 0.05); u = 0.5 + r.normal() * 0.2 * (1.15 - abs(v - 0.5))
            a = math.pi / 2 + (u - 0.5) * -2.6 + r.normal() * 0.3
            length, width = r.uniform(0.06, 0.1), r.uniform(0.025, 0.038)
            if not (0.13 < u < 0.87): continue
            x, y = xx - u, yy - v
            s, t = x * math.cos(a) + y * math.sin(a), -x * math.sin(a) + y * math.cos(a)
            t = t - (s / length) ** 2 * width * r.uniform(-0.5, 0.5)
            w = width * np.sqrt(np.clip(1 - (s / length) ** 2, 0, 1)) * (1 - 0.3 * s / length)
            inside = np.clip((w - np.abs(t)) * cell / 1.5 + 0.5, 0, 1) * (np.abs(s) < length)
            tone = r.uniform(0.9, 1.03) * (0.9 + 0.13 * s / length + 0.05 * np.sign(t) + 0.02 * np.sin(t * 420 + r.uniform(0, 6)))
            hue = r.uniform(-0.03, 0.03)
            for c, h in enumerate((1 + hue, 1, 1 - hue)):
                rgba[..., c] += (np.clip(tone * h, 0, 1.1) * 0.9 - rgba[..., c]) * inside
            rgba[..., 3] = np.maximum(rgba[..., 3], inside)
        oy, ox = tile // 2 * cell, tile % 2 * cell
        atlas[oy:oy + cell, ox:ox + cell] = rgba
    img = bpy.data.images.new("leaf_spray", cell * 2, cell * 2, alpha=True)
    img.pixels.foreach_set(atlas.ravel()); img.filepath_raw = os.path.join(OUT, "leaf_spray.png"); img.file_format = "PNG"; img.save()
    return img

DUSK = arg("--light", "dusk") == "dusk"
def evening(color, amount):
    """At dusk greens lose most of their own colour, so moonlight reads violet on them and firelight orange, not lime."""
    grey = (color @ [0.3, 0.55, 0.15])[:, None] * [1.12, 0.92, 1.1]
    return color + (grey - color) * amount if DUSK else color
def mesh(name, verts, faces, colors, normals=None, uvs=None):
    me = bpy.data.meshes.new(name)
    me.from_pydata(verts.tolist(), [], faces.tolist() if hasattr(faces, "tolist") else faces)
    layer = me.color_attributes.new("Color", "FLOAT_COLOR", "POINT")
    layer.data.foreach_set("color", np.c_[colors, np.ones(len(colors))].ravel().astype(np.float32))
    if uvs is not None:
        loops = np.empty(len(me.loops), np.int32); me.loops.foreach_get("vertex_index", loops)
        me.uv_layers.new(name="UVMap").data.foreach_set("uv", uvs[loops].ravel().astype(np.float32))
    me.shade_smooth()
    if normals is not None: me.normals_split_custom_set_from_vertices(normals.tolist())
    ob = bpy.data.objects.new(name, me)
    bpy.context.scene.collection.objects.link(ob)
    return ob

LEAF = leaf_texture()
GREENS = ("17424e", "24604f", "3a7d4b", "659c49", "a3c05a")
def leaves(name, masses, greens=GREENS, per_metre=30, size=1.0, evenly=0.2):
    P, N, C, UV, F = [], [], [], [], []
    for m in masses:
        a, b, c = m.r
        n = int(per_metre * 2 * math.pi * (a * b + a * c + b * c) / 3 * 1.5)
        p = m.surface(n)
        if len(masses) > 1: p = p[np.min([o.field(p) for o in masses if o is not m], axis=0) > -0.3]
        n = len(p)
        nrm = m.normal(p, 0.16)  # wide steps: the big form, not every lump
        stray = rng.random(n) < 0.2
        out = (p - m.c) * [1, 1, 0]
        flow = unit(out) * 0.7 + np.array([0, 0, -1.0]) + rng.normal(size=(n, 3)) * 0.38
        flow = unit(flow - nrm * (flow * nrm).sum(1, keepdims=True))
        flow = unit(flow + nrm * np.where(stray, rng.uniform(0.1, 0.6, n), 0)[:, None])
        side = unit(np.cross(nrm, flow))
        roll = rng.normal(size=n)[:, None] * 0.3
        side, face = unit(side + nrm * roll), unit(nrm - side * roll)
        lift = np.where(stray, rng.uniform(0.02, 0.14, n), rng.uniform(-0.22, 0.03, n))
        length = rng.uniform(0.62, 0.95, n) * size * np.where(stray, 0.8, 1); width = length * rng.uniform(0.75, 0.95, n)
        # the light part of a mass is broad patches, as a brush would lay them, not leaf by leaf
        patch = noise(p * 1.1 + 5) * 0.16 + noise(p * 2.6) * 0.07
        light = openness(p + nrm * 0.12, lambda q: np.min([o.field(q) for o in masses], axis=0))
        tone = 0.06 + 0.5 * light + 0.26 * smooth(-0.5, 0.9, nrm[:, 2]) + 0.07 * (p[:, 2] - np.mean([o.c[2] for o in masses]) + 0.35) / 2 + patch + rng.normal(size=n) * 0.025
        tone -= 0.12 * smooth(0, -0.2, lift)
        tile = rng.integers(0, 4, n)
        base = p + nrm * lift[:, None] - flow * (length * 0.45)[:, None]
        for v, bend in ((0, 0), (0.5, 0.07), (1, 0.02)):
            for u in (0, 1):
                q = base + flow * (length * v)[:, None] + side * (width * (u - 0.5))[:, None] + face * (bend * length)[:, None]
                P.append(q); N.append(unit(nrm + flow * 0.12 * v + side * (u - 0.5) * 0.15))
                C.append(evening(ramp(greens, tone + 0.05 * (v - 0.4)), evenly))
                UV.append(np.stack([(tile % 2 + 0.02 + 0.96 * u) / 2, (tile // 2 + 0.02 + 0.96 * v) / 2], -1))
        start = sum(len(x) for x in P[:-6]); i = np.arange(n) + start
        F += [np.stack([i + n * r, i + n * (r + 1), i + n * (r + 3), i + n * (r + 2)], -1) for r in (0, 2)]
    ob = mesh(name, np.concatenate(P), np.concatenate(F), np.concatenate(C), np.concatenate(N), np.concatenate(UV))
    print(f"[tree] {name}: {len(ob.data.polygons) // 2} leaf cards, {len(ob.data.polygons) * 2} triangles")
    return ob

# --- trunk: stems and roots as spines, fused into one skin, then grooved along the grain ---
def spine(points, radii, step=0.05):
    pts, rad = np.array(points, float), np.array(radii, float); out = []
    for i in range(len(pts) - 1):
        a, b, c, d = pts[max(i - 1, 0)], pts[i], pts[i + 1], pts[min(i + 2, len(pts) - 1)]
        for t in np.arange(0, 1, step / np.linalg.norm(c - b)):
            q = 0.5 * (2 * b + (c - a) * t + (2 * a - 5 * b + 4 * c - d) * t * t + (3 * b - a - 3 * c + d) * t ** 3)
            s = t * t * (3 - 2 * t); out.append((*q, rad[i] + (rad[i + 1] - rad[i]) * s))
    return np.array(out)
SPINES = [spine(p, r) for p, r in (
    # stems: each leaves the base with its own lean and swings back on itself
    ([(0, 0, -.2), (-.2, 0, .7), (-.5, .1, 1.7), (-.3, .15, 2.8), (-.55, .1, 3.9), (-.2, .05, 5.3)], [.74, .54, .42, .33, .22, .06]),
    ([(.1, 0, -.2), (.35, -.05, .6), (.55, -.2, 1.5), (1.1, -.2, 2.3), (1.3, .1, 3.2), (2.15, -.2, 3.95)], [.66, .48, .35, .27, .19, .06]),
    ([(-.3, .1, 1.0), (-.9, .3, 1.8), (-1.05, .15, 2.6), (-1.75, .4, 3.4), (-1.8, .45, 4.4)], [.3, .26, .2, .15, .05]),
    ([(-1.0, .2, 2.4), (-1.7, -.1, 2.75), (-2.1, -.3, 3.3), (-2.8, -.25, 3.6)], [.16, .13, .1, .04]),
    ([(.5, -.2, 1.4), (.7, -.8, 1.9), (1.15, -1.25, 2.3), (1.3, -1.9, 2.8)], [.2, .16, .12, .05]),
    ([(1.2, 0, 2.8), (1.9, .25, 2.8), (2.45, .1, 3.0), (3.1, .25, 3.15)], [.16, .13, .1, .04]),
    ([(-.3, .1, 2.7), (.25, .4, 3.4), (.2, .9, 3.9), (.2, 1.5, 4.4)], [.2, .16, .12, .05]),
    ([(-.45, .1, 3.3), (-.1, -.5, 3.6), (-.35, -1.0, 4.0), (-.15, -1.3, 4.4)], [.16, .13, .09, .04]),
    ([(-.5, .1, 3.8), (.3, .2, 4.2), (.95, .2, 4.9)], [.16, .13, .05]),
    # broken stubs
    ([(.3, .1, .9), (.75, .5, 1.5), (.75, .6, 1.9)], [.22, .14, .1]), ([(-.4, 0, 1.5), (-.7, -.45, 1.75), (-.75, -.62, 1.95)], [.16, .1, .07]),
    # roots: buttresses that run down the foot of the trunk and sink
    ([(-.2, 0, .75), (-.75, -.25, .28), (-1.3, -.4, .06), (-1.85, -.35, -.2)], [.36, .3, .2, .1]),
    ([(.2, -.1, .7), (.6, -.65, .3), (.95, -1.15, .05), (1.3, -1.35, -.2)], [.36, .28, .18, .1]),
    ([(.3, 0, .75), (.95, .1, .32), (1.5, 0, .1), (2.0, -.1, -.2)], [.36, .3, .2, .1]),
    ([(0, -.1, .6), (-.2, -.75, .22), (-.5, -1.2, .02), (-.65, -1.5, -.2)], [.36, .28, .17, .1]),
    ([(0, .1, .6), (.2, .9, .2), (0, 1.5, -.2)], [.36, .25, .1]))]

def limb(p):
    """Where a point lies on its nearest limb: which one, the angle round it, metres along it, the limb's radius there."""
    best = np.full(len(p), np.inf); which, ang, along, thick = (np.zeros(len(p)) for _ in range(4))
    for k, s in enumerate(SPINES):
        s = s[::2]; ax = unit(np.gradient(s[:, :3], axis=0)); x = unit(np.cross(ax, [0.3, 1, 0.1])); y = np.cross(ax, x)
        for lo in range(0, len(p), 20000):
            q = p[lo:lo + 20000]; part = slice(lo, lo + 20000)
            d = np.sqrt((q * q).sum(1)[:, None] + (s[:, :3] ** 2).sum(1) - 2 * q @ s[:, :3].T + 1e-9) / s[:, 3]
            i = d.argmin(1); near = d[np.arange(len(q)), i]; hit = near < best[part]; rel = q - s[i, :3]
            for dst, val in ((best, near), (which, k), (ang, np.arctan2((rel * y[i]).sum(1), (rel * x[i]).sum(1))),
                             (along, i * 0.1 + (rel * ax[i]).sum(1)), (thick, s[i, 3])):
                dst[part][hit] = np.broadcast_to(val, len(q))[hit]
    return which, ang, along, thick
def plates(p):
    """Bark as long overlapping plates, like broad strokes of a flat brush: distance to the gap, tone and place in the plate."""
    which, ang, along, thick = limb(p)
    ang = ang + along * 0.7; wide = 1.2 + 1.5 * smooth(0.08, 0.45, thick)
    c = np.stack([np.cos(ang) * wide, np.sin(ang) * wide, along * 0.85 + which * 7.3], -1)
    c = c + np.stack([noise(c * 0.9 + 3), noise(c * 0.9 + 11), noise(c * 0.9 + 23)], -1) * 0.45
    cell = np.floor(c); near = np.full((len(c), 2), np.inf); tone, across = np.zeros(len(c)), np.zeros(len(c))
    for o in np.ndindex(3, 3, 3):
        q = cell + np.array(o) - 1; h = (q % 32).astype(int)
        spot = q + 0.5 + 0.42 * np.stack([LATTICE[(h[:, 0] + a) % 32, (h[:, 1] + 7 * a) % 32, h[:, 2]] for a in range(3)], -1)
        d = np.linalg.norm(c - spot, axis=1); first = d < near[:, 0]
        near[:, 1] = np.where(first, near[:, 0], np.minimum(near[:, 1], d)); near[first, 0] = d[first]
        tone[first] = LATTICE[(h[first, 0] + 5) % 32, h[first, 1], (h[first, 2] + 9) % 32]
        across[first] = ((c - spot) * np.stack([-np.sin(ang), np.cos(ang), np.full(len(c), 0.6)], -1)).sum(1)[first]
    grain = noise(np.stack([np.cos(ang) * 9, np.sin(ang) * 9, along * 1.6 + which * 5], -1))
    return near[:, 1] - near[:, 0], tone, across, grain, thick
def bark(p, nrm):
    """The bark's colour: each plate one tone with a lit and a shaded side, dark gaps, leaf green where light and damp gather."""
    gap, tone, across, grain, thick = plates(p)
    edge = smooth(0.0, 0.16, gap)
    t = 0.5 + 0.13 * tone + 0.2 * np.clip(across, -0.8, 0.8) + 0.07 * grain + 0.14 * nrm[:, 2]
    t += 0.13 * smooth(0.05, 0.13, gap) * smooth(0.3, 0.16, gap) * (across > 0)  # a stroke of light along the plate's edge
    t -= (1 - edge) * 0.34 * smooth(0.04, 0.2, thick)
    t -= 0.3 * smooth(0.45, -0.1, crown(p)) + 0.16 * smooth(0.5, 0, p[:, 2])
    wood = ramp(("1f2230", "3d2f38", "664638", "94694a", "c49a68"), t)
    moss = ramp(("17333a", "245048", "44703f", "6d8f45", "93ab52"), t)
    damp = 0.5 * nrm[:, 2] + 0.35 * nrm[:, 1] + noise(p * 1.4 + 6) * 0.6 + 0.5 * smooth(0.9, 0.0, p[:, 2]) + 0.12 * tone
    return evening(wood + (moss - wood) * (0.6 * smooth(0.2, 0.85, damp))[:, None], 0.35)

def bake(me, size=1024):
    """Paints the bark function into the trunk's own texture."""
    me.calc_loop_triangles(); tris = me.loop_triangles
    def read(source, field, width, dtype=float):
        out = np.empty(len(source) * width, dtype); source.foreach_get(field, out); return out.reshape(-1, width)
    loops, corner = read(tris, "loops", 3, np.int32), read(tris, "vertices", 3, np.int32)
    uv, co, no = read(me.uv_layers[0].uv, "vector", 2) * size, read(me.vertices, "co", 3), read(me.vertices, "normal", 3)
    spot, normal, done = np.zeros((size, size, 3)), np.zeros((size, size, 3)), np.zeros((size, size), bool)
    for tri, v in zip(uv[loops], corner):
        lo, hi = np.maximum(np.floor(tri.min(0)).astype(int) - 1, 0), np.minimum(np.ceil(tri.max(0)).astype(int) + 2, size)
        (ax, ay), (bx, by), (cx, cy) = tri; area = (bx - ax) * (cy - ay) - (cx - ax) * (by - ay)
        if abs(area) < 1e-6: continue
        x, y = np.meshgrid(np.arange(lo[0], hi[0]) + 0.5, np.arange(lo[1], hi[1]) + 0.5)
        b = ((x - ax) * (cy - ay) - (cx - ax) * (y - ay)) / area; c = ((bx - ax) * (y - ay) - (x - ax) * (by - ay)) / area
        slack = 1.5 / math.sqrt(abs(area)); w = np.stack([1 - b - c, b, c], -1); hit = w.min(-1) > -slack
        # texels just outside an edge only fill what no triangle owns
        own = hit & ((w.min(-1) >= 0) | ~done[lo[1]:hi[1], lo[0]:hi[0]]); iy, ix = np.nonzero(own)
        spot[iy + lo[1], ix + lo[0]] = w[own] @ co[v]; normal[iy + lo[1], ix + lo[0]] = w[own] @ no[v]
        done[iy + lo[1], ix + lo[0]] |= w[own].min(-1) >= 0
    used = np.abs(spot).sum(-1) > 0; rgba = np.ones((size, size, 4), np.float32); rgba[..., :3] = srgb("4a3a35")
    rgba[used, :3] = bark(spot[used], unit(normal[used]))
    rgba[..., :3] = np.where(rgba[..., :3] <= 0.0031308, rgba[..., :3] * 12.92, 1.055 * np.maximum(rgba[..., :3], 1e-6) ** (1 / 2.4) - 0.055)
    img = bpy.data.images.new("bark", size, size); img.pixels.foreach_set(rgba.ravel())
    img.filepath_raw = os.path.join(OUT, "bark.png"); img.file_format = "PNG"; img.save(); return img

def trunk():
    parts, faces, off = [], [], 0
    for s in SPINES:
        ax = unit(np.gradient(s[:, :3], axis=0)); x = unit(np.cross(ax, [0.3, 1, 0.1])); y = np.cross(ax, x)
        a = np.arange(10) * math.tau / 10
        ring = s[:, None, :3] + (x[:, None] * np.cos(a)[:, None] + y[:, None] * np.sin(a)[:, None]) * s[:, None, 3:]
        parts.append(ring.reshape(-1, 3)); n = len(s)
        faces += [(off + i * 10 + k, off + i * 10 + (k + 1) % 10, off + i * 10 + 10 + (k + 1) % 10, off + i * 10 + 10 + k) for i in range(n - 1) for k in range(10)]
        faces += [tuple(off + k for k in range(9, -1, -1)), tuple(off + (n - 1) * 10 + k for k in range(10))]
        off += n * 10
    def applied(ob):
        me = bpy.data.meshes.new_from_object(ob.evaluated_get(bpy.context.evaluated_depsgraph_get())); ob.modifiers.clear(); ob.data = me; return me
    v = np.concatenate(parts); ob = mesh("Trunk", v, faces, np.ones((len(v), 3)))
    bpy.context.view_layer.objects.active = ob; ob.select_set(True)
    m = ob.modifiers.new("fuse", "REMESH"); m.mode, m.voxel_size = "VOXEL", 0.03
    m = ob.modifiers.new("soft", "SMOOTH"); m.iterations, m.factor = 8, 0.5
    me = applied(ob)
    # unwrapped while still smooth: the chiselled skin would fall apart into a thousand islands
    bpy.ops.object.mode_set(mode="EDIT"); bpy.ops.mesh.select_all(action="SELECT")
    bpy.ops.uv.smart_project(angle_limit=1.3, island_margin=0.004); bpy.ops.object.mode_set(mode="OBJECT")
    v = np.empty(len(me.vertices) * 3); nrm = v.copy()
    me.vertices.foreach_get("co", v); me.vertices.foreach_get("normal", nrm); v, nrm = v.reshape(-1, 3), nrm.reshape(-1, 3)
    gap, tone, across, _, thick = plates(v)
    # each plate is a chiselled facet: tilted across, cut deep at its edges
    depth = np.minimum(thick * 0.14, 0.05) * (smooth(0, 0.22, gap) - 0.7 + 0.35 * tone + 0.4 * np.clip(across, -0.7, 0.7))
    me.vertices.foreach_set("co", (v + nrm * depth[:, None]).ravel()); me.update()
    m = ob.modifiers.new("light", "DECIMATE"); m.ratio = min(1, 9000 / (2 * len(me.polygons)))
    me = applied(ob); me.materials.clear(); me.shade_smooth()
    layer = me.color_attributes.get("Color") or me.color_attributes.new("Color", "FLOAT_COLOR", "POINT")
    layer.data.foreach_set("color", np.ones(len(layer.data) * 4, np.float32))
    print(f"[tree] trunk {len(me.polygons)} triangles")
    return ob, bake(me)

# --- ground: painted patches and a carpet of blades that take the ground's colour ---
MEADOW = ("1c5148", "2c7046", "4c9142", "86b548", "c3c95c")
def patches(x, y):
    p = np.stack([x * 0.35, y * 0.35, np.zeros_like(x)], -1)
    return 0.45 + 0.24 * noise(p) + 0.14 * noise(p * 2.7 + 9)
def ground(height, color, extent, n=200):
    g = np.linspace(-extent, extent, n); x, y = (a.ravel() for a in np.meshgrid(g, g))
    v = np.stack([x, y, height(x, y)], -1); i = (np.arange(n - 1)[:, None] * n + np.arange(n - 1)).ravel()
    return mesh("Ground", v, np.stack([i, i + 1, i + n + 1, i + n], -1), color(x, y) * 0.75)
def grass(height, color, x, y, density=None, tall=1.0):
    count = len(x); tuft = noise(np.stack([x * 0.9, y * 0.9, np.zeros(count) + 4], -1))
    keep = rng.random(count) < (0.35 + 0.9 * smooth(-0.3, 0.4, tuft)) * (1 if density is None else density)
    x, y, tuft = x[keep], y[keep], tuft[keep]; n = len(x); short = 1 if density is None else 0.45 + 0.55 * density[keep]
    h = rng.uniform(0.13, 0.25, n) * (1 + 0.8 * smooth(0, 0.6, tuft)) * tall * short; w = rng.uniform(0.018, 0.032, n) * tall
    a = noise(np.stack([x * 0.3, y * 0.3, np.zeros(n) + 8], -1)) * 2.5 + 0.6 + rng.normal(size=n) * 0.5
    lean = np.stack([np.cos(a), np.sin(a), np.zeros(n)], -1); turn = rng.uniform(0, math.tau, n); side = np.stack([np.cos(turn), np.sin(turn), np.zeros(n)], -1)
    root = np.stack([x, y, height(x, y) - 0.02], -1); up = np.array([0, 0, 1.0]); col = color(x, y) * rng.uniform(0.9, 1.1, n)[:, None]
    P, C = [], []
    for f, wide, drift in ((0, 1, 0), (0, -1, 0), (0.55, 0.8, 0.22), (0.55, -0.8, 0.22), (1, 0, 0.75)):
        P.append(root + side * (w * wide)[:, None] + up * (h * (f - 0.18 * f * f))[:, None] + lean * (h * drift)[:, None])
        C.append(col * (0.75 + 0.55 * f))
    i = np.arange(n); quad = np.stack([i, i + n, i + 3 * n, i + 2 * n], -1).tolist(); tip = np.stack([i + 2 * n, i + 3 * n, i + 4 * n], -1).tolist()
    return mesh("Grass", np.concatenate(P), quad + tip, np.concatenate(C), np.tile(unit(up + lean * 0.25), (5, 1)))

# --- what the game does after drawing: glow round the lights, and a colour grade per lighting preset ---
def finish(path):
    img = bpy.data.images.load(path); w, h = img.size
    c = np.empty(w * h * 4, np.float32); img.pixels.foreach_get(c); c = c.reshape(h, w, 4); rgb = c[..., :3]
    hot = np.where(rgb.max(-1, keepdims=True) > 0.93, rgb, 0)
    # twice the size with black round it, or the glow of a light at one edge comes back in at the other
    fx, fy = np.meshgrid(np.fft.rfftfreq(w * 2), np.fft.fftfreq(h * 2)); halo = 0
    for size, share in ((0.006, 0.5), (0.03, 0.9)):
        k = np.exp(-2 * (math.pi * size * w) ** 2 * (fx ** 2 + fy ** 2))
        halo = halo + share * np.stack([np.fft.irfft2(np.fft.rfft2(hot[..., a], s=(h * 2, w * 2)) * k)[:h, :w] for a in range(3)], -1)
    if DUSK:
        lum = rgb @ [0.25, 0.6, 0.15]
        warm = smooth(0.0, 0.25, rgb[..., 0] - rgb[..., 2])[..., None]
        night = np.stack([lum * 0.82 + 0.05, lum * 0.82 + 0.035, lum * 1.2 + 0.13], -1)
        rgb = rgb + (night - rgb) * 0.36 * (1 - warm)
        halo = halo * 1.3
    c[..., :3] = np.clip(1 - (1 - np.clip(rgb, 0, 1)) * (1 - np.clip(halo, 0, 1)), 0, 1)
    img.pixels.foreach_set(c.ravel()); img.save(); bpy.data.images.remove(img)

# --- materials ---
FOG = None  # (colour, metres where it starts, metres where it is full, how much at most)
def painted(name, image=None, through=0.0, glow=None, strength=0.0, gloss=0.0):
    m = bpy.data.materials.new(name); t = m.node_tree; t.nodes.clear(); new, link = t.nodes.new, t.links.new
    if image: m["image"] = image.name  # what it was painted from, for game_level.py
    if glow is not None: m["glow"], m["strength"] = glow, strength
    out = new("ShaderNodeOutputMaterial")
    if glow is not None:
        e = new("ShaderNodeEmission"); e.inputs[0].default_value = (*srgb(glow), 1); e.inputs[1].default_value = strength
        link(e.outputs[0], out.inputs[0]); return m
    col = new("ShaderNodeVertexColor"); col.layer_name = "Color"; color = col.outputs[0]
    # Blender turns a card's normal round when it is seen from behind; turn it back, as the game's shader does
    geo = new("ShaderNodeNewGeometry"); flip = new("ShaderNodeMath"); flip.operation = "MULTIPLY_ADD"
    flip.inputs[1].default_value, flip.inputs[2].default_value = -2, 1; link(geo.outputs["Backfacing"], flip.inputs[0])
    turn = new("ShaderNodeVectorMath"); turn.operation = "SCALE"; link(geo.outputs["Normal"], turn.inputs[0]); link(flip.outputs[0], turn.inputs["Scale"])
    if image:
        tex = new("ShaderNodeTexImage"); tex.image = image
        mul = new("ShaderNodeMix"); mul.data_type, mul.blend_type = "RGBA", "MULTIPLY"; mul.inputs[0].default_value = 1
        link(color, mul.inputs[6]); link(tex.outputs[0], mul.inputs[7]); color = mul.outputs[2]
    d = new("ShaderNodeBsdfDiffuse"); link(color, d.inputs[0]); link(turn.outputs[0], d.inputs["Normal"]); shader = d.outputs[0]
    if through:
        tr = new("ShaderNodeBsdfTranslucent"); link(color, tr.inputs[0]); link(turn.outputs[0], tr.inputs["Normal"])
        mix = new("ShaderNodeMixShader"); mix.inputs[0].default_value = through; link(shader, mix.inputs[1]); link(tr.outputs[0], mix.inputs[2]); shader = mix.outputs[0]
    if gloss:
        shine = new("ShaderNodeBsdfGlossy"); shine.inputs["Roughness"].default_value = 0.12
        mix = new("ShaderNodeMixShader"); mix.inputs[0].default_value = gloss; link(shader, mix.inputs[1]); link(shine.outputs[0], mix.inputs[2]); shader = mix.outputs[0]
    if FOG:
        depth = new("ShaderNodeCameraData"); far = new("ShaderNodeMapRange"); link(depth.outputs["View Distance"], far.inputs[0])
        for k, value in zip((1, 2, 3, 4), (FOG[1], FOG[2], 0, FOG[3])): far.inputs[k].default_value = value
        air = new("ShaderNodeEmission"); air.inputs[0].default_value = (*srgb(FOG[0]), 1)
        mix = new("ShaderNodeMixShader"); link(far.outputs[0], mix.inputs[0]); link(shader, mix.inputs[1]); link(air.outputs[0], mix.inputs[2]); shader = mix.outputs[0]
    if image:
        cut = new("ShaderNodeMath"); cut.operation = "GREATER_THAN"; cut.inputs[1].default_value = 0.5; link(tex.outputs[1], cut.inputs[0])
        clear = new("ShaderNodeBsdfTransparent"); mix = new("ShaderNodeMixShader")
        link(cut.outputs[0], mix.inputs[0]); link(clear.outputs[0], mix.inputs[1]); link(shader, mix.inputs[2]); shader = mix.outputs[0]
    link(shader, out.inputs[0]); return m

# --- the scene's lights and small props ---
crown_set, rest_set, blockers = (bpy.data.collections.new(n) for n in ("crown", "rest", "blockers"))
scene = bpy.context.scene

def light(name, kind, at, color, energy, size=0.3, aim=None, only=None, blockers=None, shadow=True):
    ld = bpy.data.lights.new(name, kind); ld.color, ld.energy, ld.use_shadow = srgb(color), energy, shadow
    if kind == "SUN": ld.angle = 0.05
    else: ld.shadow_soft_size = size
    ob = bpy.data.objects.new(name, ld); ob.location = at; scene.collection.objects.link(ob)
    if aim is not None: ob.rotation_euler = (Vector(aim) - Vector(at)).to_track_quat("-Z", "Y").to_euler()
    if only: ob.light_linking.receiver_collection = only
    if blockers: ob.light_linking.blocker_collection = blockers
def solid(ob, color):
    ob.data.materials.append(m := painted(ob.name)); rest_set.objects.link(ob)
    col = m.node_tree.nodes["Diffuse BSDF"].inputs[0]; m.node_tree.links.remove(col.links[0]); col.default_value = (*srgb(color), 1); m["flat"] = color
def shape(kind, at, scale, turn=(0, 0, 0), **k):
    getattr(bpy.ops.mesh, f"primitive_{kind}_add")(location=at, rotation=turn, **k)
    ob = bpy.context.object; ob.scale = scale; bpy.ops.object.shade_smooth(); return ob
def glow(ob, color, strength):
    ob.data.materials.append(painted("Glow", glow=color, strength=strength)); ob.visible_shadow = False
def lamp(x, y, z, tall):
    """A glowing mushroom on a slim stem."""
    solid(shape("cone", (x, y, z + tall / 2), (1, 1, 1), radius1=0.1, radius2=0.05, depth=tall, vertices=12), "a9b4d8")
    v, f = [], []
    for r, h in ((0.05, -0.02), (0.22, -0.06), (0.27, 0.0), (0.24, 0.1), (0.15, 0.18), (0.01, 0.21)):
        v += [(x + r * math.cos(a), y + r * math.sin(a), z + tall + h) for a in np.arange(16) * math.tau / 16]
    f = [(i * 16 + k, i * 16 + (k + 1) % 16, i * 16 + 16 + (k + 1) % 16, i * 16 + 16 + k) for i in range(5) for k in range(16)]
    glow(mesh("LampCap", np.array(v), f, np.ones((len(v), 3))), "5fd9f5", 1.4)
def fire(x, y, z, big=1.0):
    for k in range(9):
        a = k * math.tau / 9; q = rng.uniform(0.8, 1.2)
        solid(shape("ico_sphere", (x + 0.42 * big * math.cos(a), y + 0.42 * big * math.sin(a), z + 0.05), (0.13 * q * big, 0.11 * big, 0.1 * q * big), (0, 0, a), subdivisions=2), "564e5c")
    for k in range(4):
        a = k * math.tau / 4 + 0.4
        solid(shape("cylinder", (x + 0.13 * big * math.cos(a), y + 0.13 * big * math.sin(a), z + 0.16 * big), (0.05 * big, 0.05 * big, 0.27 * big), (0, -0.85, a), vertices=10), "5a3a2c")
    # tongues of flame: fat low down, drawn out to a tip that bends, smaller and lighter ones in front
    for r, h, color, ahead in ((0.24, 0.95, "ff5a1a", 0), (0.17, 0.66, "ff9d2a", 0.13), (0.1, 0.4, "ffe08a", 0.24)):
        r, h, ahead = r * big, h * big, ahead * big
        for dx, q, bend in ((0, 1, 0.1), (0.15, 0.62, 0.16), (-0.15, 0.7, -0.14)):
            t, a = (g.ravel() for g in np.meshgrid(np.linspace(0, 1, 12), np.arange(12) * math.tau / 12, indexing="ij"))
            wide = r * q * 1.7 * np.sqrt(t + 0.02) * (1 - t) ** 0.9 * 1.5
            v = np.stack([x + dx * (r / 0.24) + wide * np.cos(a) + bend * big * q * np.sin(t * 3.6) * t, y - ahead + wide * np.sin(a), z + 0.08 + h * q * t], -1)
            f = [(i * 12 + k, i * 12 + (k + 1) % 12, i * 12 + 12 + (k + 1) % 12, i * 12 + 12 + k) for i in range(11) for k in range(12)]
            glow(mesh("Flame", v, f, np.ones((len(v), 3))), color, 1.2)
def both(name, kind, at, color, energy, **k):
    """The crown carries its own shade per vertex, as in the game, so its cards take light without shadowing each other."""
    light(name + "_crown", kind, at, color, energy, only=crown_set, blockers=blockers, **k); light(name, kind, at, color, energy, only=rest_set, **k)

def tree(name="Tree", greens=GREENS):
    crown_ob, (trunk_ob, bark_image) = leaves(name + "Leaves", masses, greens), trunk()
    crown_ob.data.materials.append(painted("Leaves", LEAF, through=0.22)); trunk_ob.data.materials.append(painted("Bark", bark_image))
    crown_set.objects.link(crown_ob)
    for group in (rest_set, blockers): group.objects.link(trunk_ob)
    return crown_ob, trunk_ob
def sky(color, strength):
    scene.world = bpy.data.worlds.new("World"); node = scene.world.node_tree.nodes["Background"]
    node.inputs[0].default_value = (*srgb(color), 1); node.inputs[1].default_value = strength
def shoot(name, pitch, dist, look, lens, turn=0):
    """One picture from the game's kind of camera: tilted down by pitch degrees, circling the point it looks at."""
    cam = bpy.data.objects.new(name, bpy.data.cameras.new(name)); scene.collection.objects.link(cam); scene.camera = cam
    a, b = math.radians(pitch), math.radians(turn); cam.data.lens, cam.data.clip_end = lens, 500
    cam.location = Vector(look) + Vector((dist * math.cos(a) * math.sin(b), -dist * math.cos(a) * math.cos(b), dist * math.sin(a)))
    cam.rotation_euler = (math.pi / 2 - a, 0, b)
    scene.render.engine = "BLENDER_EEVEE"; scene.eevee.taa_render_samples = int(arg("--samples", "48")); scene.view_settings.view_transform = "Standard"
    scene.render.resolution_x, scene.render.resolution_y = SIZE, int(SIZE * 0.6)
    scene.render.filepath = os.path.join(OUT, name + ".png"); bpy.ops.render.render(write_still=True); finish(scene.render.filepath)

# --- set pieces that stand on a scene's land ---
def line(*points):
    return spine([(x, y, 0) for x, y in points], [1] * len(points), 0.12)[:, :2]
def away(x, y, curve):
    curve = curve[::3] if len(curve) > 300 else curve  # lines are sampled finer than a distance needs
    p = np.stack([x, y], -1).astype(np.float32); curve = curve.astype(np.float32); out = np.empty(len(p))
    for lo in range(0, len(p), 20000):
        q = p[lo:lo + 20000]; out[lo:lo + 20000] = np.sqrt(((q * q).sum(1)[:, None] + (curve * curve).sum(1) - 2 * q @ curve.T).clip(0).min(1))
    return out
def flat_noise(x, y, scale, seed):
    return noise(np.stack([x * scale, y * scale, np.zeros_like(x) + seed], -1))
class Land:
    """A scene's ground: its height, how trodden each spot is (0 to 1), its tracks and its brook (lines), and the water's level."""
    def __init__(self, height, bare, tracks, brook, water):
        self.height, self.bare, self.tracks, self.brook, self.water = height, bare, tracks, brook, water
    def z(self, x, y):
        return float(self.height(np.array([float(x)]), np.array([float(y)]))[0])
    def trodden(self, x, y):
        return float(self.bare(np.array([float(x)]), np.array([float(y)]))[0])
    def color(self, x, y, dulled=0.3, greens=MEADOW):
        bare = self.bare(x, y); bank = smooth(self.water + 0.42, self.water + 0.07, self.height(x, y)) * smooth(4, 2, away(x, y, self.brook))
        earth = ramp(("54423f", "7d6350", "a5865f", "c4a876"), 0.5 + flat_noise(x, y, 0.8, 1) * 0.3 + flat_noise(x, y, 2.6, 4) * 0.22 + flat_noise(x, y, 7, 7) * 0.12)
        bare = np.maximum(bare, bank)[:, None]
        return evening(ramp(greens, patches(x, y)), dulled) * (1 - bare) + earth * bare
def lay(ob, through=0.0, gloss=0.0, image=None):
    ob.data.materials.append(painted(ob.name, image, through=through, gloss=gloss)); rest_set.objects.link(ob); return ob
def copy(ob, groups, at, turn, scale):
    twin = bpy.data.objects.new(ob.name, ob.data); twin.location, twin.rotation_euler, twin.scale = at, (0, 0, turn), scale
    scene.collection.objects.link(twin)
    for g in groups: g.objects.link(twin)

def water(land):
    brook = land.brook; u, v = (a.ravel() for a in np.meshgrid(np.linspace(-3, 3, 60), np.arange(len(brook))))
    v = v.astype(int); along = unit(np.gradient(brook, axis=0)); side = np.stack([-along[:, 1], along[:, 0]], -1)
    p = brook[v] + side[v] * u[:, None]; x, y = p.T; deep = land.water - land.height(x, y)
    flow = noise(np.stack([u * 1.5 + 0.4 * np.sin(v * 0.06), v * 0.034, np.zeros(len(u))], -1)); fine = noise(np.stack([u * 5.5, v * 0.075, np.ones(len(u))], -1))
    col = ramp(("a6dfe2", "5fb3c8", "3f86ae", "355f96", "2f467f"), smooth(0.0, 0.62, deep) * 0.85 + flow * 0.3 + fine * 0.14)
    foam = np.maximum(smooth(0.16, 0.07, deep + fine * 0.09), 0.6 * smooth(0.36, 0.46, fine + flow * 0.35))[:, None]
    col = col + (srgb("cfe6ff") - col) * foam
    i = (np.arange(len(brook) - 1)[:, None] * 60 + np.arange(59)).ravel()
    return mesh("Water", np.stack([x, y, np.full(len(x), land.water)], -1), np.stack([i, i + 1, i + 61, i + 60], -1), col, uvs=np.stack([u, v * 0.12], -1))
GAME = os.path.abspath(arg("--game", "../../../experimentation/mushrook-3d"))
def scheme_of(name):
    known = json.load(open(os.path.join(GAME, "content", "building_colours.json")))
    return {s["name"]: s for s in known["schemes"] + [known["cosmic"]]}[name]
def house(land, model, scheme, hx, hy, turn, size):
    before = set(bpy.data.objects); bpy.ops.import_scene.gltf(filepath=os.path.join(GAME, "assets", "mushroom_buildings", model + ".gltf"))
    fresh = set(bpy.data.objects) - before; ob = next(o for o in fresh if o.type == "MESH"); me = ob.data
    raw = me.color_attributes[0]; c = np.empty(len(raw.data) * 4, np.float32); raw.data.foreach_get("color", c); c = c.reshape(-1, 4)
    loops = np.empty(len(me.loops), int); me.loops.foreach_get("vertex_index", loops)
    if raw.domain == "POINT": c = c[loops]
    slot = np.empty(len(me.polygons), int); me.polygons.foreach_get("material_index", slot)
    size_of = np.empty(len(me.polygons), int); me.polygons.foreach_get("loop_total", size_of); slot = np.repeat(slot, size_of)
    names = [m.name.split(".")[0] for m in me.materials]; look = scheme_of(scheme)
    # the caps as building.gdshader paints them: r brightness, g place between crown, middle and rim (or accent), b shadow
    cap = slot == names.index("cap"); accent = (c[:, 1] > 0.5)[:, None]; t = (c[:, 1:2] - 0.55 * accent) / 0.45 * 1.1
    crown_c, middle, rim = (srgb(h) for h in look["caps"][["cottage", "bluecap", "tower", "tavern"].index(model)]); a = srgb(look["accent"])
    lo, mid, hi = np.where(accent, a * 1.5, crown_c), np.where(accent, a, middle), np.where(accent, a * 0.55, rim)
    paint = lo + (mid - lo) * smooth(0.15, 0.65, t); paint = (paint + (hi - paint) * smooth(0.7, 1.1, t)) * c[:, :1] ** 2 * 2
    paint = paint * (1 + ((0.09 + 0.5 * srgb("5a3a7e")) - 1) * c[:, 2:3])
    col = np.where(cap[:, None], np.minimum(paint, 1), c[:, :3]); col = evening(col, 0.12)
    while me.color_attributes: me.color_attributes.remove(me.color_attributes[0])
    me.color_attributes.new("Color", "FLOAT_COLOR", "CORNER").data.foreach_set("color", np.c_[col, np.ones(len(col))].ravel().astype(np.float32))
    for k, name in enumerate(names):
        image = next((n.image for n in me.materials[k].node_tree.nodes if n.type == "TEX_IMAGE"), None)
        me.materials[k] = painted(name, glow="ffc862", strength=1.15) if name == "glow" else painted(name, image)
    base = min(land.z(hx + dx * size, hy + dy * size) for dx in (-1.4, 0, 1.4) for dy in (-1.4, 0, 1.4)); r = math.radians(turn)
    ob.rotation_mode, ob.parent = "XYZ", None; ob.location, ob.rotation_euler, ob.scale = (hx, hy, base), (0, 0, r), (size,) * 3
    rest_set.objects.link(ob)
    out = 2.7 * size
    if DUSK: both(f"window{hx}", "POINT", (hx + out * math.sin(r), hy - out * math.cos(r), base + 1.35), "ffae5c", 330, size=0.5, shadow=False)
    return ob
PINKS = ("4a2a5c", "7c3f7c", "b45c96", "d987b0", "f0b4cc")
def bush(name, greens, evenly):
    lumps = [Mass(c, r) for c, r in (((0, 0, .42), (.8, .7, .62)), ((.62, .15, .3), (.55, .5, .42)), ((-.55, -.12, .28), (.5, .48, .4)))]
    ob = leaves(name, lumps, greens, per_metre=60, size=0.62, evenly=evenly); ob.data.materials.append(painted("Leaves", LEAF, through=0.22)); ob.location = (0, -400, 0)
    return ob
def flowers(land, name, area, count, petals, heart, tall, wide, seed):
    fx, fy = rng.uniform(area[0], area[1], count), rng.uniform(area[2], area[3], count); bare = land.bare(fx, fy)
    drift = flat_noise(fx, fy, 0.22, seed) + 0.25 * smooth(4, 1.2, np.min([away(fx, fy, t) for t in land.tracks], axis=0))
    ok = (drift > 0.5) & (bare < 0.1) & (land.height(fx, fy) > land.water + 0.2); fx, fy = fx[ok], fy[ok]; n = len(fx)
    top = np.stack([fx, fy, land.height(fx, fy) + tall * rng.uniform(0.8, 1.25, n)], -1); V, F, C = [], [], []
    def add(v, f, c): F.extend((np.array(f) + sum(map(len, V))).tolist()); V.append(v); C.append(c)
    shade = rng.uniform(0.85, 1.1, n)[:, None]
    for k in range(5):  # petals: kites round the heart; a tall flower stacks them up its stem
        a = k * math.tau / 5 + rng.uniform(0, 6, n); size = wide * rng.uniform(0.85, 1.15, n); lift = (k * 0.055 if tall > 0.4 else 0)
        d, e = np.stack([np.cos(a), np.sin(a), np.full(n, 0.35)], -1) * size[:, None], np.stack([-np.sin(a), np.cos(a), np.zeros(n)], -1) * size[:, None] * 0.42
        c0 = top - [0, 0, 0.16 - lift if tall > 0.4 else 0]; q = np.stack([c0, c0 + d * 0.6 + e, c0 + d, c0 + d * 0.6 - e], 1).reshape(-1, 3)
        add(q, np.arange(4 * n).reshape(-1, 4), np.repeat(srgb(petals) * shade, 4, 0) * np.tile([0.75, 1, 1.1, 1], n)[:, None])
    r = wide * 0.3; ring = np.array([(r, 0, .02), (0, r, .02), (-r, 0, .02), (0, -r, .02)])
    add((top[:, None] + ring).reshape(-1, 3), np.arange(4 * n).reshape(-1, 4), np.tile(srgb(heart), (4 * n, 1)))
    V = np.concatenate(V); ob = mesh(name, V, F, evening(np.concatenate(C), 0.1), np.tile([0, 0, 1.0], (len(V), 1)))
    lay(ob, through=0.2).visible_shadow = False
STONES = ("3f3d5c", "6a6888", "9592ad", "c2bccb")
LAID = []  # every stone laid: x, y, size, how far up its middle sits, turn
bpy.ops.mesh.primitive_ico_sphere_add(subdivisions=4); BALL = bpy.context.object; ME = BALL.data
BALL_AT = np.empty(len(ME.vertices) * 3); ME.vertices.foreach_get("co", BALL_AT); BALL_AT = unit(BALL_AT.reshape(-1, 3))
BALL_FACES = [tuple(f.vertices) for f in ME.polygons]; bpy.data.objects.remove(BALL)
def stone(land, sx, sy, s, sink=0.25, tall=1.0, colors=STONES, moss=0.7):
    """A block with flat cut faces and worn edges: a leaning box with its corners struck off."""
    box = np.array([(1, 0, 0), (-1, 0, 0), (0, 1, 0), (0, -1, 0), (0, 0, 1), (0, 0, -1)], float)
    cuts = unit(np.concatenate([box + rng.normal(size=(6, 3)) * 0.16, rng.normal(size=(9, 3)) * [1, 1, 0.7]]))
    far = np.concatenate([rng.uniform(0.72, 0.95, 6), rng.uniform(0.86, 1.05, 9)])
    reach = far / np.maximum(BALL_AT @ cuts.T, 1e-3); order = np.sort(reach, axis=1); face = reach.argmin(1)
    size = np.array([1, rng.uniform(0.75, 1), rng.uniform(0.6, 0.85) * tall]); v = BALL_AT * order[:, :1] * size; shift = rng.uniform(0, 20)
    nrm = unit(cuts[face] / size); worn = smooth(0.1, 0.0, order[:, 1] / order[:, 0] - 1)  # 1 along an edge between two cuts
    p = v * [1, 1, 1 / tall]; strokes = noise(v * s * [1.6, 1.6, 3.2] + shift)
    t = 0.36 + 0.34 * nrm[:, 2] - 0.12 * nrm[:, 0] + 0.16 * LATTICE[face, 3, int(shift)] + 0.1 * strokes + 0.14 * worn * (nrm[:, 2] > -0.2) + 0.12 * p[:, 2]
    c = ramp(colors, t); c = c + (srgb("4c8052") - c) * (moss * smooth(0.3, 0.62, nrm[:, 2] * 0.6 + noise(v * s * 1.3 + shift + 5) * 0.5))[:, None]
    ob = mesh("Stone", v * s, BALL_FACES, evening(c, 0.2), nrm); LAID.append((sx, sy, s, s * (0.5 - sink), shift))
    ob.location, ob.rotation_euler = (sx, sy, land.z(sx, sy) + s * (0.5 - sink)), (0, 0, shift); return lay(ob)
def bridge(land, x0, x1, y0, y1):
    n = 15; d = unit(np.array([x1 - x0, y1 - y0])); turn = math.atan2(d[1], d[0]); lift = max(land.z(x0, y0), land.z(x1, y1)) + 0.06
    spot = lambda f: (x0 + (x1 - x0) * f, y0 + (y1 - y0) * f, lift + 0.5 * math.sin(f * math.pi))
    for k in range(n):
        px, py, pz = spot(k / (n - 1)); tilt = -0.5 * math.pi * math.cos(k / (n - 1) * math.pi) / math.hypot(x1 - x0, y1 - y0)
        solid(shape("cube", (px, py, pz), (0.17, 0.95 * rng.uniform(0.94, 1.05), 0.05), (0, tilt, turn + rng.normal() * 0.03), size=2), ("9a6a4c", "85583f", "a97a58")[k % 3])
    for side in (-1, 1):
        ends = []
        for f in (0.02, 0.35, 0.65, 0.98):
            px, py, pz = spot(f); px, py = px - d[1] * side * 0.9, py + d[0] * side * 0.9; ends.append(Vector((px, py, pz + 0.72)))
            solid(shape("cylinder", (px, py, pz + 0.35), (0.075, 0.075, 0.45), vertices=8), "6d4636")
        for a, b in zip(ends, ends[1:]):
            m = (a + b) / 2; rail = shape("cylinder", m, (0.055, 0.055, (b - a).length / 2 + 0.05), vertices=8); rail.rotation_euler = (b - a).to_track_quat("Z", "Y").to_euler(); solid(rail, "85583f")
