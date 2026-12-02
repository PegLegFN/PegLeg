shader_type canvas_item;
#include "Includes/ShadowEffect.gdshaderinc"

uniform float inset:hint_range(0,1)=0;
uniform float shade:hint_range(0,1)=0.2;
uniform float shadeAlpha:hint_range(0,1)=0.8;

uniform float base=0.0;
uniform float scalar=2.0;
uniform float power=2.0;

varying vec4 modulate;

void vertex() {
	modulate=COLOR;
}

void fragment() {
	if(inset>0.0)
	{
		vec2 insetUV = (UV-vec2(inset*0.5))/(1.0-inset);
		COLOR = texture(TEXTURE, insetUV)*modulate;
		COLOR.a*=clamp(insetUV.x*100.0,0,1)*clamp(insetUV.y*100.0,0,1);
		COLOR.a*=(1.0-clamp(insetUV.x*100.0-99.0,0,1))*(1.0-clamp(insetUV.y*100.0-99.0,0,1));
	}
	COLOR=AddShadowCustom(COLOR, UV, shade, shadeAlpha, base, scalar, power);
}
