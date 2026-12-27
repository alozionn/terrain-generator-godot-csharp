// Water lighting: Atlas rough-surface Fresnel, height-correlated Smith GGX, Atlas subsurface scatter, horizon clamp.

const float PI_W = 3.14159265358979;
const float WATER_F0 = 0.02;

// Rough-surface Fresnel (Atlas, GDC 2019): drops the grazing peak as the surface gets rougher.
float fresnel_rough(float cos_theta, float alpha) {
	float c = clamp(1.0 - cos_theta, 0.0, 1.0);
	return WATER_F0 + (1.0 - WATER_F0) * pow(c, 5.0 * exp(-2.69 * alpha)) / (1.0 + 22.7 * pow(alpha, 1.5));
}

float smith_lambda(float cos_theta, float alpha) {
	float c2 = max(cos_theta * cos_theta, 1e-4);
	return (-1.0 + sqrt(1.0 + alpha * alpha * (1.0 / c2 - 1.0))) * 0.5;
}

float ggx_d(float n_dot_h, float alpha) {
	float a2 = alpha * alpha;
	float d = n_dot_h * n_dot_h * (a2 - 1.0) + 1.0;
	return a2 / (PI_W * d * d);
}

// No black facets: reflected view rays that dip towards or below the horizon are eased up to stay above min_y (a smooth
// maximum, softness wide). A hard clamp gave every such pixel the same reflection: flat patches with a contour line.
// Rays well above the horizon keep their normal. Returns the normal that reflects the view ray there (the half vector); dip: how far below min_y the ray pointed.
vec3 horizon_lift(vec3 n, vec3 v, float min_y, float softness, out float dip) {
	vec3 r = reflect(-v, n);
	float x = r.y - min_y;
	dip = max(-x, 0.0);
	if (r.y >= 0.6) return n;
	float y = min_y + 0.5 * (x + sqrt(x * x + 4.0 * softness * softness));
	y = mix(y, r.y, smoothstep(0.2, 0.6, r.y));
	vec2 flat_dir = r.xz / max(length(r.xz), 1e-5);
	float c = sqrt(max(1.0 - y * y, 0.0));
	return normalize(v + vec3(flat_dir.x * c, y, flat_dir.y * c));
}
