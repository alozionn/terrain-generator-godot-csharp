#[compute]
#version 450
// Multiple scattering as a function of height and sun zenith: second order light over the sphere of directions,
// summed to infinite orders as L2 / (1 - f_ms) (Hillaire 2020, 5.5).

layout(local_size_x = 8, local_size_y = 8) in;

#include "sky_params.glslinc"

layout(set = 0, binding = 1) uniform sampler2D transmittance_lut;
layout(set = 0, binding = 2, rgba16f) uniform restrict writeonly image2D out_lut;

vec3 transmittance(float r, float mu) { return textureLod(transmittance_lut, transmittance_uv(r, mu), 0.0).rgb; }

void main() {
	ivec2 p = ivec2(gl_GlobalInvocationID.xy);
	ivec2 size = imageSize(out_lut);
	if (any(greaterThanEqual(p, size))) return;
	vec2 uv = (vec2(p) + 0.5) / vec2(size);
	float cos_sun = uv.x * 2.0 - 1.0;
	float r = R_GROUND + max(uv.y * (R_TOP - R_GROUND), 0.01);
	vec3 o = vec3(0.0, r, 0.0), sun = vec3(sqrt(max(0.0, 1.0 - cos_sun * cos_sun)), cos_sun, 0.0);
	float albedo = P.atmo.z;
	vec3 lum = vec3(0.0), fms = vec3(0.0);
	const int DIRS = 8, STEPS = 20;
	for (int i = 0; i < DIRS * DIRS; i++) {
		float theta = 2.0 * PI * (float(i / DIRS) + 0.5) / float(DIRS);
		float phi = acos(1.0 - 2.0 * (float(i % DIRS) + 0.5) / float(DIRS));
		vec3 d = vec3(cos(theta) * sin(phi), cos(phi), sin(theta) * sin(phi));
		float t_ground = ray_sphere(o, d, R_GROUND), t_top = ray_sphere(o, d, R_TOP);
		float t_max = t_ground > 0.0 ? t_ground : t_top;
		float dt = t_max / float(STEPS);
		vec3 throughput = vec3(1.0), l = vec3(0.0), f = vec3(0.0);
		for (int j = 0; j < STEPS; j++) {
			vec3 x = o + d * (float(j) + 0.5) * dt;
			float rx = length(x);
			Medium m = medium(rx);
			float mu_s = dot(x / rx, sun);
			vec3 sun_t = transmittance(rx, mu_s) * (ray_sphere(x, sun, R_GROUND) < 0.0 ? 1.0 : 0.0);
			vec3 step_t = exp(-m.ext * dt);
			vec3 keep = (1.0 - step_t) / max(m.ext, vec3(1e-7));
			l += throughput * m.scat * sun_t / (4.0 * PI) * keep;
			f += throughput * m.scat * keep;
			throughput *= step_t;
		}
		if (t_ground > 0.0) {
			vec3 x = o + d * t_ground;
			float mu_s = dot(normalize(x), sun);
			l += throughput * transmittance(R_GROUND, mu_s) * max(mu_s, 0.0) * albedo / PI;
		}
		lum += l / float(DIRS * DIRS);
		fms += f / float(DIRS * DIRS);
	}
	imageStore(out_lut, p, vec4(lum / max(1.0 - fms, vec3(1e-3)), 1.0));
}
