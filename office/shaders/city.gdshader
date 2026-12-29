shader_type spatial;

// Every building is a unit box drawn many times. INSTANCE_CUSTOM holds its size in metres and, in w,
// the look (0 plain, 1 walls with windows, 2 glass) plus a random fraction.
const float STOREY = 3.3;
const vec3 SKY = vec3(0.42, 0.58, 0.72);

varying vec3 at; // metres from the middle of the base
varying flat vec3 size;
varying flat vec3 face;
varying flat float look;

float hash(vec2 p) {
	return fract(sin(dot(p, vec2(127.1, 311.7))) * 43758.5453);
}

void vertex() {
	size = INSTANCE_CUSTOM.xyz;
	look = INSTANCE_CUSTOM.w;
	at = (VERTEX + vec3(0.0, 0.5, 0.0)) * size;
	face = NORMAL;
}

void fragment() {
	float kind = floor(look);
	float seed = fract(look);
	bool side = abs(face.x) > 0.5;
	float width = side ? size.z : size.x;
	float along = (side ? at.z : at.x) + width * 0.5;
	vec2 cell = vec2(along / width * max(1.0, round(width / 3.0)), at.y / STOREY);
	vec2 blur = max(fwidth(cell), vec2(0.0001));

	vec3 color = COLOR.rgb;
	float rough = 0.9;
	if (kind > 0.5 && face.y > 0.5) {
		// The roof, inside a rim in the colour of the walls.
		vec2 rim = size.xz * 0.5 - abs(at.xz);
		float inside = smoothstep(0.35, 0.45, min(rim.x, rim.y));
		color = mix(color, mix(vec3(0.16, 0.17, 0.18), vec3(0.36, 0.35, 0.33), seed), inside);
	} else if (kind > 0.5) {
		vec2 pane = kind > 1.5 ? vec2(0.47, 0.42) : vec2(0.31, 0.3);
		vec2 cover = clamp((pane - abs(fract(cell) - 0.5)) / blur + 0.5, 0.0, 1.0);
		// Far away, windows are smaller than a pixel: use their average so that they do not shimmer.
		float far = smoothstep(0.35, 1.0, max(blur.x, blur.y));
		float glass = mix(cover.x * cover.y, 4.0 * pane.x * pane.y, far);
		float room = mix(hash(floor(cell) + seed * 97.0 + face.xz * 13.0), 0.5, far);
		vec3 tint = kind > 1.5 ? COLOR.rgb : vec3(0.05, 0.08, 0.11);
		vec3 behind = mix(tint, SKY, 0.1 + 0.3 * room);
		behind = mix(behind, vec3(0.6, 0.56, 0.48), 0.6 * step(0.88, room));
		behind = mix(behind, SKY, 0.6 * pow(1.0 - clamp(dot(NORMAL, VIEW), 0.0, 1.0), 3.0));
		color = mix(kind > 1.5 ? COLOR.rgb * 0.6 : COLOR.rgb, behind, glass);
		rough = mix(0.9, 0.25, glass);
		// Little light reaches the bottom of a street.
		color *= mix(0.7, 1.0, smoothstep(0.0, 14.0, at.y));
	}
	ALBEDO = color;
	ROUGHNESS = rough;
	SPECULAR = 0.3;
}
