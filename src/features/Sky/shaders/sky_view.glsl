#[compute]
#version 450
// Sky radiance for unit sun illuminance from the camera's height, by view zenith and azimuth to the sun
// (Hillaire 2020, 5.3). The sky shader and the clouds' ambient and aerial perspective read it.

layout(local_size_x = 8, local_size_y = 8) in;

#include "sky_params.glslinc"

layout(set = 0, binding = 1) uniform sampler2D transmittance_lut;
layout(set = 0, binding = 2) uniform sampler2D multiscatter_lut;
layout(set = 0, binding = 3, rgba16f) uniform restrict writeonly image2D out_lut;

vec3 transmittance(float r, float mu) { return textureLod(transmittance_lut, transmittance_uv(r, mu), 0.0).rgb; }

vec3 multiscatter(float r, float mu_s) {
	vec2 uv = clamp(vec2(mu_s * 0.5 + 0.5, (r - R_GROUND) / (R_TOP - R_GROUND)), 0.0, 1.0);
	vec2 size = vec2(textureSize(multiscatter_lut, 0));
	return textureLod(multiscatter_lut, (uv * (size - 1.0) + 0.5) / size, 0.0).rgb;
}

// Cornette-Shanks, the usual Mie phase for the sky
float mie_phase(float c, float g) {
	float g2 = g * g;
	return 3.0 / (8.0 * PI) * (1.0 - g2) * (1.0 + c * c) / ((2.0 + g2) * pow(max(1.0 + g2 - 2.0 * g * c, 1e-4), 1.5));
}

void main() {
	ivec2 p = ivec2(gl_GlobalInvocationID.xy);
	ivec2 size = imageSize(out_lut);
	if (any(greaterThanEqual(p, size))) return;
	vec2 uv = (vec2(p) + 0.5) / vec2(size);
	float r = camera_r();
	float beta = acos(clamp(sqrt(max(r * r - R_GROUND * R_GROUND, 0.0)) / r, -1.0, 1.0));
	float zha = PI - beta;
	float view_zenith;
	if (uv.y < 0.5) {
		float c = 1.0 - 2.0 * uv.y;
		view_zenith = zha * (1.0 - c * c);
	} else {
		float c = uv.y * 2.0 - 1.0;
		view_zenith = zha + beta * c * c;
	}
	float light_view = -(uv.x * uv.x * 2.0 - 1.0);
	float vz = cos(view_zenith), vs = sin(view_zenith);
	vec3 d = vec3(vs * light_view, vz, vs * sqrt(max(0.0, 1.0 - light_view * light_view)));
	float sz = clamp(P.sun_dir.y, -1.0, 1.0);
	vec3 sun = vec3(sqrt(max(0.0, 1.0 - sz * sz)), sz, 0.0);
	vec3 o = vec3(0.0, r, 0.0);
	float t_ground = ray_sphere(o, d, R_GROUND), t_top = ray_sphere(o, d, R_TOP);
	float t_max = t_ground > 0.0 ? t_ground : t_top;
	float cos_theta = dot(d, sun);
	float phase_r = rayleigh_phase(cos_theta), phase_m = mie_phase(cos_theta, P.atmo.x);
	const int STEPS = 32;
	vec3 throughput = vec3(1.0), l = vec3(0.0);
	float t_prev = 0.0;
	for (int i = 0; i < STEPS; i++) {
		// WHY: samples bunch up near the camera, where the air is densest
		float s = (float(i) + 0.3) / float(STEPS);
		float t = t_max * s * s;
		float dt = t - t_prev;
		t_prev = t;
		vec3 x = o + d * t;
		float rx = length(x);
		Medium m = medium(rx);
		float mu_s = dot(x / rx, sun);
		vec3 sun_t = transmittance(rx, mu_s) * (ray_sphere(x, sun, R_GROUND) < 0.0 ? 1.0 : 0.0);
		vec3 s_in = sun_t * (m.scat_ray * phase_r + m.scat_mie * phase_m) + multiscatter(rx, mu_s) * m.scat;
		vec3 step_t = exp(-m.ext * dt);
		l += throughput * s_in * (1.0 - step_t) / max(m.ext, vec3(1e-7));
		throughput *= step_t;
	}
	if (t_ground > 0.0) {
		vec3 x = o + d * t_ground;
		float mu_s = dot(normalize(x), sun);
		// WHY: an ocean world: the ground the sky sees past the scene is deep blue sea, not grey rock
		l += throughput * transmittance(R_GROUND, mu_s) * max(mu_s, 0.0) * P.atmo.z * vec3(0.25, 0.5, 0.9) / PI;
	}
	imageStore(out_lut, p, vec4(l, 1.0));
}
