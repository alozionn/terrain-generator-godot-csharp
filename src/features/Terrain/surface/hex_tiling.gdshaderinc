// Hex tiling (Mikkelsen 2022, "Practical Real-Time Hex-Tiling"): a texture laid as copies on a hex grid, each turned
// by a random angle about its hex's centre and shifted by a random offset, blended across the triangles between hex
// centres. The repeat no longer lines up into a grid. Three samples instead of one.

// Exact integer hash (PCG). A sin-based hash is not: the same corner is reached from neighbouring triangles, and one
// ulp of a large sin() argument gives it a different copy on each side of a triangle edge (hard seams).
uint hex_pcg(uint x) {
	uint state = x * 747796405u + 2891336453u;
	uint word = ((state >> ((state >> 28u) + 4u)) ^ state) * 277803737u;
	return (word >> 22u) ^ word;
}

vec2 hex_hash(ivec2 p) {
	uint h = hex_pcg(uint(p.x) + hex_pcg(uint(p.y)));
	return vec2(float(h >> 8u), float(hex_pcg(h) >> 8u)) / 16777216.0;
}

// The three hex centres round uv (the corners of the triangle holding it; density: grid cells per texture repeat) and
// their weights, sharpened by contrast so most of a hex shows one copy, summing to 1.
void hex_grid(vec2 uv, float density, float contrast, out ivec2 v1, out ivec2 v2, out ivec2 v3, out vec3 w) {
	vec2 st = uv * 3.46410162 * density;
	vec2 skewed = vec2(st.x - 0.57735027 * st.y, 1.15470054 * st.y);
	ivec2 base = ivec2(floor(skewed));
	vec3 t = vec3(fract(skewed), 0.0);
	t.z = 1.0 - t.x - t.y;
	float s = step(0.0, -t.z);
	float s2 = 2.0 * s - 1.0;
	w = vec3(-t.z * s2, s - t.y * s2, s - t.x * s2);
	v1 = base + ivec2(int(s), int(s));
	v2 = base + ivec2(int(s), 1 - int(s));
	v3 = base + ivec2(1 - int(s), int(s));
	w = pow(max(w, vec3(0.0)), vec3(contrast));
	w /= max(w.x + w.y + w.z, 1e-5);
}

// Where a hex centre's copy samples uv, and its turn (sample gradients turn with it; tangent-space normals turn back
// by its transpose). max_turn in radians.
void hex_copy(vec2 uv, ivec2 vertex, float density, float max_turn, out vec2 p, out mat2 rot) {
	vec2 h = hex_hash(vertex);
	float angle = (h.x * 2.0 - 1.0) * max_turn;
	rot = mat2(vec2(cos(angle), sin(angle)), vec2(-sin(angle), cos(angle)));
	vec2 v = vec2(vertex);
	vec2 centre = vec2(v.x + 0.5 * v.y, 0.866025404 * v.y) / (3.46410162 * density);
	p = rot * (uv - centre) + centre + h;
}
