// Authored foliage (trees, bushes, plants, grass cards from model packs) with wind. Takes over the imported material:
// albedo texture and colour, alpha cut-out, bark normal map. Sway grows with height above the model's
// base; leaves also flutter, and can bend their normals outward from the canopy for soft, painterly shading.
// Wind and distance thinning come from foliage_common.gdshaderinc, shared with grass.gdshader.
// Lit by a custom light(): leaves wrap the light softly and glow when the sun is behind them; ground cover
// (receive_bake) sits in the baked shade of trees, which cast no realtime shadows.
// Included by foliage.gdshader (opaque) and foliage_cutout.gdshader (FOLIAGE_CUTOUT: alpha-tested leaves and bark). Godot
// sees ALPHA_SCISSOR_THRESHOLD when it compiles a shader, so a shader that writes it puts every surface on the
// alpha-clip path, opaque or not; opaque surfaces get their own shader instead.

#include "res://src/features/Terrain/surface/foliage_common.gdshaderinc"

uniform sampler2D albedo_texture : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform vec4 albedo_color : source_color = vec4(1.0);
#ifdef FOLIAGE_CUTOUT
uniform float alpha_cut = 0.5;
#endif
uniform sampler2D normal_texture : hint_normal, filter_linear_mipmap_anisotropic, repeat_enable;
uniform bool use_normal_map = false;
uniform float roughness = 0.9;
// Recolour: use the texture only for its light and dark, and colour by a root-to-tip gradient (palette-driven grass,
// bushes whose pack texture is the wrong colour).
uniform bool recolor = false;
uniform vec3 root_color : source_color = vec3(0.3, 0.45, 0.15);
uniform vec3 tip_color : source_color = vec3(0.7, 0.85, 0.4);

uniform vec2 draw_window = vec2(0.0, 1e9); // camera distance band in which instances draw, metres (see version_top_down)
// Distance versions are picked by a distance shortened when looking down (foliage_view_distance), so tilting an orbit
// camera up over the trees in front keeps them detailed. FoliageMeshes.VersionTopDown sets it; the instancer's chunk
// ranges allow for it.
uniform float version_top_down = 1.0;
// Meshes with distance versions (lightBeyond): past x metres leaf cards (CUSTOM0: card centre, rank) shrink away one after
// another, highest rank first, down to a share y of them, while those left grow to cover for them. 0: every card stays.
uniform vec2 card_thin = vec2(0.0);
// Between these distances the cut-out of leaf cards fills in, pixel by pixel, while the cards shrink to cover what the
// leaves on them did: the farthest version draws them solid, with no alpha test, and starts where this ends.
uniform vec2 card_solid = vec2(1e6, 2e6);
const float SOLID_SIZE = 0.8;
group_uniforms model_wind;
uniform float sway = 0.2; // metres at model_height
uniform float model_height = 5.0;
uniform float flutter = 0.0; // leaves: extra small motion in metres
uniform float sway_speed = 1.0; // big, heavy models (trees) move slower than grass in the same wind
group_uniforms leaves;
uniform float leaf_normals : hint_range(0.0, 1.0) = 0.0; // bend normals outward from the canopy centre
uniform float canopy_height = 3.5;
// Darker deep inside and under the canopy, so trees keep their volume without casting realtime shadows on themselves.
uniform float canopy_ao : hint_range(0.0, 1.0) = 0.0;
group_uniforms lighting;
uniform bool receive_bake = false; // sit in the baked decor shadow (ground cover, bushes)
uniform float wrap = 0.4;
// Leaves are lit in soft bands (lit, half, shade) mixed with the smooth gradient by this much: painterly, not mushy.
uniform float bands : hint_range(0.0, 1.0) = 0.6;
// ± brightness per clump of leaves (cards near each other share it), so clusters separate even in flat light.
uniform float clump_variation : hint_range(0.0, 0.5) = 0.14;
uniform float clump_size = 0.6; // metres, in model units
#ifdef FOLIAGE_CUTOUT
// Keeps cut-out leaves from thinning away in the smaller mip levels, so distant canopies keep a leafy silhouette
// instead of melting into a blob.
uniform float mip_alpha : hint_range(0.0, 1.0) = 0.3;
#endif
uniform float backlight = 0.25;
group_uniforms;

varying float v_height;
varying float v_bake;
varying float l_bake;
varying float l_leaf;
varying float v_clump;
varying float l_bands;
varying flat float v_solid; // share of a leaf card's cut-out filled in
varying flat float v_shown; // share of the pixels drawn, for a plant dissolving in

