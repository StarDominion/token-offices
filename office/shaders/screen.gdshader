shader_type spatial;
render_mode unshaded, shadows_disabled;

// The console texture has no mipmaps, so average it over the pixel's footprint. Without this the
// text on screens across the room shimmers whenever the camera moves.
uniform sampler2D console : source_color, filter_linear, repeat_disable;
uniform float brightness = 1.0;

void fragment() {
	vec2 dx = dFdx(UV);
	vec2 dy = dFdy(UV);
	vec2 texels = vec2(textureSize(console, 0));
	int nx = clamp(int(ceil(length(dx * texels))), 1, 6);
	int ny = clamp(int(ceil(length(dy * texels))), 1, 6);
	vec3 sum = vec3(0.0);
	for (int i = 0; i < nx; i++) {
		for (int j = 0; j < ny; j++) {
			vec2 o = vec2((float(i) + 0.5) / float(nx) - 0.5, (float(j) + 0.5) / float(ny) - 0.5);
			sum += textureLod(console, UV + dx * o.x + dy * o.y, 0.0).rgb;
		}
	}
	ALBEDO = sum / float(nx * ny) * brightness;
}
