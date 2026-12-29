shader_type spatial;

// Notes are part of the room, so unlike consoles they are lit by it. As in screen.gdshader, the texture
// has no mipmaps and is averaged over the pixel's footprint.
uniform sampler2D notes : source_color, filter_linear, repeat_disable;

void fragment() {
	vec2 dx = dFdx(UV);
	vec2 dy = dFdy(UV);
	vec2 texels = vec2(textureSize(notes, 0));
	int nx = clamp(int(ceil(length(dx * texels))), 1, 6);
	int ny = clamp(int(ceil(length(dy * texels))), 1, 6);
	vec3 sum = vec3(0.0);
	for (int i = 0; i < nx; i++) {
		for (int j = 0; j < ny; j++) {
			vec2 o = vec2((float(i) + 0.5) / float(nx) - 0.5, (float(j) + 0.5) / float(ny) - 0.5);
			sum += textureLod(notes, UV + dx * o.x + dy * o.y, 0.0).rgb;
		}
	}
	ALBEDO = sum / float(nx * ny);
	ROUGHNESS = 0.7;
	SPECULAR = 0.2;
}
