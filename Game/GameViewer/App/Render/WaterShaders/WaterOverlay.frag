#version 330 core
in vec2 vWorld;
out vec4 oColor;
uniform sampler2D uWaterMask; // R8, raw byte mask: 16=water, 1/2/4/8=N/S/W/E
uniform vec2 uMaskSize;
uniform float uTileSize;
uniform float uTime; // seconds, wrap at 200*pi
uniform int uQuality; // 0=off, 1=medium, 2=high
uniform float uLight; // 0..1
uniform float uRain; // 0..1
uniform float uStorm; // 0..1
void main() {
    vec2 cell=vWorld/uTileSize;
    ivec2 tile=ivec2(floor(cell));
    if(uQuality==0 || any(lessThan(tile,ivec2(0))) || any(greaterThanEqual(tile,ivec2(uMaskSize)))) discard;
    int mask=int(floor(texelFetch(uWaterMask,tile,0).r*255.0+0.5));
    if((mask & 16)==0) discard;
    vec2 p=vWorld;
    float rain=clamp(uRain,0.0,1.0), storm=clamp(uStorm,0.0,1.0);
    float rough=1.0+0.45*rain+0.8*storm;
    float q1=dot(p,vec2(2.1,1.3))+uTime*2.0;
    float q2=dot(p,vec2(-1.4,2.8))-uTime*1.4;
    float w1=sin(q1), w2=sin(q2);
    vec2 slope=rough*(0.065*cos(q1)*vec2(2.1,1.3)+0.045*cos(q2)*vec2(-1.4,2.8));
    vec3 normal=normalize(vec3(-slope,1.0));
    float glint=pow(max(0.0,dot(normal,normalize(vec3(0.22,-0.18,1.0)))),mix(48.0,16.0,max(rain,storm)));
    float ripple=pow(max(0.0,0.5+0.25*(w1+w2)),5.0);
    float caustic=pow(max(0.0,0.5+0.5*sin(w1*2.0+w2*2.0)),8.0);
    vec2 f=fract(cell);
    float edge=1.0;
    if((mask & 1)!=0) edge=min(edge,f.y);
    if((mask & 2)!=0) edge=min(edge,1.0-f.y);
    if((mask & 4)!=0) edge=min(edge,f.x);
    if((mask & 8)!=0) edge=min(edge,1.0-f.x);
    // Distorted shoreline band; no scene/depth texture is sampled.
    float shore=1.0-smoothstep(0.04,0.85,edge);
    float foamEdge=max(0.0,edge+0.018*w2);
    float foam=(1.0-smoothstep(0.025,0.12,foamEdge))*smoothstep(-0.2,0.8,w1);
    // Stylized oblique view, not the actual camera direction.
    vec3 viewDir=normalize(vec3(0.0,-0.85,0.65));
    float fresnel=0.02+0.98*pow(1.0-clamp(dot(normal,viewDir),0.0,1.0),5.0);
    vec3 reflected=reflect(-viewDir,normal);
    float sky=clamp(reflected.z*0.5+0.5,0.0,1.0);
    float light=clamp(uLight,0.0,1.0);
    float a=(0.025+0.10*ripple+0.055*glint+0.10*shore)*light;
    if(uQuality>=2) a+=(0.045*caustic+0.23*foam*(1.0+0.35*storm))*light;
    a=clamp(a,0.0,0.38);
    vec3 tint=mix(vec3(0.30,0.72,0.76),vec3(0.34,0.48,0.53),max(rain,storm)*0.65);
    vec3 shallow=mix(tint,vec3(0.48,0.78,0.66),0.30*shore);
    vec3 skyTint=mix(vec3(0.38,0.55,0.61),vec3(0.72,0.88,0.94),sky);
    skyTint=mix(skyTint,vec3(0.38,0.44,0.49),max(rain,storm)*0.7);
    vec3 surface=mix(shallow,skyTint,clamp(fresnel*light,0.0,0.65));
    vec3 c=mix(surface,vec3(0.86,0.98,0.96),clamp(ripple+foam+0.25*glint,0.0,1.0));
    oColor=vec4(c*a,a); // premultiplied alpha: ONE, ONE_MINUS_SRC_ALPHA
}
