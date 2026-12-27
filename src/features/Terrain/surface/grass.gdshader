// Stylised grass and flower clumps. Blades carry their height (0 root .. 1 tip) in UV.y; UV.x > 1.5 marks a flower
// head. UV2 is each vertex's offset from its blade's centre line (xz), so blades can widen. Vertex colour (times the
// instance tint) varies brightness per blade; vertex alpha is the blade's own distance cut-off. Wind, and the dry and
// tall patches that vary a field, come from field.gdshaderinc.
// Lit by a custom light(): soft wrap diffuse, light through the blades from behind, and the baked decor shadow, so
// grass under a tree sits in its shade without any realtime leaf shadows.
shader_type spatial;
render_mode cull_disabled;

#include "res://src/features/Terrain/surface/foliage_common.gdshaderinc"

group_uniforms colour;
uniform vec3 root_color : source_color = vec3(0.22, 0.36, 0.12);
uniform vec3 tip_color : source_color = vec3(0.62, 0.82, 0.33);
uniform vec3 head_color : source_color = vec3(0.95, 0.82, 0.3);
uniform float root_ao : hint_range(0.0, 1.0) = 0.35;
uniform float backlight : hint_range(0.0, 1.0) = 0.35;
group_uniforms blade_wind;
uniform float wind_strength = 0.15; // tip sway, x height, in a normal wind
uniform float gust_sheen : hint_range(0.0, 0.5) = 0.18; // how much paler tips turn while a gust bends them
group_uniforms shading;
uniform float up_normal : hint_range(0.0, 1.0) = 0.85; // bend normals toward the sky so clumps read as soft masses
group_uniforms blades;
// Within a clump, blades drop out one by one between these distances, down to blade_min of them; the survivors
// widen (blade_widen) so the clump keeps its weight. The far LOD mesh holds only the blades kept at blade_min.
uniform vec2 blade_thin = vec2(6.0, 25.0);
uniform float blade_min : hint_range(0.0, 1.0) = 0.3;
uniform float blade_widen : hint_range(0.0, 1.0) = 0.7;
group_uniforms;

varying float v_height;
varying float v_head;
varying vec3 v_tint;
varying float v_bake;
varying float l_bake;
varying float v_gust;
varying float v_dry;

void vertex() {
	v_height = UV.y;
	v_head = step(1.5, UV.x);
	v_tint = COLOR.rgb;

	vec3 origin = MODEL_MATRIX[3].xyz;
	vec3 eye = CAMERA_POSITION_WORLD + eye_shift;
	float d = distance(origin, eye);
	float de = foliage_distance(origin, eye);
	float keep = foliage_keep(de, d);
	float blade_keep = mix(1.0, blade_min, smoothstep(blade_thin.x, blade_thin.y, de));
	float size = foliage_grow(keep, origin) * clamp((blade_keep - COLOR.a) * 15.0, 0.0, 1.0);
	// survivors widen, and whole clumps spread, so thinning keeps the ground covered
	VERTEX.xz += UV2 * (pow(max(blade_keep, 0.05), -blade_widen) - 1.0);
	VERTEX.xz *= foliage_spread(keep);
	VERTEX *= size;

	// the field's tall and short patches (field.gdshaderinc), the same ones the ground's far carpet follows
	VERTEX.y *= 1.0 + field_height(origin.xz);

	vec3 world = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
	float gust;
	vec3 push = grass_bend(world, world.y - origin.y, v_height, wind_strength, foliage_hash(origin.xz), TIME, gust);
	VERTEX += foliage_to_local(push, MODEL_MATRIX);
	v_gust = gust;

	vec3 local_up = normalize((vec4(0.0, 1.0, 0.0, 0.0) * MODEL_MATRIX).xyz);
	NORMAL = normalize(mix(NORMAL, local_up, up_normal));
	v_bake = terrain_shadow_at(origin.xz);
	// dry patches, and each clump a little drier or greener than its neighbours
	v_dry = clamp(field_dryness(origin.xz) + (foliage_hash(origin.xz + 7.31) - 0.5) * 0.25 * field_dry, 0.0, 1.0);
}

void fragment() {
	vec3 blade = mix(root_color, field_dried(tip_color, v_dry), smoothstep(0.0, 1.0, v_height));
	// a passing gust bends blades over and shows their paler backs toward the tips
	blade *= 1.0 + v_gust * gust_sheen * v_height;
	vec3 albedo = mix(blade, head_color, v_head) * v_tint;
	if (!FRONT_FACING) NORMAL = -NORMAL; // light both sides of a blade the same, no dark backs
	ALBEDO = albedo;
	AO = mix(1.0 - root_ao, 1.0, smoothstep(0.0, 0.7, v_height));
	AO_LIGHT_AFFECT = 0.4;
	ROUGHNESS = 0.85;
	SPECULAR = 0.15;
	l_bake = v_bake * mix(0.75, 1.0, v_height); // roots sit a little in their own clump's shade
}

void light() {
	float shadow = ATTENUATION * (LIGHT_IS_DIRECTIONAL ? l_bake : 1.0);
	float wrap = clamp((dot(NORMAL, LIGHT) + 0.3) / 1.3, 0.0, 1.0);
	// sun behind the blades shines through them, mostly near the tips
	float through = pow(clamp(dot(-VIEW, LIGHT), 0.0, 1.0), 3.0) * backlight * 2.0;
	DIFFUSE_LIGHT += (wrap + through) * shadow * LIGHT_COLOR / PI;
}
