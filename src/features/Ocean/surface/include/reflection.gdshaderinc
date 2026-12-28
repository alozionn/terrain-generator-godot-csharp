// Screen-space reflections: the scenery already on screen, mirrored in the water. Off (reflections = 0) by default: what is
// off the screen or hidden cannot be mirrored, and the march costs.

group_uniforms reflection;
// 0: only the sky. 1: scenery as real water mirrors it. Above 1: brighter than real, for looks (a lit window at night).
uniform float reflections : hint_range(0.0, 4.0, 0.05) = 0.0;
uniform float reflection_reach : hint_range(1.0, 400.0, 1.0) = FOR_KIND(150.0, 30.0); // metres a mirrored ray is followed
group_uniforms;

const int REFLECTION_STEPS = 20;

// Follows a view-space ray through the depth buffer. rgb: what it hits; a: how much to trust it (0: nothing hit).
vec4 screen_reflection(vec3 from, vec3 dir, mat4 projection, mat4 inv_projection, vec2 pixel, float spread) {
	// Neighbouring pixels start apart by a share (spread) of a step, or the steps show as bands. Ripples hide the grain this
	// leaves around thin things; flat painted water does not.
	float jitter = fract(52.9829189 * fract(dot(pixel, vec2(0.06711056, 0.00583715))));
	float near = 0.0, far = 0.0;
	bool hit = false;
	vec2 uv = vec2(0.0);
	for (int i = 0; i < REFLECTION_STEPS && !hit; i++) {
		near = far;
		float t = (float(i) + 1.0 - spread * jitter) / float(REFLECTION_STEPS);
		far = reflection_reach * t * t; // short steps first: most of what a shore mirrors stands right behind it
		vec3 p = from + dir * far;
		vec4 clip = projection * vec4(p, 1.0);
		if (clip.w <= 0.0) break;
		uv = clip.xy / clip.w * 0.5 + 0.5;
		if (any(lessThan(uv, vec2(0.0))) || any(greaterThan(uv, vec2(1.0)))) break;
		float raw = textureLod(depth_tex, uv, 0.0).r;
		float behind = view_position(uv, raw, inv_projection).z - p.z;
		// Passed behind something, but not so far behind that the ray went round the back of it.
		hit = raw > 1e-6 && behind > 0.0 && behind < 0.4 + 1.5 * (far - near);
	}
	if (!hit) return vec4(0.0);
	for (int i = 0; i < 5; i++) {
		float middle = 0.5 * (near + far);
		vec3 p = from + dir * middle;
		vec4 clip = projection * vec4(p, 1.0);
		uv = clip.xy / clip.w * 0.5 + 0.5;
		if (view_position(uv, textureLod(depth_tex, uv, 0.0).r, inv_projection).z > p.z) far = middle;
		else near = middle;
	}
	// The side that hit: at a silhouette the last middle is on either side of it, pixel by pixel.
	vec4 clip = projection * vec4(from + dir * far, 1.0);
	uv = clip.xy / clip.w * 0.5 + 0.5;
	vec2 edge = smoothstep(vec2(0.0), vec2(0.1), min(uv, 1.0 - uv));
	float trust = edge.x * edge.y * (1.0 - smoothstep(0.7, 1.0, far / reflection_reach));
	// A lamp far brighter than white would break into sparks on the ripples.
	return vec4(min(textureLod(screen_tex, uv, 0.0).rgb, vec3(2.0)), trust);
}
