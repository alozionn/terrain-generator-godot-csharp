#[compute]
#version 450
// The two tiling 3D cloud textures. mode 0, shape (128^3): r Perlin-Worley, gba Worley fBm at rising frequency.
// mode 1, detail (32^3): rgb Worley fBm at rising frequency.

layout(local_size_x = 4, local_size_y = 4, local_size_z = 4) in;

#include "noise.glslinc"

layout(set = 0, binding = 0, rgba8) uniform restrict writeonly image3D out_noise;
layout(push_constant, std430) uniform Push { int mode; int pad0; int pad1; int pad2; } push;

void main() {
	ivec3 p = ivec3(gl_GlobalInvocationID.xyz);
	ivec3 size = imageSize(out_noise);
	if (any(greaterThanEqual(p, size))) return;
	vec3 uvw = (vec3(p) + 0.5) / vec3(size);
	vec4 v;
	if (push.mode == 0) {
		float pfbm = perlin_fbm(uvw, 4.0, 6);
		float wfbm = worley_fbm(uvw, 4.0);
		// Perlin dilated by Worley: billowy, connected blobs
		float pw = clamp(remap(pfbm, wfbm - 1.0, 1.0, 0.0, 1.0), 0.0, 1.0);
		v = vec4(pw, worley_fbm(uvw, 4.0), worley_fbm(uvw, 8.0), worley_fbm(uvw, 16.0));
	} else {
		v = vec4(worley_fbm(uvw, 2.0), worley_fbm(uvw, 4.0), worley_fbm(uvw, 8.0), 1.0);
	}
	imageStore(out_noise, p, v);
}
