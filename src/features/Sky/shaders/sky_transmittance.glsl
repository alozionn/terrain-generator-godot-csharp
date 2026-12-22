#[compute]
#version 450
// Transmittance from a height toward the top of the atmosphere, per (r, mu) (Hillaire 2020, 5.1).

layout(local_size_x = 8, local_size_y = 8) in;

#include "sky_params.glslinc"

layout(set = 0, binding = 1, rgba16f) uniform restrict writeonly image2D out_lut;

void main() {
	ivec2 p = ivec2(gl_GlobalInvocationID.xy);
	ivec2 size = imageSize(out_lut);
	if (any(greaterThanEqual(p, size))) return;
	float r, mu;
	transmittance_params((vec2(p) + 0.5) / vec2(size), r, mu);
	vec3 o = vec3(0.0, r, 0.0), d = vec3(sqrt(max(0.0, 1.0 - mu * mu)), mu, 0.0);
	float t_max = ray_sphere(o, d, R_TOP);
	const int N = 40;
	float dt = max(t_max, 0.0) / float(N);
	vec3 depth = vec3(0.0);
	for (int i = 0; i < N; i++) depth += medium(length(o + d * (float(i) + 0.5) * dt)).ext * dt;
	imageStore(out_lut, p, vec4(exp(-depth), 1.0));
}
