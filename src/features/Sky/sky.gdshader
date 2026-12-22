shader_type sky;
// The volumetric sky's background and light: the atmosphere from the sky-view LUT (SkyEffect), the sun's disc (or
// the moon's, when the preset's light is the moon), a ringed planet and stars. The clouds are laid over it by the compositor; the radiance cubemap (ambient light,
// reflections) sees the sky without them.
// REF: LUT parametrisations as in shaders/sky_params.glslinc (Hillaire 2020); keep the two in step.

uniform sampler2D sky_view : filter_linear, repeat_disable;
uniform sampler2D transmittance_lut : filter_linear, repeat_disable;
uniform vec3 sun_dir = vec3(0.0, 1.0, 0.0);
uniform float sun_intensity = 14.0;
uniform float sun_disk_cos = 0.99995;
uniform vec3 night_color = vec3(0.004, 0.008, 0.02);
uniform float stars = 1.0;
// WHY: a moonlit night is the daylight sky, dimmed: the light (sun_dir, sun_intensity) is the moon, drawn as one
uniform bool moon = false;
uniform vec3 sky_tint = vec3(1.0);
uniform vec4 planet = vec4(0.0, 0.5, -0.86, 0.15); // direction, angular radius (rad)
uniform vec4 planet_ring = vec4(1.35, 2.4, 0.7, 1.0); // inner, outer (planet radii), opacity, brightness
uniform vec3 planet_axis = vec3(0.3, 0.94, 0.15);
// WHY: only there so a change of camera height re-renders the radiance cubemap
uniform float camera_height = 0.0;

const float R_GROUND = 6360.0;
const float R_TOP = 6460.0;

vec2 transmittance_uv(float r, float mu) {
	float H = sqrt(R_TOP * R_TOP - R_GROUND * R_GROUND);
	float rho = sqrt(max(0.0, r * r - R_GROUND * R_GROUND));
	float disc = r * r * (mu * mu - 1.0) + R_TOP * R_TOP;
	float d = max(0.0, -r * mu + sqrt(max(disc, 0.0)));
	float d_min = R_TOP - r, d_max = rho + H;
	return vec2((d - d_min) / max(d_max - d_min, 1e-4), rho / H);
}

vec2 skyview_uv(vec3 d, vec3 sun, float r) {
	float vhor = sqrt(max(r * r - R_GROUND * R_GROUND, 0.0));
	float beta = acos(clamp(vhor / r, -1.0, 1.0));
	float zha = PI - beta;
	float ang = acos(clamp(d.y, -1.0, 1.0));
	float v = ang < zha ? (1.0 - sqrt(max(1.0 - ang / zha, 0.0))) * 0.5
		: sqrt(max((ang - zha) / beta, 0.0)) * 0.5 + 0.5;
	float ld = length(d.xz), ls = length(sun.xz);
	float lc = ld > 1e-4 && ls > 1e-4 ? dot(d.xz / ld, sun.xz / ls) : 1.0;
	return vec2(sqrt(clamp(-lc * 0.5 + 0.5, 0.0, 1.0)), v);
}

float hash13(vec3 p) {
	p = fract(p * 0.1031);
	p += dot(p, p.zyx + 31.32);
	return fract((p.x + p.y) * p.z);
}

float noise3(vec3 p) {
	vec3 i = floor(p), f = fract(p);
	f = f * f * (3.0 - 2.0 * f);
	return mix(mix(mix(hash13(i), hash13(i + vec3(1, 0, 0)), f.x), mix(hash13(i + vec3(0, 1, 0)), hash13(i + vec3(1, 1, 0)), f.x), f.y),
		mix(mix(hash13(i + vec3(0, 0, 1)), hash13(i + vec3(1, 0, 1)), f.x), mix(hash13(i + vec3(0, 1, 1)), hash13(i + vec3(1, 1, 1)), f.x), f.y), f.z);
}

