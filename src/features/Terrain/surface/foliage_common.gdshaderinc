// Shared by grass.gdshader, foliage.gdshader and the GPU grass field: wind (field.gdshaderinc), distance thinning, and
// the baked decor shadow lookup.

#include "res://src/features/Terrain/surface/terrain_shadow.gdshaderinc"
#include "res://src/features/Terrain/surface/field.gdshaderinc"

group_uniforms distance;
// Added to the camera position for every distance switch: the demo's --pop moves them without moving the picture.
uniform vec3 eye_shift = vec3(0.0);
// Instances thin out with distance instead of shrinking: each has its own random cut-off, so the edge is a soft
// circle around the camera. Between thin.x and thin.y the kept fraction falls to thin_min; survivors grow by
// compensate so the ground stays as covered. Everything is gone between fade.x and fade.y (true distance).
uniform vec2 thin = vec2(1e6, 2e6);
uniform float thin_min : hint_range(0.0, 1.0) = 0.0;
uniform vec2 fade = vec2(1e6, 2e6);
uniform float compensate : hint_range(0.0, 1.0) = 0.0;
// Looking straight down, thinning starts later: the camera sees between instances there, while at a grazing angle
// they overlap and fewer are needed. Distance is scaled by this when looking down, by 1 at the horizon.
uniform float top_down : hint_range(0.2, 1.0) = 0.6;
// Anything that is not grass dissolves in at full size at its own cut-off, and survivors keep their size: a fern or a
// mushroom scaling up out of the ground read as inflating. Grass grows in (and spreads).
uniform bool dissolve = false;
// The distance (shortened looking down) from which impostors take over from the models, see FoliageImpostor.
uniform float impostor_from = 1e8;
group_uniforms;


float foliage_hash(vec2 p) {
	uint h = field_pcg(floatBitsToUint(p.x) + field_pcg(floatBitsToUint(p.y)));
	return float(h >> 8u) / 16777216.0;
}

// Camera distance shortened by `top` (1 at the horizon) when looking down at the point: from above, a camera high up
// still sees things as large as one at ground level a shorter way off.
float foliage_view_distance(vec3 origin, vec3 camera, float top) {
	vec3 to = origin - camera;
	float d = length(to);
	return d * mix(top, 1.0, length(to.xz) / max(d, 1e-3));
}

// Distance for thinning, shortened when looking down at the instance.
float foliage_distance(vec3 origin, vec3 camera) {
	return foliage_view_distance(origin, camera, top_down);
}

// Fraction of instances kept at this distance (before the per-instance cut-off).
float foliage_keep(float effective, float true_distance) {
	return mix(1.0, thin_min, smoothstep(thin.x, thin.y, effective)) * (1.0 - smoothstep(fade.x, fade.y, true_distance));
}

// 0..1 how far one instance has come in, given the kept fraction: its size, or with dissolve the share of its pixels.
// Each takes a sixth of the thinning to come in; cut-offs stop short of 1 by as much, so with nothing thinned all are whole.
float foliage_grow(float keep, vec3 origin) {
	return clamp((keep - foliage_hash(origin.xz) * 5.0 / 6.0) * 6.0, 0.0, 1.0);
}

// 0..1 how much of an instance its impostor draws, the model drawing the other pixels: each tree changes over at its own
// distance, up to 1.25 times impostor_from, over a few metres. FoliageMeshes.Windows allows for it.
float foliage_impostor(vec3 origin, float view_distance) {
	float start = impostor_from * (1.0 + 0.19 * foliage_hash(origin.zx));
	return clamp((view_distance - start) / (0.06 * impostor_from), 0.0, 1.0);
}

// REF: interleaved gradient noise, Jimenez 2014 (Next Generation Post Processing in Call of Duty: Advanced Warfare)
float foliage_dither(vec2 pixel) {
	return fract(52.9829189 * fract(dot(floor(pixel), vec2(0.06711056, 0.00583715))));
}

// A direction as two numbers from 0 to 1 and back, evenly over the whole sphere, so that they can be averaged: in an
// impostor's pictures leaves may face away from the camera too.
// REF: Lambert azimuthal equal-area projection
vec2 foliage_pack(vec3 n) {
	return n.xy / sqrt(max(2.0 + 2.0 * n.z, 1e-4)) * 0.5 + 0.5;
}

vec3 foliage_unpack(vec2 packed) {
	vec2 e = packed * 2.0 - 1.0;
	float l = min(dot(e, e), 1.0);
	return vec3(e * 2.0 * sqrt(1.0 - l), 1.0 - 2.0 * l);
}

// How much a survivor spreads out so the kept ones cover what the dropped ones did (not with dissolve: sizes hold).
float foliage_spread(float keep) {
	return dissolve ? 1.0 : pow(max(keep, 0.05), -0.5 * compensate);
}


// World push → local offset (instance transforms are rotation + uniform scale).
vec3 foliage_to_local(vec3 push, mat4 model) {
	float s2 = dot(model[0].xyz, model[0].xyz);
	return (vec4(push, 0.0) * model).xyz / s2;
}


// World-space wind push of a point at height factor h (0 root .. 1 top), in metres of sway: the gust that is rolling
// over its root (field.gdshaderinc) bends it downwind, at the same moment as the grass around it. pace: how fast it
// springs (1 = grass, about half for a tree).
vec3 foliage_wind(vec3 origin, float h, float sway, float time, float pace) {
	vec2 dir = normalize(wind_direction);
	float gust = field_gust(origin.xz, time);
	// springs back against the wind between gusts, each plant in its own time
	float spring = sin(time * pace * wind_speed * 1.2 + dot(origin.xz, vec2(0.37, 0.61))) * (0.07 + 0.1 * gust);
	float bend = sway * sqrt(field_force()) * (0.3 + 0.7 * gust + spring) * h * h;
	return vec3(dir.x, 0.0, dir.y) * bend;
}

// A grass blade's bend at height h (0 root .. 1 tip), world space: a steady lean in calm air, deeper where a gust is
// passing, plus a slow ripple of its own (seed 0..1 sets its phase). rise: metres of this point above the root; strength: the tip's push in a
// full gust as a share of its height. The blade turns over without stretching, however hard it blows. gust returns the
// gust there, for shading: bent blades show their lighter backs, so a gust passing reads as a bright wave.
vec3 grass_bend(vec3 world, float rise, float h, float strength, float seed, float time, out float gust) {
	vec2 dir = normalize(wind_direction);
	gust = field_gust(world.xz, time);
	// the ripple runs downwind too, neighbours nearly in step
	float flutter = sin(time * wind_speed * 1.5 - dot(world.xz, dir) * 0.9 + seed * 1.5);
	float bend = strength * field_force() * (0.25 + gust * 0.75 + flutter * (0.04 + 0.05 * gust)) * h;
	float upright = 1.0 / sqrt(1.0 + bend * bend);
	return rise * vec3(dir.x * bend * upright, upright - 1.0, dir.y * bend * upright);
}
