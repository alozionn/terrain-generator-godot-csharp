#[compute]
#version 450
// Lays the resolved clouds over the scene at full resolution: scene * transmittance + in-scattered light. Geometry
// nearer than where the clouds start keeps its colour but gets the cloud shadows.

layout(local_size_x = 8, local_size_y = 8) in;

#include "sky_params.glslinc"

layout(set = 0, binding = 1) uniform sampler2D depth_tex;
layout(set = 0, binding = 2) uniform sampler2D clouds;
layout(set = 0, binding = 3, rg32f) uniform restrict readonly image2D cloud_dist;
layout(set = 0, binding = 4, rgba16f) uniform restrict image2D color_image;
layout(set = 0, binding = 5) uniform sampler2D shadow_map;

layout(set = 0, binding = 6) uniform sampler2D skyview_lut;
layout(set = 0, binding = 7) uniform sampler2D transmittance_lut;

#include "cloud_style.glslinc"

// The style's light bands: the march's smooth ramp, temporally resolved, cut into bands (its light share read back
// from its brightness). Without bands, or at amount 0, the clouds are left as they come.
vec4 styled(vec4 c) {
	float cover = 1.0 - c.a;
	if (P.style0.x <= 0.0 || P.style0.y < 1.0 || cover < 1e-3) return c;
	vec3 own = c.rgb / cover;
	StyleColors s = style_colors();
	float t = style_unramp(luma(own) / P.sun_dir.w, s);
	// WHY: the change from the smooth ramp to the banded one is added, so haze and cirrus over the cloud stay
	own = max(own + (style_ramp(style_band(t), s) - style_ramp(t, s)) * P.sun_dir.w * P.style0.x, vec3(0.0));
	return vec4(own * cover, c.a);
}

void main() {
	ivec2 p = ivec2(gl_GlobalInvocationID.xy);
	ivec2 size = imageSize(color_image);
	if (any(greaterThanEqual(p, size))) return;
	vec2 uv = (vec2(p) + 0.5) / vec2(size);
	float dist = scene_distance(uv, texelFetch(depth_tex, p, 0).r);
	ivec2 half_size = imageSize(cloud_dist);
	float front = imageLoad(cloud_dist, min(p / 2, half_size - 1)).r;
	// WHY: a tent over four bilinear taps, not one: the half-res clouds left single dark texels along the edges,
	// speckles the temporal pass could not fully clean
	vec2 o = 0.5 / vec2(textureSize(clouds, 0));
	vec4 c = (textureLod(clouds, uv + vec2(-o.x, -o.y), 0.0) + textureLod(clouds, uv + vec2(o.x, -o.y), 0.0)
		+ textureLod(clouds, uv + vec2(-o.x, o.y), 0.0) + textureLod(clouds, uv + vec2(o.x, o.y), 0.0)) * 0.25;
	vec4 color = imageLoad(color_image, p);
	if (dist < front) {
		// WHY: the shadow darkens the whole pixel, not just its direct sunlight, so it takes a share (light.y)
		if (dist < FAR && P.light.y > 0.0 && P.sun_dir.y > 0.02) {
			vec2 su = shadow_uv(P.cam_pos.xyz + ray_dir(uv) * dist);
			// WHY: a sun a few degrees up casts shadows tens of km long, a dark band on the sea; its direct light is
			// weak by then, so the shadows fade out as it sets
			float k = P.light.y * shadow_fade(su) * smoothstep(0.03, 0.15, P.sun_dir.y);
			color.rgb *= mix(1.0, textureLod(shadow_map, su, 0.0).r, k);
		}
		imageStore(color_image, p, color);
		return;
	}
	if (dist >= FAR && P.style0.x > 0.0) color.rgb = min(saturated(min(color.rgb, vec3(P.sun_dir.w))), vec3(P.sun_dir.w))
		+ max(color.rgb - vec3(P.sun_dir.w), vec3(0.0));
	if (c.a >= 0.999 && dot(c.rgb, c.rgb) < 1e-8) {
		if (dist >= FAR && P.style0.x > 0.0) imageStore(color_image, p, color);
		return;
	}
	c = styled(c);
	// WHY: the sun's disc is hundreds of times brighter than the sky, so even 1% of it left through a cloud's edge
	// clips to white and the cloud cut a hard bite out of it. The part above the sky's brightness takes the clouds'
	// transmittance averaged over about the disc's size instead, so a cloud dims the sun as it passes
	vec3 hot = max(color.rgb - vec3(P.sun_dir.w), vec3(0.0));
	float ta = c.a;
	if (hot != vec3(0.0)) {
		ta = 0.0;
		for (int i = 0; i < 9; i++) {
			vec2 k = vec2(i % 3 - 1, i / 3 - 1) * 6.0 / vec2(size);
			ta += textureLod(clouds, uv + k, 0.0).a / 9.0;
		}
	}
	color.rgb = max((color.rgb - hot) * c.a + hot * ta + c.rgb, vec3(0.0));
	imageStore(color_image, p, color);
}
