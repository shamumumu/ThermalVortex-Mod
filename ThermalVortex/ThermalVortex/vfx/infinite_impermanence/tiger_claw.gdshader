shader_type canvas_item;
render_mode unshaded;
uniform float reach;
uniform float broken;
void fragment(){
	vec4 c=texture(TEXTURE,UV);
	float r=length(vec2((UV.x-.20)*1.9,(UV.y-.6)*.47));
	float n=sin(UV.y*38.)*.013+sin(UV.y*19.)*.06;
	float start=smoothstep(0.,.12,reach);
	float wash=1.-smoothstep(.54,.73,UV.x+n);
	float cut=1.-smoothstep(.67,.78,r+n);
	float disappear=smoothstep(broken-.08,broken+.06,UV.x+.11+n);
	c.a*=wash*cut*start*disappear;
	c.rgb=mix(c.rgb,vec3(.91,.87,.70),.87*(1.-smoothstep(broken+.046,broken+.14,UV.x+.1+n)));
	COLOR=c;
}
