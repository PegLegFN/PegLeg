shader_type canvas_item;
#include "Includes/AdaptToAspect.gdshaderinc"
#include "Includes/CornerMask.gdshaderinc"

uniform vec2 ControlSize = vec2(100.0, 100.0);
uniform float CornerRadius = 10.0;
uniform vec4 TriCol1 : source_color = vec4(0.5);
uniform vec4 TriCol2 : source_color = vec4(0.5);
uniform vec4 TriCol3 : source_color = vec4(0.5);

varying vec4 modulate;

void vertex() {
	modulate = COLOR;
}

vec4 triangleShift(vec2 baseUV, float time, sampler2D tex)
{
	vec4 shifted = clamp(texture(tex, baseUV-vec2(time,0))*8.0*(1.0-(baseUV.x*1.5)), 0.0, 1.0);
	return clamp(shifted*(1.0-distance(baseUV.x*2.0,0)), 0.0, 1.0);
}

void fragment() {
	//vec2 uv = vec2(1.0-UV.y,1.0-UV.x);
	vec2 adaptedUV = adaptToAspect(ControlSize, vec2(0.5,0.5), 1.0/TEXTURE_PIXEL_SIZE, UV, true)*vec2(1);
	adaptedUV = vec2(1.0-adaptedUV.y,1.0-adaptedUV.x);

	//float dist = (1.0-(distance(UV/vec2(2,1),vec2(0,0.5))));
	
	//COLOR = BGCol * dist;
	COLOR=vec4(0);
	COLOR = mix(COLOR.rgba, TriCol1.rgba, triangleShift(adaptedUV, TIME*0.2, TEXTURE).x*TriCol1.a);
	COLOR = mix(COLOR.rgba, TriCol2.rgba, triangleShift(adaptedUV, TIME*0.4, TEXTURE).y*TriCol2.a);
	COLOR = mix(COLOR.rgba, TriCol3.rgba, triangleShift(adaptedUV, TIME*0.6, TEXTURE).z*TriCol3.a);
}
