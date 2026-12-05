#version 330 core
uniform vec4 uWorldRect;
out vec2 vWorld;
void main(){
 vec2 c=vec2(float(gl_VertexID & 1),float((gl_VertexID >> 1)&1));
 vWorld=uWorldRect.xy+vec2(c.x,1.0-c.y)*uWorldRect.zw;
 gl_Position=vec4(c*2.0-1.0,0.0,1.0);
}