void vertex() {
	vec3 origin = MODEL_MATRIX[3].xyz;
	vec3 eye = CAMERA_POSITION_WORLD + eye_shift;
	float d = distance(origin, eye);
	float keep = foliage_keep(foliage_distance(origin, eye), d);
	float dv = foliage_view_distance(origin, eye, version_top_down);
	vec3 rest = VERTEX;
	v_solid = smoothstep(card_solid.x, card_solid.y, dv);
	if (card_thin.x > 0.0) {
		// as FoliageMeshes.CardsLeft; a card goes over a fifth of its share, so at any distance only a few are changing
		float left = clamp(card_thin.x / max(dv, 0.01), card_thin.y, 1.0);
		VERTEX = CUSTOM0.xyz + (VERTEX - CUSTOM0.xyz) * pow(left, -0.4) * mix(1.0, SOLID_SIZE, v_solid)
			* clamp((1.2 * left - CUSTOM0.w) / (0.2 * left), 0.0, 1.0);
	}
	// draw_window: the instance collapses to a point outside its distance band (the versions of a mesh with lightBeyond
	// share one instance list and each draw their own band)
	float grow = foliage_grow(keep, origin);
	v_shown = dissolve ? grow : 1.0;
	VERTEX *= (dissolve ? step(1e-4, grow) : grow) * foliage_spread(keep) * step(draw_window.x, dv) * step(dv, draw_window.y);

	// clump id from the rest position, before the distance sizes and wind, so it never flickers
	v_clump = fract(sin(dot(floor(rest / clump_size), vec3(12.9898, 78.233, 37.719))) * 43758.5453) * 2.0 - 1.0;
	vec3 world = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
	float h = clamp(VERTEX.y / model_height, 0.0, 1.5);
	v_height = clamp(h, 0.0, 1.0);
	float t = TIME * sway_speed;
	vec3 push = foliage_wind(origin, h, sway, TIME, sway_speed);
	push += flutter * h * vec3(sin(t * 2.6 + world.x * 1.3 + world.y * 0.9), sin(t * 2.1 + world.z * 1.2) * 0.5, cos(t * 2.9 + world.z * 1.1));
	VERTEX += foliage_to_local(push, MODEL_MATRIX);

	if (leaf_normals > 0.0)
		NORMAL = normalize(mix(NORMAL, normalize(VERTEX - vec3(0.0, canopy_height, 0.0)), leaf_normals));
	v_bake = receive_bake ? terrain_shadow_at(origin.xz) : 1.0;
}

void fragment() {
	vec4 tex = texture(albedo_texture, UV);
#ifdef FOLIAGE_CUTOUT
	// built-in scissor rather than a manual discard, so Godot can use its alpha-scissor depth and shadow paths
	// scale alpha up in the smaller mips (Golus' trick), so leaf cut-outs keep their coverage at a distance
	float mip = max(textureQueryLod(albedo_texture, UV).y, 0.0);
	ALPHA = clamp(tex.a * (1.0 + mip * mip_alpha), 0.0, 1.0);
	// REF: interleaved gradient noise, Jimenez 2014 (Next Generation Post Processing in Call of Duty: Advanced Warfare)
	float dither = fract(52.9829189 * fract(dot(floor(FRAGCOORD.xy), vec2(0.06711056, 0.00583715))));
	ALPHA = max(ALPHA, step(dither, v_solid * 1.001 - 1e-3)) * step(dither, v_shown * 1.001);
	ALPHA_SCISSOR_THRESHOLD = alpha_cut;
#endif
	vec3 base = tex.rgb * albedo_color.rgb;
	if (recolor) {
		float luma = dot(tex.rgb, vec3(0.299, 0.587, 0.114));
		base = mix(root_color, tip_color, smoothstep(0.0, 1.0, v_height)) * mix(0.8, 1.15, clamp(luma * 2.0, 0.0, 1.0));
	}
	// leaf clumps vary a little in brightness and lean warmer when brighter, like sunlit leaves
	float vary = clump_variation * v_clump * step(0.001, leaf_normals);
	base *= 1.0 + vary;
	base.r *= 1.0 + vary * 0.4;
	ALBEDO = base * COLOR.rgb; // COLOR: the model's vertex colour times the instance tint
	// Godot flips the normal on back faces of double-sided surfaces; undo it, so a leaf card seen from behind keeps
	// its outward canopy normal instead of facing into the tree (that turned the far side of canopies black)
	if (!FRONT_FACING) NORMAL = -NORMAL;
	if (use_normal_map) NORMAL_MAP = texture(normal_texture, UV).rgb;
	ROUGHNESS = roughness;
	SPECULAR = 0.2;
	AO = mix(1.0 - canopy_ao, 1.0, smoothstep(0.35, 1.0, v_height));
	AO_LIGHT_AFFECT = 0.5;
	l_bake = v_bake;
	l_leaf = leaf_normals;
	l_bands = bands * step(0.001, leaf_normals);
}

void light() {
	float shadow = ATTENUATION * (LIGHT_IS_DIRECTIONAL ? l_bake : 1.0);
	float w = wrap * step(0.001, l_leaf);
	float diffuse = clamp((dot(NORMAL, LIGHT) + w) / (1.0 + w), 0.0, 1.0);
	float stepped = 0.25 + 0.4 * smoothstep(0.18, 0.26, diffuse) + 0.35 * smoothstep(0.58, 0.66, diffuse);
	diffuse = mix(diffuse, stepped, l_bands);
	float through = l_leaf * backlight * pow(clamp(dot(-VIEW, LIGHT), 0.0, 1.0), 3.0) * 2.0;
	DIFFUSE_LIGHT += (diffuse + through) * shadow * LIGHT_COLOR / PI;
	// a soft sheen, so bark and rocks are not completely matte
	vec3 half_v = normalize(LIGHT + VIEW);
	SPECULAR_LIGHT += pow(clamp(dot(NORMAL, half_v), 0.0, 1.0), 24.0) * (1.0 - ROUGHNESS) * 0.3 * shadow * LIGHT_COLOR / PI;
}
