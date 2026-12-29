shader_type spatial;

// Blocks of 50 m with roads of 14 m between them. The numbers match City.cs.
uniform vec2 home; // the middle of the block the office is in
const float PITCH = 64.0;
const float CURB = 25.0;

varying vec3 world;

void vertex() {
	world = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
}

float line(float dist, float half_width, float px) {
	return clamp((half_width - dist) / px + 0.5, 0.0, 1.0) * min(1.0, 2.0 * half_width / px);
}

void fragment() {
	vec2 c = mod(world.xz - home + PITCH * 0.5, PITCH) - PITCH * 0.5;
	vec2 a = abs(c);
	float px = max(max(length(dFdx(world.xz)), length(dFdy(world.xz))), 0.001);
	float edge = max(a.x, a.y);

	vec3 pavement = vec3(0.4, 0.39, 0.37);
	vec2 slab = abs(fract(world.xz / 1.5) - 0.5) * 1.5;
	pavement *= 1.0 - 0.18 * line(0.75 - max(slab.x, slab.y), 0.03, px);
	pavement = mix(vec3(0.3, 0.3, 0.29), pavement, smoothstep(21.9, 22.1, edge));

	vec3 road = vec3(0.075, 0.08, 0.09);
	bool down = a.x > CURB; // a road along z
	bool across = a.y > CURB; // a road along x
	if (down != across) {
		float from_middle = PITCH * 0.5 - (down ? a.x : a.y);
		float along = down ? c.y : c.x;
		float dash = mix(step(fract(along / 6.0), 0.5), 0.5, smoothstep(1.0, 4.0, px));
		road = mix(road, vec3(0.62, 0.6, 0.52), dash * line(from_middle, 0.1, px) * step(abs(along), 20.0));
		float stripes = mix(step(fract((down ? world.x : world.z) / 1.4), 0.5), 0.5, smoothstep(0.4, 1.2, px));
		float zebra = step(21.2, abs(along)) * step(abs(along), 24.2);
		road = mix(road, vec3(0.6), 0.85 * zebra * stripes);
	}
	ALBEDO = mix(pavement, road, clamp((edge - CURB) / px + 0.5, 0.0, 1.0));
	ROUGHNESS = 0.95;
	SPECULAR = 0.2;
}