// The planet as seen along d: rgb light, a coverage. Banded like a gas giant, lit by the sun, with rings.
vec4 planet_light(vec3 d) {
	vec3 pd = normalize(planet.xyz);
	float s = sin(planet.w);
	vec3 axis = normalize(planet_axis);
	float b = dot(d, pd);
	float disc = b * b - (1.0 - s * s);
	float t_planet = disc > 0.0 && b > 0.0 ? b - sqrt(disc) : 1e9;
	vec4 result = vec4(0.0);
	if (t_planet < 1e8) {
		vec3 n = (d * t_planet - pd) / s;
		float lat = dot(n, axis);
		vec3 tangent = normalize(cross(axis, vec3(0.0, 0.0, 1.0)) + 1e-4);
		float lon = atan(dot(n, cross(axis, tangent)), dot(n, tangent));
		float swirl = noise3(vec3(lon * 3.0, lat * 18.0, 0.0)) * 0.6 + noise3(vec3(lon * 9.0, lat * 40.0, 3.0)) * 0.25;
		float bands = sin(lat * 26.0 + swirl * 3.0) * 0.5 + 0.5;
		vec3 albedo = mix(vec3(0.42, 0.58, 0.74), vec3(0.86, 0.9, 0.94), bands);
		albedo = mix(albedo, vec3(0.62, 0.72, 0.84), smoothstep(0.7, 0.95, abs(lat)));
		float lit = smoothstep(-0.08, 0.35, dot(n, sun_dir));
		float rim = pow(1.0 - max(dot(n, -d), 0.0), 3.0);
		// WHY: a planet's disc is never fully dark in fiction-friendly skies; a faint glow keeps the shape at night
		result = vec4(albedo * (lit * 0.9 + 0.04) + vec3(0.5, 0.7, 1.0) * rim * (lit * 0.8 + 0.05), 1.0);
	}
	float dn = dot(d, axis);
	if (abs(dn) > 1e-4) {
		float t_ring = dot(pd, axis) / dn;
		vec3 q = d * t_ring - pd;
		float rr = length(q) / s;
		if (t_ring > 0.0 && rr > planet_ring.x && rr < planet_ring.y && t_ring < t_planet) {
			float u = (rr - planet_ring.x) / (planet_ring.y - planet_ring.x);
			// WHY: many fine ringlets of uneven density, not a few regular stripes
			float density = 0.45 + 0.35 * noise3(vec3(rr * 60.0, 0.0, 0.0)) + 0.2 * noise3(vec3(rr * 260.0, 5.0, 0.0));
			density *= smoothstep(0.0, 0.05, u) * smoothstep(1.0, 0.85, u) * (1.0 - 0.85 * smoothstep(0.035, 0.0, abs(u - 0.62)));
			// WHY: the planet's shadow falls across the rings
			vec3 to_planet = -q;
			float bs = dot(to_planet, sun_dir);
			float shadow = bs > 0.0 && length(to_planet - sun_dir * bs) < s ? 0.15 : 1.0;
			float a = clamp(density * planet_ring.z, 0.0, 1.0);
			vec3 ring = vec3(0.85, 0.88, 0.92) * (0.35 + 0.65 * abs(dot(axis, sun_dir))) * shadow;
			result = vec4(mix(result.rgb, ring, a), max(result.a, a));
		}
	}
	return result;
}

// The moon's disc at x across it (0 centre, 1 limb), n its surface normal: full, with dark seas and craters.
vec3 moon_surface(vec3 n, float x) {
	float seas = smoothstep(0.45, 0.7, noise3(n * 2.2 + 4.0) * 0.7 + noise3(n * 5.0) * 0.3);
	float craters = noise3(n * 14.0) * 0.6 + noise3(n * 31.0) * 0.4;
	float albedo = mix(0.95, 0.45, seas) * mix(0.75, 1.05, craters);
	return vec3(0.98, 0.97, 0.93) * albedo * (1.0 - 0.25 * x * x);
}

vec3 star_field(vec3 d) {
	vec3 g = d * 260.0;
	vec3 id = floor(g);
	float h = hash13(id);
	if (h < 0.986) return vec3(0.0);
	vec3 center = vec3(hash13(id + 7.1), hash13(id + 3.7), hash13(id + 1.3)) * 0.6 + 0.2;
	float r = length(fract(g) - center);
	float twinkle = 0.75 + 0.25 * sin(TIME * (2.0 + h * 9.0) + h * 80.0);
	float mag = pow((h - 0.986) / 0.014, 4.0);
	vec3 tint = mix(vec3(0.75, 0.85, 1.0), vec3(1.0, 0.85, 0.7), hash13(id + 9.9));
	return tint * smoothstep(0.12, 0.0, r) * (1.0 + 12.0 * mag) * twinkle;
}

