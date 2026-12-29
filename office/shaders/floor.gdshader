shader_type spatial;

uniform vec3 tint : source_color = vec3(0.36, 0.39, 0.45);
varying vec3 world;

float hash(vec2 p) {
	return fract(sin(dot(p, vec2(127.1, 311.7))) * 43758.5453);
}

void vertex() {
	world = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
}

void fragment() {
	vec2 tile = floor(world.xz);
	float shade = 0.94 + 0.1 * hash(tile) + 0.05 * (hash(floor(world.xz * 60.0)) - 0.5);
	vec2 seam = abs(fract(world.xz) - 0.5);
	shade *= 1.0 - 0.1 * smoothstep(0.49, 0.5, max(seam.x, seam.y));
	vec3 color = tint * shade;
	ALBEDO = color;
	ROUGHNESS = 0.95;
}
