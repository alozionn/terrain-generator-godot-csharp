#[compute]
#version 450
// GPU grass field (experiment). Every frame, each lane is one candidate blade: a blade IS its world grid cell, so
// placement is a pure function of position and moving the camera never reshuffles the field. Survivors append into
// two indirect MultiMesh buffers (near HI blades, far LO blades); gpu_grass_finalize.glsl writes the draw counts.
// Technique after Waailand (github.com/Niekvdm/godot-waailand, MIT, Copyright (c) 2026 Digitzone): the per-cell
// placement, threshold distance per rank, grow-over-travel ramp, Voronoi clumps and workgroup-batched atomics.

layout(local_size_x = 16, local_size_y = 16, local_size_z = 1) in;

layout(set = 0, binding = 0, std430) restrict readonly buffer Params { vec4 v[]; } P;
layout(set = 0, binding = 1) uniform sampler2D heights;     // R32F, one texel per height sample
layout(set = 0, binding = 2) uniform sampler2D field;       // density, tall share, flower share, tall height (m / 2)
layout(set = 0, binding = 3) uniform sampler2D tall_color;  // tall blade tip colour (sRGB), a unused
layout(set = 0, binding = 4) uniform sampler2D head_color;  // flower head colour (sRGB)
layout(set = 0, binding = 5, std430) restrict buffer Counters { uint n[4]; } C;
layout(set = 0, binding = 6, std430) restrict writeonly buffer DstHi { vec4 d[]; } dst_hi;
layout(set = 0, binding = 7, std430) restrict writeonly buffer DstLo { vec4 d[]; } dst_lo;

layout(push_constant, std430) uniform Push { ivec2 tile0; ivec2 tiles; } pc;

#define CAM           P.v[0].xyz
#define PITCH         P.v[0].w
#define R_MAX         P.v[7].x
#define EDGE_FADE     P.v[7].y
#define D_MORPH       P.v[7].z
#define D_SWITCH      P.v[7].w
#define K_LO          P.v[8].x
#define WIDTH_EXP     P.v[8].y
#define GROW_M        P.v[8].z
#define TOP_DOWN      P.v[8].w
#define K_FAR         P.v[9].x
#define DF0           P.v[9].y
#define DF1           P.v[9].z
#define WIDTH_CAP     P.v[9].w
#define MAP_N         int(P.v[10].x)
#define SPACING       P.v[10].y
#define CAP_HI        uint(P.v[10].z)
#define CAP_LO        uint(P.v[10].w)
#define CLUMP_CELL    P.v[11].x
#define CLUMP_PULL    P.v[11].y
#define SHORT_RANGE   P.v[11].z
#define MAX_SLOPE_COS P.v[11].w
#define SHORT_H       P.v[12].x
#define FLOWER_H      P.v[12].y
#define BLADE_W       P.v[12].z
#define SHORT_COLOR   P.v[13].xyz

#define TAU 6.28318530718

// Hash streams keyed on an integer cell (pcg3d, Jarzynski & Olano 2020).
uvec3 pcg3d(uvec3 v) {
	v = v * 1664525u + 1013904223u;
	v.x += v.y * v.z; v.y += v.z * v.x; v.z += v.x * v.y;
	v ^= v >> 16u;
	v.x += v.y * v.z; v.y += v.z * v.x; v.z += v.x * v.y;
	return v;
}

vec3 rnd3(ivec2 c, uint stream) {
	uvec3 h = pcg3d(uvec3(uint(c.x), uint(c.y), stream));
	return vec3(h >> 8u) * (1.0 / 16777216.0);
}

// Ground height, bilinear between the four samples around xz; -1e9 off the map.
float ground_h(vec2 xz) {
	vec2 g = xz / SPACING;
	ivec2 v0 = ivec2(floor(g));
	if (any(lessThan(v0, ivec2(0))) || any(greaterThanEqual(v0 + 1, ivec2(MAP_N)))) {
		return -1e9;
	}
	vec2 f = g - vec2(v0);
	float a = texelFetch(heights, v0, 0).r, b = texelFetch(heights, v0 + ivec2(1, 0), 0).r;
	float c = texelFetch(heights, v0 + ivec2(0, 1), 0).r, d = texelFetch(heights, v0 + ivec2(1, 1), 0).r;
	return mix(mix(a, b, f.x), mix(c, d, f.x), f.y);
}

