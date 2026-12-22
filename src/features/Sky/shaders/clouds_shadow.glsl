#[compute]
#version 450
// The cloud shadow map: for each ground point in a square around the camera, how much sunlight the cloud layer lets
// through along the sun ray. The march reads it for the light shafts, the composite for cloud shadows on the scene.
// Each frame redoes every fourth row (SHADOW_ROWS): clouds change slowly, and interleaved rows leave no seam when the
// map moves with the camera.

layout(local_size_x = 8, local_size_y = 8) in;

#include "sky_params.glslinc"
#include "cloud_density.glslinc"

layout(set = 0, binding = 9, r16f) uniform restrict writeonly image2D out_shadow;

void main() {
	ivec2 p = ivec2(gl_GlobalInvocationID.x, gl_GlobalInvocationID.y * SHADOW_ROWS + int(P.frame.z) % SHADOW_ROWS);
	if (any(greaterThanEqual(p, ivec2(SHADOW_SIZE)))) return;
	vec3 s = P.sun_dir.xyz;
	if (s.y < 0.02) {
		imageStore(out_shadow, p, vec4(1.0));
		return;
	}
	vec2 xz = shadow_centre() + ((vec2(p) + 0.5) / SHADOW_SIZE - 0.5) * SHADOW_EXTENT;
	vec3 g = vec3(xz.x, 0.0, xz.y);
	float base = P.cloud1.x;
	// WHY: the lowest 2.5 km hold most of the shadowing mass; a low sun would otherwise march tens of km
	float t0 = base / s.y, t1 = min(P.cloud1.y, base + 2500.0) / s.y;
	const int STEPS = 24;
	float dt = (t1 - t0) / float(STEPS), od = 0.0;
	for (int i = 0; i < STEPS; i++) {
		vec3 x = g + s * (t0 + dt * (float(i) + 0.5));
		// WHY: without detail the density leaves a thin haze over the whole covered area that the drawn clouds have
		// eroded away; over a long sun path it summed to full shadow everywhere. Taking off most of the erosion
		// amount (the detail noise is about that bright where clouds survive) keeps the shadows to the clouds
		float dd = cloud(x, height_of(x), false).density;
		od += clamp(remap(dd, P.cloud3.x * 0.8, 1.0, 0.0, 1.0), 0.0, 1.0) * dt;
	}
	imageStore(out_shadow, p, vec4(exp(-od * P.cloud0.w)));
}
