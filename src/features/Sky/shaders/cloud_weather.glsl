#[compute]
#version 450
// The tiling weather map the clouds are placed by: r coverage, g cloud type, b storm cells, a cirrus.

layout(local_size_x = 8, local_size_y = 8) in;

#include "noise.glslinc"

layout(set = 0, binding = 0, rgba8) uniform restrict writeonly image2D out_weather;

void main() {
	ivec2 p = ivec2(gl_GlobalInvocationID.xy);
	ivec2 size = imageSize(out_weather);
	if (any(greaterThanEqual(p, size))) return;
	vec3 q = vec3((vec2(p) + 0.5) / vec2(size), 0.37);
	// WHY: two scales: fields of cloud and gaps between them, with smaller cells inside
	float cover = perlin_fbm(q, 4.0, 7) * 0.8 + worley(q * 16.0, vec3(16.0, 16.0, 1.0)) * 0.2;
	float type = perlin_fbm(q + 11.3, 2.0, 3);
	// WHY: storms are rare, isolated cells: the peaks of a low frequency Worley field
	float storm = pow(worley(q * 5.0 + vec3(0.0, 0.0, 3.1), vec3(5.0, 5.0, 1.0)), 2.0) * perlin_fbm(q + 5.7, 4.0, 2);
	float cirrus = perlin_fbm(q + 23.1, 6.0, 6);
	imageStore(out_weather, p, vec4(cover, type, clamp(storm * 1.6, 0.0, 1.0), cirrus));
}
