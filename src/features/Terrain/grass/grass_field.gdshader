// Blades of the grass field, one per instance, placed by grass_place.glsl. Roots take the ground's own colour, normal
// and light, so blades grow out of it without an edge and a lawn reads as one soft surface; tips are lighter and catch
// the sun. Farther blades are fewer and wider (see the kernel), so strokes keep their size on screen.
// Instance: Y axis = the ground's normal, Z = the way the blade leans. COLOR.rgb = ground colour (linear), COLOR.a = tip
// colour, sqrt, packed as 8-bit rgb. CUSTOM = (height m, distance it vanishes at, 255 x how far it dries with the field
// + lean 0..1, seed 0..1).
// The mesh only says where on the blade a vertex is: UV.y 0 root .. 1 tip, UV.x across 0..1.
shader_type spatial;
render_mode cull_disabled;

#include "res://src/features/Terrain/surface/foliage_common.gdshaderinc"

uniform float blade_width = 0.05;    // metres, close to the camera
uniform float near_distance = 12.0;  // every blade up to here, then fewer and wider
uniform float max_widen = 6.0;
uniform float grow_power : hint_range(0.0, 1.0) = 0.6; // how much of the widening the height follows
uniform float grown_height = 0.85;  // metres that growth stops at: a lawn thickens with distance, tall grass keeps its height
uniform float view_top_down = 0.6;
uniform vec2 mesh_morph = vec2(8.0, 14.0); // the curve straightens into the light mesh's over this distance
uniform vec2 calm = vec2(100.0, 190.0);    // tips fade to the ground's colour before the last blades go
uniform float lawn_height = 0.3;     // the blades' usual height: those of a big tuft are wider as they are higher
uniform float tufts : hint_range(0.0, 1.0) = 0.0; // how much tufts differ in size
uniform float lean = 0.2;            // how far a tip leans its own way, x height: little, so the wind alone gives a field its direction
uniform float sway = 0.15;           // tip sway, x height, in a normal wind
uniform float root_shade : hint_range(0.0, 1.0) = 0.28;
uniform float gust_sheen : hint_range(0.0, 0.5) = 0.16;
uniform float patch_light = 0.5; // how much lighter the tall patches of a field are than the short ones
uniform float round_normal = 0.6; // how far the normal turns toward a blade's edges, so a flat blade shades as a round one
uniform float thicken : hint_range(0.0, 1.0) = 0.7; // how much of its width a blade keeps when seen edge-on
uniform float backlight : hint_range(0.0, 1.0) = 0.25;

varying float v_height;
varying vec3 v_root;
varying vec3 v_tip;
varying float v_bake;
varying float l_bake;
varying float l_height;
varying flat vec3 v_lit_at; // view space

vec3 unpack_rgb(float p) {
	float r = floor(p / 65536.0);
	float g = floor((p - r * 65536.0) / 256.0);
	return vec3(r, g, p - r * 65536.0 - g * 256.0) / 255.0;
}

// The blade's outline and curve at y, side -1..1 across, for a blade 1 wide and 1 high.
vec3 blade_at(float side, float y, float bend) {
	float half_width = 0.5 * sqrt(1.0 - y) * (0.75 + 0.6 * y);
	return vec3(side * half_width, y * (1.0 - 0.25 * bend * y), bend * y * y);
}

