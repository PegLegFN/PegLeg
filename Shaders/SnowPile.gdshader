shader_type canvas_item;
#include "Includes/CornerMask.gdshaderinc"

uniform vec2 ControlSize = vec2(100.0, 100.0);

void vertex() {
	
}

void fragment() {
	float noise = COLOR.r;
	COLOR.rgb = vec3(mix(0.5,0.95,UV.y));
	COLOR.a = (UV.y-noise)*10.0;
	COLOR.a *= cornerMask(UV,8,ControlSize);
}
