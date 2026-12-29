shader_type spatial;
render_mode unshaded, shadows_disabled, cull_disabled, depth_draw_never;

// Shown while building: tiles of a metre for floors and walls, and fainter half-metre cells for furniture.
varying vec3 world;

void vertex() {
	world = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
}

float lines(vec2 p) {
	vec2 edge = abs(fract(p - 0.5) - 0.5) / max(fwidth(p), vec2(0.0001));
	return 1.0 - min(min(edge.x, edge.y), 1.0);
}

void fragment() {
	ALBEDO = vec3(0.8, 0.92, 1.0);
	ALPHA = max(0.42 * lines(world.xz), 0.16 * lines(world.xz * 2.0));
}
