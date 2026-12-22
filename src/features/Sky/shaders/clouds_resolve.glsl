#[compute]
#version 450
// Temporal accumulation of the half-resolution clouds: last frame's result, reprojected through the clouds' mean
// distance and clipped to this frame's neighbourhood, takes in a tenth of the new (jittered) march.

layout(local_size_x = 8, local_size_y = 8) in;

#include "sky_params.glslinc"

layout(set = 0, binding = 1, rgba16f) uniform restrict readonly image2D cur_color;
layout(set = 0, binding = 2, rg32f) uniform restrict readonly image2D cur_dist;
layout(set = 0, binding = 3) uniform sampler2D history;
layout(set = 0, binding = 4, rgba16f) uniform restrict writeonly image2D out_history;

// WHY: bright silver linings next to dark cloud made the neighbourhood statistics swing from frame to frame and the
// edges flicker; clipping and blending in a range-compressed space (Karis 2014) keeps one bright sample from ruling.
// The luminance is taken as abs() because the light shafts are negative light.
vec4 compress(vec4 c) { return vec4(c.rgb / (1.0 + abs(dot(c.rgb, vec3(0.2126, 0.7152, 0.0722)))), c.a); }
vec4 expand(vec4 c) { return vec4(c.rgb / max(1.0 - abs(dot(c.rgb, vec3(0.2126, 0.7152, 0.0722))), 1e-4), c.a); }

void main() {
	ivec2 p = ivec2(gl_GlobalInvocationID.xy);
	ivec2 size = imageSize(out_history);
	if (any(greaterThanEqual(p, size))) return;
	vec4 cur = imageLoad(cur_color, p);
	vec4 result = cur;
	if (P.frame.w > 0.5) {
		vec2 uv = (vec2(p) + 0.5) / vec2(size);
		vec3 world = P.cam_pos.xyz + ray_dir(uv) * imageLoad(cur_dist, p).g;
		vec4 clip = P.prev_view_proj * vec4(world, 1.0);
		vec2 prev = clip.xy / clip.w * 0.5 + 0.5;
		if (clip.w > 0.0 && all(greaterThanEqual(prev, vec2(0.0))) && all(lessThanEqual(prev, vec2(1.0)))) {
			// WHY: variance clipping keeps history that agrees with what the jittered march sees round here
			vec4 m1 = vec4(0.0), m2 = vec4(0.0);
			for (int y = -1; y <= 1; y++)
			for (int x = -1; x <= 1; x++) {
				vec4 c = compress(imageLoad(cur_color, clamp(p + ivec2(x, y), ivec2(0), size - 1)));
				m1 += c;
				m2 += c * c;
			}
			m1 /= 9.0;
			vec4 sigma = sqrt(max(m2 / 9.0 - m1 * m1, vec4(0.0)));
			// WHY: the box comes from this frame's jittered samples, so it jumps every frame; held still, the
			// history is trusted with a wide box, and only on-screen motion (where history goes stale) tightens it
			float motion = length((prev - uv) * vec2(size));
			float gamma = mix(4.0, 1.25, clamp(motion * 0.5, 0.0, 1.0));
			vec4 hist = clamp(compress(textureLod(history, prev, 0.0)), m1 - sigma * gamma, m1 + sigma * gamma);
			result = expand(mix(hist, compress(cur), 0.04));
		}
	}
	imageStore(out_history, p, result);
}
