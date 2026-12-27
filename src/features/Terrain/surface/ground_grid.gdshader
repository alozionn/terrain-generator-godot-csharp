shader_type spatial;

// WHY: plain clay with a grid laid straight down over it, so only the land's shape shows: lines bend and bunch up with it
uniform vec3 clay : source_color = vec3(0.60, 0.58, 0.55);
uniform vec3 ink : source_color = vec3(0.10, 0.12, 0.16);
uniform float step_m = 1.0;
uniform int major = 10;

varying vec3 at;

// REF: https://bgolus.medium.com/the-best-darn-grid-shader-yet-727f9278b9d8 (lines keep their share of the area when thinner than a pixel)
float lines(vec2 p, float width) {
	vec2 pixel = max(fwidth(p), vec2(1e-5));
	vec2 drawn = clamp(vec2(width), pixel, vec2(0.5));
	vec2 off = abs(fract(p - 0.5) - 0.5);
	vec2 line = smoothstep(drawn + pixel, drawn - pixel, off * 2.0) * clamp(width / drawn, 0.0, 1.0);
	line = mix(line, vec2(width), clamp(pixel * 2.0 - 1.0, 0.0, 1.0));
	return mix(line.x, 1.0, line.y);
}

void vertex() {
	at = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
}

void fragment() {
	float fine = lines(at.xz / step_m, 0.05) * 0.55;
	float coarse = lines(at.xz / (step_m * float(major)), 0.014);
	ALBEDO = mix(clay, ink, max(fine, coarse));
	ROUGHNESS = 1.0;
	SPECULAR = 0.0;
}
