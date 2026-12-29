shader_type spatial;

// Cars drive themselves along +z and start again at the far end, which is lost in the haze.
// TIME wraps after an hour, which is a whole number of loops at this speed.
uniform float loop_length = 960.0;
const float SPEED = 8.0;

varying float height;

void vertex() {
	height = VERTEX.y;
	VERTEX.z += mod(INSTANCE_CUSTOM.x + TIME * SPEED, loop_length) - loop_length * 0.5;
}

void fragment() {
	bool window = height > 1.02 && height < 1.45;
	ALBEDO = window ? vec3(0.04, 0.05, 0.07) : COLOR.rgb;
	ROUGHNESS = 0.4;
}
