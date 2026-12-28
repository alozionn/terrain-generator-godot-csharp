// Rivers and lakes (inland.gdshader): ripples from a tiling texture instead of the simulated waves. A river is drawn in its
// own course, UV = (metres across, metres along; the water runs towards +V), so ripples, foam and strokes follow every
// bend. A lake is drawn in world xz.

const int KIND_LAKE = 0;
const int KIND_RIVER = 1;
uniform int kind = 1; // Core.Inland.WaterKind, set by InlandWater
uniform sampler2D ripple_normal : filter_linear_mipmap_anisotropic, repeat_enable;

group_uniforms flow;
uniform float flow_speed : hint_range(0.0, 8.0, 0.05) = 0.55; // metres a second (a lake drifts with a third of it)
uniform float ripple_size : hint_range(0.2, 20.0, 0.1) = 2.6; // metres one ripple tile covers
uniform float ripple_strength : hint_range(0.0, 2.0, 0.01) = 0.22;
// White water where the surface itself runs downhill: from half of this slope (metres down per metre along) to all of it.
uniform float rapids_slope : hint_range(0.02, 2.0, 0.01) = 0.35;
group_uniforms;

varying vec2 v_tilt; // slope of the mesh itself (dy/dx, dy/dz)

// The course's axes in world xz: columns across and along.
mat2 course_axes(vec3 world, vec2 course) {
	if (kind == KIND_LAKE) return mat2(1.0);
	vec2 px = dFdx(world.xz), py = dFdy(world.xz), cx = dFdx(course), cy = dFdy(course);
	float area = px.x * py.y - px.y * py.x;
	vec2 along = (vec2(py.y, -py.x) * cx.y + vec2(-px.y, px.x) * cy.y) * sign(area);
	vec2 across = (vec2(py.y, -py.x) * cx.x + vec2(-px.y, px.x) * cy.x) * sign(area);
	along /= max(length(along), 1e-9);
	across -= along * dot(across, along);
	return mat2(across / max(length(across), 1e-9), along);
}

// Where the course's pattern has drifted to by now.
vec2 course_drift(float share) {
	return kind == KIND_LAKE ? vec2(0.55, 0.83) * TIME * flow_speed * share / 3.0 : vec2(0.0, TIME * flow_speed * share);
}

vec2 ripple_layer(vec2 at) {
	vec3 n = texture(ripple_normal, at / ripple_size).xyz * 2.0 - 1.0;
	return n.xy / max(n.z, 0.2);
}

// Two layers at different sizes and speeds, so no pattern is seen to repeat or slide as one sheet.
vec2 inland_ripples(vec2 course) {
	vec2 stretch = kind == KIND_RIVER ? vec2(1.0, 0.55) : vec2(1.0);
	vec2 a = ripple_layer((course - course_drift(1.0)) * stretch) * stretch;
	mat2 turn = mat2(vec2(0.8, 0.6), vec2(-0.6, 0.8));
	vec2 drift = kind == KIND_LAKE ? -course_drift(0.7) : course_drift(1.35);
	vec2 b = (ripple_layer(turn * ((course - drift) * stretch) * 0.43) * turn) * stretch;
	return (a + b) * ripple_strength;
}
