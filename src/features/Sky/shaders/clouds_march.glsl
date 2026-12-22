#[compute]
#version 450
// The cloud raymarch, at half resolution. Writes in-scattered light (rgb) and transmittance (a), and the distances
// the resolve and composite need: where the cloud starts along the ray (r) and its light-weighted mean (g).
// REF: Schneider 2015 (weather map, Perlin-Worley shape eroded by Worley detail, height profiles per cloud type,
// light samples, anvils); Hillaire, "Physically Based Sky, Atmosphere and Cloud Rendering in Frostbite" (2016:
// energy-conserving integration, multiple-scattering octaves); Schneider, "Nubis, Evolved" (2022: in-scatter
// probability from the dimensional profile).

layout(local_size_x = 8, local_size_y = 8) in;

#include "sky_params.glslinc"

layout(set = 0, binding = 1) uniform sampler2D depth_tex;
layout(set = 0, binding = 5) uniform sampler2D skyview_lut;
layout(set = 0, binding = 6) uniform sampler2D transmittance_lut;
layout(set = 0, binding = 7, rgba16f) uniform restrict writeonly image2D out_color;
layout(set = 0, binding = 8, rg32f) uniform restrict writeonly image2D out_dist;
layout(set = 0, binding = 9) uniform sampler2D shadow_map;

const float MAX_DIST = 220000.0;

#include "cloud_density.glslinc"

vec3 transmittance(float r, float mu) { return textureLod(transmittance_lut, transmittance_uv(r, mu), 0.0).rgb; }

vec3 sky_radiance(vec3 d) {
	return textureLod(skyview_lut, skyview_uv(d, P.sun_dir.xyz, camera_r()), 0.0).rgb * P.sun_dir.w;
}

float phase(float c, float scale) {
	return mix(hg_phase(c, P.cloud3.z * scale), hg_phase(c, P.cloud3.w * scale), 0.3);
}

vec3 sun_at(float h) {
	float r = R_GROUND + h * 0.001;
	vec3 t = transmittance(r, P.sun_dir.y);
	// WHY: past sunset the ground's shadow climbs up through the layer
	float horizon = -sqrt(max(0.0, 1.0 - (R_GROUND * R_GROUND) / (r * r)));
	return t * smoothstep(horizon - 0.01, horizon + 0.01, P.sun_dir.y) * P.sun_dir.w;
}

// Optical depth toward the sun: seven samples at growing distances along the sun ray (Schneider 2015).
// WHY: fixed positions, without HZD's random cone offsets or a jittered start: those changed every frame with the
// view jitter, and where a low sun skims under a cloud base the light varied so much that the undersides flickered
float light_depth(vec3 p) {
	const float STEP[7] = float[](40.0, 80.0, 140.0, 240.0, 400.0, 700.0, 1600.0);
	vec3 sun = P.sun_dir.xyz;
	float od = 0.0, t = 0.0;
	for (int i = 0; i < 7; i++) {
		float dt = STEP[i];
		t += dt;
		vec3 q = p + sun * (t - dt * 0.5);
		od += cloud(q, height_of(q), false).density * dt;
	}
	return od * P.cloud0.w;
}

float ign(vec2 p) { return fract(52.9829189 * fract(dot(p, vec2(0.06711056, 0.00583715)))); }

#include "cloud_style.glslinc"