vec3 ground_n(vec2 xz, float h) {
	float s = SPACING;
	return normalize(vec3(h - ground_h(xz + vec2(s, 0.0)), s, h - ground_h(xz + vec2(0.0, s))));
}

vec2 map_uv(vec2 xz) {
	return (xz / SPACING + 0.5) / float(MAP_N);
}

bool in_frustum(vec3 c, float r) {
	for (int i = 0; i < 6; i++) {
		vec4 pl = P.v[1 + i];
		if (dot(pl.xyz, c) + pl.w < -r) {
			return false;
		}
	}
	return true;
}

// Inverse of smoothstep's cubic on [0, 1].
float inv_smooth(float y) {
	return 0.5 - sin(asin(1.0 - 2.0 * clamp(y, 0.0, 1.0)) / 3.0);
}

// The camera distance at which a blade of rank q stops existing: keep(d) falls 1 -> K_LO over [D_MORPH, D_SWITCH],
// K_LO -> K_FAR over [DF0, DF1], and the edge closes it over the last EDGE_FADE metres of R_MAX. Closed form per
// segment (the ramps must not overlap).
float threshold_distance(float q) {
	if (q >= 1.0) {
		return -1e9;
	}
	if (q > K_LO) {
		return D_MORPH + inv_smooth((1.0 - q) / (1.0 - K_LO)) * (D_SWITCH - D_MORPH);
	}
	if (q > K_FAR) {
		return DF0 + inv_smooth((K_LO - q) / (K_LO - K_FAR)) * (DF1 - DF0);
	}
	return (R_MAX - EDGE_FADE) + inv_smooth(1.0 - q / K_FAR) * EDGE_FADE;
}

// Distance for thinning, shortened when looking down (as foliage_common.gdshaderinc's foliage_distance).
float effective_distance(vec3 p) {
	vec3 to = p - CAM;
	float d = length(to);
	return d * mix(TOP_DOWN, 1.0, length(to.xz) / max(d, 1e-3));
}

// Nearest of the 9 jittered clump centres around p.
vec2 clump_centre(vec2 p, out ivec2 id) {
	ivec2 c0 = ivec2(floor(p / CLUMP_CELL));
	float best = 1e9;
	vec2 centre = p;
	id = c0;
	for (int y = -1; y <= 1; y++) {
		for (int x = -1; x <= 1; x++) {
			ivec2 c = c0 + ivec2(x, y);
			vec2 q = (vec2(c) + rnd3(c, 7u).xy) * CLUMP_CELL;
			float dd = dot(q - p, q - p);
			if (dd < best) {
				best = dd;
				centre = q;
				id = c;
			}
		}
	}
	return centre;
}

float pack_rgb(vec3 c) {
	vec3 b = floor(clamp(c, 0.0, 1.0) * 255.0 + 0.5);
	return b.r * 65536.0 + b.g * 256.0 + b.b;
}

shared bool s_skip;
shared uint s_n[2];
shared uint s_base[2];