void vertex() {
	vec3 root = MODEL_MATRIX[3].xyz;
	float de = foliage_view_distance(root, CAMERA_POSITION_WORLD + eye_shift, view_top_down);
	float grown = smoothstep(0.0, 1.0, clamp((INSTANCE_CUSTOM.y - de) / (0.2 * INSTANCE_CUSTOM.y), 0.0, 1.0));
	float widen = clamp(de / near_distance, 1.0, max_widen);
	float w = blade_width * widen * mix(0.8, 1.2, fract(INSTANCE_CUSTOM.w * 7.0)) * grown;
	w *= mix(1.0, clamp(sqrt(INSTANCE_CUSTOM.x / lawn_height), 0.75, 1.2), tufts);
	float patch_height = field_height(root.xz);
	float h = max(INSTANCE_CUSTOM.x, min(INSTANCE_CUSTOM.x * pow(widen, grow_power), grown_height));
	h *= sqrt(grown) * (1.0 + patch_height);

	float y = UV.y, side = UV.x * 2.0 - 1.0, bend = lean * (0.6 + 0.8 * fract(INSTANCE_CUSTOM.z));
	vec3 p = blade_at(side, y, bend);
	// The light mesh has vertices at 0, 0.5 and 1 only: the full one slides onto its edges before it takes over, so the
	// two are the same blade where one replaces the other.
	float straight = smoothstep(mesh_morph.x, mesh_morph.y, de);
	float swing = y * y; // how much of the wind this height takes
	if (straight > 0.0) {
		float below = min(floor(y * 2.0) * 0.5, 0.5);
		swing = mix(swing, mix(below * below, (below + 0.5) * (below + 0.5), (y - below) * 2.0), straight);
		p = mix(p, mix(blade_at(side, below, bend), blade_at(side, below + 0.5, bend), (y - below) * 2.0), straight);
	}
	VERTEX = p * vec3(w, h, h);

	vec3 world = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
	float gust;
	VERTEX += foliage_to_local(grass_bend(world, p.y * h, sqrt(swing), sway, INSTANCE_CUSTOM.w, TIME, gust), MODEL_MATRIX);

	float dry = field_dryness(root.xz) * floor(INSTANCE_CUSTOM.z) / 255.0; // as the ground does
	float quiet = smoothstep(calm.x, calm.y, de);
	v_height = y;
	v_root = field_dried(COLOR.rgb, dry);
	vec3 tip = unpack_rgb(COLOR.a);
	v_tip = mix(field_dried(tip * tip, dry) * (1.0 + gust * gust_sheen) * (1.0 + patch_height * patch_light), v_root, quiet);
	// from afar a dark root is a speck, not depth: it eases off as blades turn into strokes
	float depth = root_shade * mix(1.0, 0.35, smoothstep(near_distance, near_distance * 3.0, de));
	v_root *= mix(1.0 - depth, 1.0, quiet);
	// REF: "Procedural Grass in Ghost of Tsushima" (GDC 2021): blades seen edge-on are pushed out sideways in view space,
	// so a field looks full from every side; normals are rounded across a blade up close and are the ground's far off
	vec3 to_eye = normalize(CAMERA_POSITION_WORLD - root);
	vec3 across = normalize(MODEL_MATRIX[0].xyz);
	float edge_on = pow(abs(dot(across, to_eye)), 4.0);
	// square to the line of sight of this very blade: with the camera's own right, blades off centre would shrink instead
	vec3 right = normalize(cross(INV_VIEW_MATRIX[1].xyz, to_eye));
	right *= dot(across, right) < 0.0 ? -1.0 : 1.0;
	VERTEX += foliage_to_local(right * p.x * w * edge_on * thicken, MODEL_MATRIX);
	NORMAL = normalize(vec3(side * round_normal * (1.0 - straight), 1.0, 0.0));
	// a blade is lit or shadowed whole, by the light at its root: shadows on the lawn end in blades, not on a line
	v_lit_at = (VIEW_MATRIX * vec4(root + vec3(0.0, 0.1, 0.0), 1.0)).xyz;
	v_bake = terrain_shadow_at(root.xz);
}

void fragment() {
	ALBEDO = mix(v_root, v_tip, v_height * v_height * (3.0 - 2.0 * v_height));
	if (!FRONT_FACING) NORMAL = -NORMAL; // both sides of a blade take the light the same way
	ROUGHNESS = 0.85;
	SPECULAR = 0.15;
	l_bake = v_bake;
	l_height = v_height;
	LIGHT_VERTEX = v_lit_at;
}

void light() {
	float shadow = ATTENUATION * (LIGHT_IS_DIRECTIONAL ? l_bake : 1.0);
	float ndl = dot(NORMAL, LIGHT);
	// roots are lit as the ground is; tips wrap the light softly and let the sun through from behind
	float diffuse = mix(clamp(ndl, 0.0, 1.0), clamp((ndl + 0.3) / 1.3, 0.0, 1.0), l_height);
	float through = pow(clamp(dot(-VIEW, LIGHT), 0.0, 1.0), 3.0) * backlight * l_height;
	DIFFUSE_LIGHT += (diffuse + through) * shadow * LIGHT_COLOR / PI;
}