void main() {
	ivec2 p = ivec2(gl_GlobalInvocationID.xy);
	ivec2 size = imageSize(out_color);
	if (any(greaterThanEqual(p, size))) return;
	vec2 uv = (vec2(p) + 0.5) / vec2(size);
	// WHY: march to the farthest of the four full-resolution pixels (reversed depth: the smallest value), so sky
	// next to a silhouette has its clouds; the composite drops them again where the pixel's own geometry is nearer
	ivec2 full = ivec2(P.frame.xy) - 1;
	float depth = 1.0;
	for (int i = 0; i < 4; i++)
		depth = min(depth, texelFetch(depth_tex, clamp(p * 2 + ivec2(i & 1, i >> 1), ivec2(0), full), 0).r);
	float scene = scene_distance(uv, depth);

	vec3 o = P.cam_pos.xyz, d = ray_dir(uv), sun = P.sun_dir.xyz;
	float hc = height_of(o), base = P.cloud1.x, top = P.cloud1.y;
	vec2 g = shell(o, d, 0.0);
	float t_ground = hc > 0.0 && g.x <= g.y && g.x > 0.0 ? g.x : FAR;
	vec2 inner = shell(o, d, base), outer = shell(o, d, top);
	bool inner_ahead = inner.x <= inner.y && inner.x > 0.0;
	float t0 = FAR, t1 = 0.0;
	if (hc < base) {
		t0 = inner.y;
		t1 = outer.y;
	} else if (hc < top) {
		t0 = 0.0;
		t1 = inner_ahead ? min(outer.y, inner.x) : outer.y;
	} else if (outer.x <= outer.y && outer.y > 0.0) {
		t0 = max(outer.x, 0.0);
		t1 = inner_ahead ? inner.x : outer.y;
	}
	float t_solid = min(t_ground, scene);
	t1 = min(t1, min(t_solid, MAX_DIST));
	// WHY: inside the layer a level ray runs through cloud for up to 220 km; past 60 km it is behind nearer cloud or
	// faded by the haze, and the steps spent there went to waste
	if (hc >= base && hc < top) t1 = min(t1, 60000.0);

	float jitter = fract(ign(vec2(p)) + P.frame.z * 0.61803);
	float cos_t = dot(d, sun);
	vec3 amb_top = sky_radiance(vec3(0.0, 1.0, 0.0));
	for (int i = 0; i < 4; i++) {
		float a = float(i) * PI * 0.5;
		amb_top += sky_radiance(vec3(cos(a) * 0.87, 0.5, sin(a) * 0.87));
	}
	amb_top *= 0.2;
	vec3 amb_bottom = sun_at(0.0) * max(sun.y, 0.0) * P.atmo.z / PI * 0.5 + amb_top * 0.25;

	bool styled = P.style0.x > 0.0;
	float lt_sum = 0.0;

	vec3 l = vec3(0.0);
	float trans = 1.0, front = FAR, d_sum = 0.0, w_sum = 0.0;
	if (t1 > t0) {
		float len = t1 - t0;
		// WHY: long grazing paths near the horizon get more steps, or the far clouds band
		int steps = int(mix(P.cloud1.w, P.cloud1.w * 2.0, clamp(len / 40000.0, 0.0, 1.0)));
		// WHY: on long paths the samples bunch up near the camera (t goes from linear toward quadratic), where
		// clouds are big on screen; inside the layer a uniform step would be hundreds of metres right in front of it
		float bunch = clamp(len / 20000.0, 0.0, 1.0);
		float base_dt = len / float(steps);
		float t = t0 + base_dt * max(1.0 - bunch, 0.1) * jitter;
		bool fine = false, resumed = false;
		int empty = 0;
		// WHY: clear air is crossed in coarse steps testing the shape alone (detail only erodes it, so every cloud is
		// found); a hit backs up one step and walks the cloud in half steps. Coarse steps through the
		// fringes hit or missed the thin bright rims from one jittered frame to the next: the edges flickered
		for (int i = 0; i < steps * 3 && t < t1; i++) {
			float dtc = base_dt * max(mix(1.0, 2.0 * sqrt((t - t0) / len), bunch), 0.1);
			vec3 x = o + d * t;
			float h = height_of(x);
			if (!fine) {
				if (cloud(x, h, false).density <= 0.0) {
					t += dtc;
					resumed = false;
					continue;
				}
				fine = true;
				empty = 0;
				// WHY: straight after fine steps ran out the step before was walked already
				if (!resumed) t = max(t - dtc, t0);
				continue;
			}
			// WHY: far clouds are small on screen and need fewer steps; it keeps the step budget for the horizon
			float dt = dtc * mix(0.5, 1.0, clamp(t / 60000.0, 0.0, 1.0));
			float ts = t;
			t += dt;
			Sample s = cloud(x, h, true);
			if (s.density <= 0.002) {
				if (++empty >= 5) fine = !(resumed = true);
				continue;
			}
			empty = 0;
			{
				if (front == FAR) front = ts;
				float ext = s.density * P.cloud0.w;
				float od = light_depth(x);
				// WHY: multiple scattering as octaves of weaker extinction and flatter phase (Hillaire 2016)
				float ms = 0.0, a = 1.0, b = 1.0, c = 1.0;
				for (int k = 0; k < 3; k++) {
					ms += b * phase(cos_t, c) * exp(-od * a);
					a *= 0.25;
					b *= 0.47;
					c *= 0.7;
				}
				// WHY: the density before detail erosion stands in for Nubis's distance-to-edge: thin edges go darker, which
				// outlines each billow (the eroded density drew the detail noise's creases as dark veins); the exponent
				// softens toward the top, where cauliflower edges are brightest
				float depth_p = 0.45 + 0.55 * pow(clamp(s.core * 1.5, 0.0, 1.0), remap01(s.height, 0.3, 0.85, 0.5, 1.5));
				float vert_p = pow(remap01(s.height, 0.07, 0.14, 0.1, 1.0), 0.8);
				float prob = mix(1.0, depth_p * vert_p, P.cloud3.y);
				vec3 amb = mix(amb_bottom, amb_top, clamp(s.height, 0.0, 1.0)) * P.night.w + P.night.rgb;
				// WHY: three octaves lose much of the light thick cloud scatters many times; this gives some back
				vec3 light = sun_at(h) * ms * prob * 2.8 + amb * mix(0.55, 1.0, depth_p) * 0.45;
				float step_t = exp(-ext * dt);
				float absorbed = trans * (1.0 - step_t);
				l += light * absorbed;
				if (styled) {
					// WHY: the sun's reach (style3.w scales the optical depth: lower lets the light in deeper), shaded
					// toward the base (style4.w) and at thin edges (style4.z). A second, deeper and weaker reach
					// (light scattered on into the cloud) follows the cloud's thickness above each point, so the shaded
					// part of a small cloud shows its billows in the middle tone instead of one flat colour
					float lt = max(exp(-od * P.style3.w), 0.3 * exp(-od * P.style3.w * 0.2))
						* mix(1.0 - P.style4.w, 1.0, clamp(s.height * 1.5, 0.0, 1.0))
						* mix(1.0, smoothstep(0.0, 0.6, s.core), P.style4.z);
					// WHY: seen toward the sun, the thin parts glow (style5.w), the painted silver lining of a
					// backlit cloud; without it a cloud in front of the sun was a flat blue shape
					lt = max(lt, P.style5.w * (1.0 - smoothstep(0.0, 0.3, s.core)) * smoothstep(0.2, 1.0, cos_t));
					// WHY: a cloud's base is flat and evenly shadowed, so its light share is one value and the whole
					// underside took one band. Billow-sized cells of the shape noise, moving with the cloud, push the
					// share across the band edges there (style6.x): painted lumps instead of a flat sheet
					if (P.style6.x > 0.0) {
						float cell = textureLod(shape_tex, (x + wind_offset(1.0)) / (P.cloud2.z * 0.35), 0.0).g;
						lt = clamp(lt + P.style6.x * 0.5 * (cell - 0.5) * (1.0 - lt), 0.0, 1.0);
					}
					lt_sum += lt * absorbed;
				}
				d_sum += ts * absorbed;
				w_sum += absorbed;
				trans *= step_t;
				if (trans < 0.01) {
					trans = 0.0;
					break;
				}
			}
		}
	}
	// WHY: the light is averaged along the ray and ramped once per pixel; a colour ramped at every sample blended the
	// bands of the points behind one another into a smooth gradient. The ramp stays smooth here: cut into bands at
	// half resolution, before the temporal pass, a light share near a band's edge flipped between bands with the
	// jitter and cloud tops flickered. The composite cuts the bands
	if (styled && w_sum > 0.0) l = mix(l, style_ramp(lt_sum / w_sum, style_colors()) * w_sum * P.sun_dir.w, P.style0.x);
	// WHY: the edges are sharpened here, on the cumulus alone (style1.w); in the composite it took the cirrus too,
	// thin cover all over, and erased it
	if (styled && P.style1.w > 0.0 && trans < 0.999) {
		float cover = 1.0 - trans, crisp = P.style1.w;
		float cv = mix(cover, smoothstep(0.5 - 0.5 / (1.0 + crisp), 0.5 + 0.5 / (1.0 + crisp), cover), min(crisp, 1.0));
		cv = mix(cover, cv, P.style0.x);
		l *= cv / cover;
		trans = 1.0 - cv;
	}
	float fog = w_sum > 0.0 ? 1.0 - exp(-(d_sum / w_sum) / P.atmo.w) : 1.0;
	if (w_sum > 0.0) {
		// WHY: graded as the sky behind is, or far clouds faded to a paler sky than the one they stand in
		l = mix(l, graded(sky_radiance(d)) * (1.0 - trans), fog);
	}

	// Light shafts: a thin haze under the cloud base, lit only where the shadow map lets the sun through and scattered
	// forward toward the camera. Sun through gaps becomes beams fanning out from behind the clouds, over their dark
	// undersides and the sky; shadowed air between them adds nothing. It is light added on top: darkening the sky's
	// own haze where it was shadowed (the first try) left a dark smudge round a hidden sun instead of rays. Its dimming
	// of what is behind is left out (a few percent). Not over geometry: the scene's own fog covers that.
	if (P.light.x > 0.0 && sun.y > 0.02 && t_solid >= FAR) {
		float t_end = min(front, 30000.0);
		const int SHAFT_STEPS = 16;
		float dts = t_end / float(SHAFT_STEPS), beam = 0.0;
		for (int i = 0; i < SHAFT_STEPS; i++) {
			vec3 x = o + d * (dts * (float(i) + jitter));
			float h = height_of(x);
			if (h > base) break;
			vec2 su = shadow_uv(x);
			beam += mix(1.0, textureLod(shadow_map, su, 0.0).r, shadow_fade(su)) * exp(-h / (MIE_H * 1000.0));
		}
		// WHY: 2e-6 /m at sea level per unit of the setting: beams show against dark cloud, the open sky barely glows
		l += sun_at(0.0) * (beam * dts * 2e-6 * P.light.x) * hg_phase(cos_t, 0.75);
	}

	// High cirrus and cirrocumulus: a thin lit sheet behind the cumulus
	float mean = w_sum > 0.0 ? d_sum / w_sum : FAR;
	float cir_h = P.cirrus.z;
	vec2 cs = shell(o, d, cir_h);
	float tc = hc < cir_h ? cs.y : (cs.x <= cs.y && cs.x > 0.0 ? cs.x : -1.0);
	if (trans > 0.0 && tc > 0.0 && tc < t_solid && tc < 400000.0 && P.cirrus.x + P.cirrus.y > 0.0) {
		vec3 x = o + d * tc;
		vec2 wind = P.cloud2.xy / max(length(P.cloud2.xy), 1e-3);
		vec2 xz = x.xz + P.cloud2.xy * P.cam_pos.w * 1.5;
		vec2 wf = vec2(dot(xz, wind), dot(xz, vec2(-wind.y, wind.x)));
		float tile = P.cloud1.z * 0.6;
		// WHY: cirrus are long fibrous strands along the upper wind: a coarse warp bends them, the band is stretched
		// along the wind, and fine fibres across it give the combed look
		vec2 uvc = wf / 12000.0;
		float warp = textureLod(weather_tex, uvc * 0.25 + 0.13, 0.0).a - 0.5;
		vec2 su = vec2(uvc.x / P.cirrus.w, uvc.y + warp * 0.45);
		float streak = textureLod(weather_tex, su, 0.0).a;
		float fibre = textureLod(weather_tex, vec2(su.x * 2.0, su.y * 4.0 + warp) + 0.31, 0.0).a;
		float band = smoothstep(0.45, 0.8, streak);
		float cir = band * mix(0.5, 1.0, smoothstep(0.3, 0.8, fibre)) * P.cirrus.x;
		float patch_mask = smoothstep(0.5, 0.72, textureLod(weather_tex, xz / (tile * 0.5) + 0.57, 0.0).a);
		// WHY: a single Worley lookup read as a regular grid of dots; warped by the streak field, mixed over two
		// scales and thresholded by a slow noise, the cells clump, stretch and fade like real cirrocumulus
		vec2 cw = xz + vec2(warp, textureLod(weather_tex, uvc * 0.7 + 0.71, 0.0).a - 0.5) * 2500.0;
		float c1 = textureLod(detail_tex, vec3(cw / 1100.0, 0.3), 0.0).g;
		float c2 = textureLod(detail_tex, vec3(cw / 430.0 + 0.5, 0.7), 0.0).r;
		float cth = mix(0.45, 0.75, textureLod(weather_tex, xz / 7000.0 + 0.2, 0.0).a);
		float cc = smoothstep(cth, cth + 0.25, c1 * 0.65 + c2 * 0.35) * patch_mask * mix(0.4, 1.0, band) * P.cirrus.y;
		// WHY: fades out where the sheet is seen so edge-on that the pattern would alias
		float alpha = clamp(cir + cc, 0.0, 1.0) * 0.85 * smoothstep(0.0, 0.05, abs(d.y));
		if (alpha > 0.0) {
			vec3 light = sun_at(cir_h) * phase(cos_t, 0.6) * 2.0 + amb_top * 0.6 + P.night.rgb;
			vec3 lc = mix(light * alpha, sky_radiance(d) * alpha, 1.0 - exp(-tc / (P.atmo.w * 3.0)));
			l += trans * lc;
			mean = w_sum > 0.0 ? mean : tc;
			front = min(front, tc);
			trans *= 1.0 - alpha;
		}
	}
	imageStore(out_color, p, vec4(l, trans));
	imageStore(out_dist, p, vec4(front, min(mean, MAX_DIST * 2.0), 0.0, 0.0));
}