void main() {
	ivec2 tile = pc.tile0 + ivec2(gl_WorkGroupID.xy);
	uint lid = gl_LocalInvocationIndex;

	if (lid == 0u) {
		s_n[0] = 0u;
		s_n[1] = 0u;
		float tsize = 16.0 * PITCH;
		vec2 c2 = (vec2(tile) + 0.5) * tsize;
		float th = ground_h(c2);
		vec3 c = vec3(c2.x, th < -1e8 ? CAM.y : th, c2.y);
		float tr = tsize * 0.7072 + 2.0;
		s_skip = distance(c, CAM) - tr > R_MAX + 0.5 * GROW_M || !in_frustum(c, tr);
	}
	barrier();
	if (s_skip) {
		return;
	}

	ivec2 cell = tile * 16 + ivec2(gl_LocalInvocationID.xy);
	vec3 hb = rnd3(cell, 1u);   // jitter.xy, rank
	vec3 hc = rnd3(cell, 2u);   // yaw, height jitter, seed
	vec3 hd = rnd3(cell, 3u);   // type pick, lean, spare
	vec2 pos = (vec2(cell) + hb.xy) * PITCH;

	ivec2 cid;
	vec2 centre = clump_centre(pos, cid);
	vec3 hk = rnd3(cid, 8u);    // clump height, facing, colour
	float cdist = clamp(length(pos - centre) / (CLUMP_CELL * 0.75), 0.0, 1.0);
	pos = mix(pos, centre, CLUMP_PULL);

	vec4 fm = texture(field, map_uv(pos));
	float dens = fm.r;
	// type: 2 flower, 1 tall, 0 short
	int ty = hd.x < fm.b ? 2 : (hd.x < fm.b + (1.0 - fm.b) * fm.g ? 1 : 0);

	float gh = ground_h(pos);
	bool alive = dens > 0.0 && gh > -1e8;
	vec3 root = vec3(pos.x, gh - 0.02, pos.y);
	vec3 gn = alive ? ground_n(pos, gh) : vec3(0.0, 1.0, 0.0);
	alive = alive && gn.y >= MAX_SLOPE_COS;

	float d = distance(root, CAM);
	float de = effective_distance(root);
	float sm = smoothstep(D_MORPH, D_SWITCH, de);
	float keep = mix(mix(1.0, K_LO, sm), K_FAR, smoothstep(DF0, DF1, de));
	float db = threshold_distance(hb.z / max(dens, 1e-6));
	if (ty == 0) {
		db = min(db, SHORT_RANGE * mix(0.5, 1.0, hc.z));   // short grass is close-up detail
	}
	float g = clamp((db - de) / GROW_M + 0.5, 0.0, 1.0);
	alive = alive && g > 0.0 && d < R_MAX + GROW_M;
	float sg = sqrt(g);

	float base_h = ty == 1 ? fm.a * 2.0 : (ty == 2 ? FLOWER_H : SHORT_H);
	float H = base_h * mix(0.75, 1.25, hk.x) * (1.0 - 0.35 * cdist) * mix(0.8, 1.2, hc.y);
	float W = BLADE_W * (ty == 0 ? 0.75 : 1.0) * min(pow(keep, -WIDTH_EXP), WIDTH_CAP);
	alive = alive && in_frustum(root + vec3(0.0, H * 0.5, 0.0), H * 0.6 + 0.3);

	// facing: own yaw pulled toward the clump's, so a tussock reads as one
	float yaw = hc.x * TAU;
	float cf = hk.y * TAU;
	vec2 fd = mix(vec2(cos(yaw), sin(yaw)), vec2(cos(cf), sin(cf)), 0.5);
	fd = length(fd) > 1e-3 ? normalize(fd) : vec2(1.0, 0.0);

	uint bin = de < D_SWITCH ? 0u : 1u;
	uint slot = 0u;
	if (alive) {
		slot = atomicAdd(s_n[bin], 1u);
	}
	barrier();
	if (lid == 0u) {
		s_base[0] = atomicAdd(C.n[0], s_n[0]);
		s_base[1] = atomicAdd(C.n[1], s_n[1]);
	}
	barrier();
	if (!alive) {
		return;
	}

	vec3 tip = ty == 0 ? SHORT_COLOR : texture(tall_color, map_uv(pos)).rgb;
	tip *= mix(0.85, 1.15, hk.z);
	float head = ty == 2 ? pack_rgb(texture(head_color, map_uv(pos)).rgb) : -1.0;

	// Basis columns: X side, Y up, Z facing; leaning a little away from the clump centre
	vec3 F = vec3(fd.x, 0.0, fd.y);
	vec3 S = vec3(fd.y, 0.0, -fd.x);
	vec4 r0 = vec4(S.x, 0.0, F.x, root.x);
	vec4 r1 = vec4(0.0, 1.0, 0.0, root.y);
	vec4 r2 = vec4(S.z, 0.0, F.z, root.z);
	vec4 col = vec4(tip, head);
	vec4 cus = vec4(H * sg, W * sg, hd.y, hc.z);

	uint idx = s_base[bin] + slot;
	uint o = idx * 5u;
	if (bin == 0u) {
		if (idx < CAP_HI) {
			dst_hi.d[o] = r0; dst_hi.d[o + 1u] = r1; dst_hi.d[o + 2u] = r2; dst_hi.d[o + 3u] = col; dst_hi.d[o + 4u] = cus;
		} else {
			atomicOr(C.n[3], 1u);
		}
	} else {
		if (idx < CAP_LO) {
			dst_lo.d[o] = r0; dst_lo.d[o + 1u] = r1; dst_lo.d[o + 2u] = r2; dst_lo.d[o + 3u] = col; dst_lo.d[o + 4u] = cus;
		} else {
			atomicOr(C.n[3], 2u);
		}
	}
}