void sky() {
	vec3 d = EYEDIR;
	float r = R_GROUND + clamp(POSITION.y * 0.001, 0.002, R_TOP - R_GROUND - 0.01);
	float horizon = -sqrt(max(0.0, 1.0 - (R_GROUND * R_GROUND) / (r * r)));
	vec3 sky = texture(sky_view, skyview_uv(d, sun_dir, r)).rgb * sun_intensity * sky_tint;
	// WHY: below the horizon the sky is only seen past the end of the scene. Just under the horizon the planet's
	// ground drew a dark band there, so it fades in from the horizon haze over about 3 degrees; looking down from
	// altitude it is the atmosphere's sea, not haze (all haze turned everything past the mesh white). Not in the
	// cubemap: reflections stay deep
	if (!AT_CUBEMAP_PASS && d.y < horizon + 0.003) {
		float hy = horizon + 0.003;
		vec2 az = length(d.xz) > 1e-5 ? normalize(d.xz) : vec2(1.0, 0.0);
		vec3 dv = vec3(az.x * sqrt(1.0 - hy * hy), hy, az.y * sqrt(1.0 - hy * hy));
		vec3 haze = texture(sky_view, skyview_uv(dv, sun_dir, r)).rgb * sun_intensity * sky_tint;
		sky = mix(haze, sky, smoothstep(0.0, 0.05, hy - d.y));
	}
	vec3 view_t = d.y > horizon ? texture(transmittance_lut, transmittance_uv(r, d.y)).rgb : vec3(0.0);
	vec3 space = vec3(0.0);
	float covered = 0.0;
	if (planet_ring.w > 0.0) {
		vec4 pl = planet_light(d);
		space = pl.rgb * planet_ring.w * sun_intensity * 0.06;
		covered = pl.a;
	}
	if (!AT_CUBEMAP_PASS && stars > 0.0) {
		// WHY: stars only show once the sky has darkened enough
		float sky_lum = dot(sky, vec3(0.2126, 0.7152, 0.0722));
		// WHY: by moonlight the sky is a dim day sky; its brightness per unit of the moon's light decides instead
		float dark = moon ? smoothstep(0.08, 0.01, sky_lum / max(sun_intensity, 1e-3)) : smoothstep(0.3, 0.02, sky_lum);
		space += star_field(d) * stars * (moon ? 0.06 : 0.02) * (1.0 - covered) * dark;
	}
	vec3 color = sky + night_color * (0.6 + 0.4 * max(d.y, 0.0)) + space * view_t;
	// WHY: the disc stays out of the radiance cubemap: lit surfaces already get the sun from the light itself
	float cs = dot(d, sun_dir);
	if (moon) {
		// WHY: a soft halo, the glow of a bright moon through thin air and ice; the atmosphere's own forward
		// scattering around it is too tight to read at night
		float ang = acos(clamp(cs, -1.0, 1.0)), rad = acos(sun_disk_cos);
		color += view_t * sky_tint * sun_intensity * (0.08 * exp(-ang / (rad * 3.0)) + 0.02 * exp(-ang / (rad * 12.0)));
	}
	if (!AT_CUBEMAP_PASS && cs > sun_disk_cos) {
		float x = clamp((1.0 - cs) / (1.0 - sun_disk_cos), 0.0, 1.0);
		if (moon) {
			vec3 side = normalize(cross(sun_dir, abs(sun_dir.y) < 0.99 ? vec3(0.0, 1.0, 0.0) : vec3(1.0, 0.0, 0.0)));
			vec3 up = cross(side, sun_dir);
			vec2 q = vec2(dot(d, side), dot(d, up)) / sqrt(max(1.0 - sun_disk_cos * sun_disk_cos, 1e-8));
			vec3 n = normalize(vec3(q, sqrt(max(1.0 - dot(q, q), 0.0))));
			// WHY: brighter than the sky's own scale (sun_intensity), so the composite treats it as the disc that a
			// passing cloud dims as a whole
			color = mix(color, view_t * moon_surface(n, x) * sun_intensity * 1.1, smoothstep(1.0, 0.96, x));
		} else {
			float limb = 1.0 - 0.5 * (1.0 - sqrt(1.0 - x));
			color += view_t * sun_intensity * 40.0 * limb;
		}
	}
	COLOR = color;
}
