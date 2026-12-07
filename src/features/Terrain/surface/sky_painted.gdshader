// A painted sky for lighting presets with "clouds": a top-to-horizon gradient, flat-shaded cumulus with a hard painted
// edge (lit on the sun's side, shaded underneath), high wispy streaks, and a soft sun. Nothing moves, so the sky and
// the light it sheds are rendered once.
shader_type sky;

uniform vec3 top_color : source_color = vec3(0.2, 0.5, 0.9);
uniform vec3 horizon_color : source_color = vec3(0.7, 0.87, 0.96);
uniform vec3 ground_color : source_color = vec3(0.45, 0.5, 0.35);
uniform sampler2D noise_tex : repeat_enable, filter_linear_mipmap;
uniform float cover : hint_range(0.0, 1.0) = 0.45;
uniform float cloud_scale = 1.0;
uniform float wisps : hint_range(0.0, 1.0) = 0.5;
uniform vec3 cloud_color : source_color = vec3(1.0);
uniform vec3 cloud_shade : source_color = vec3(0.72, 0.8, 0.92);
uniform float sun_glow = 0.35;
uniform float energy = 1.0;

float fbm(vec2 p) {
	return texture(noise_tex, p).r * 0.6 + texture(noise_tex, p * 2.13 + vec2(0.37, 0.11)).r * 0.28 + texture(noise_tex, p * 4.7 + vec2(0.71, 0.53)).r * 0.12;
}

void sky() {
	vec3 dir = normalize(EYEDIR);
	float h = dir.y;
	vec3 col = mix(horizon_color, top_color, pow(clamp(h, 0.0, 1.0), 0.55));
	vec3 sun_dir = LIGHT0_ENABLED ? normalize(LIGHT0_DIRECTION) : vec3(0.0, 1.0, 0.0);
	float toward = max(dot(dir, sun_dir), 0.0);
	// a warm bloom of light round the sun
	col += LIGHT0_COLOR * sun_glow * (pow(toward, 24.0) * 0.6 + pow(toward, 4.0) * 0.18);

	if (h > 0.0) {
		// clouds lie on a flat layer overhead, so they crowd together and flatten toward the horizon
		vec2 uv = dir.xz / (h + 0.12) * 0.11 * cloud_scale;
		float n = fbm(uv);
		float lo = 1.0 - cover;
		float body = smoothstep(lo, lo + 0.05, n);
		// lit where the noise falls away toward the sun (a cloud's sunward edge), shaded on the far side and underneath
		vec2 to_sun = normalize(sun_dir.xz + vec2(1e-4)) * 0.018;
		float lit = clamp((n - fbm(uv + to_sun)) * 9.0 + 0.55, 0.0, 1.0);
		lit = smoothstep(0.25, 0.6, lit) * 0.6 + smoothstep(0.62, 0.8, lit) * 0.4; // two flat tones, not a gradient
		vec3 cloud = mix(cloud_shade, cloud_color, lit);
		cloud = mix(cloud, cloud_color, smoothstep(lo + 0.02, lo + 0.07, n) * (1.0 - smoothstep(lo + 0.07, lo + 0.2, n)) * 0.5); // bright rim
		float haze = smoothstep(0.0, 0.16, h);
		col = mix(col, mix(horizon_color, cloud, 0.55 + 0.45 * haze), body * haze);

		// wisps: the same noise stretched along one direction, thin and faint, high above the cumulus
		vec2 wuv = vec2(dot(dir.xz, vec2(0.8, 0.6)), dot(dir.xz, vec2(-0.6, 0.8))) / (h + 0.3);
		float w = texture(noise_tex, wuv * vec2(0.035, 0.42) + vec2(0.2, 0.6)).r * 0.65 + texture(noise_tex, wuv * vec2(0.09, 1.1)).r * 0.35;
		float streak = smoothstep(0.56, 0.8, w) * wisps * smoothstep(0.05, 0.35, h) * (1.0 - body);
		col = mix(col, cloud_color, streak * 0.75);
	} else {
		col = mix(horizon_color, ground_color, clamp(-h * 5.0, 0.0, 1.0));
	}
	COLOR = col * energy;
}
