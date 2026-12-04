//***************************************************************************
// MonsterShaders.cs : 몬스터 3D 그림용 GLSL(3.30 core). 뼈대 스키닝은 정점 셰이더에서 한다(관절 행렬 팔레트 uBones).
//   조명은 카메라 공간 기준 고정(왼쪽 위 앞) 하나 + 약한 테두리 빛. 
//   색은 미리 곱한 알파(premultiplied) 로 내보낸다: 몸 안쪽은 알파 1 이고 가장자리는 다중표본 해상으로 반투명이 된다.
//***************************************************************************
namespace GameViewer.App.Forest
{
    internal static class MonsterShaders
    {
        public const int MaxBones = 64;

        public const string Vs = @"#version 330 core
layout(location = 0) in vec3 aPos;
layout(location = 1) in vec3 aNrm;
layout(location = 2) in vec2 aUv;
layout(location = 3) in vec4 aJ;
layout(location = 4) in vec4 aW;
uniform mat4 uBones[64];
uniform mat4 uMvp;
uniform mat4 uRot;
out vec3 vN;
out vec3 vPos;
out vec2 vUv;
void main()
{
    mat4 sk = aW.x * uBones[int(aJ.x + 0.5)] + aW.y * uBones[int(aJ.y + 0.5)] + aW.z * uBones[int(aJ.z + 0.5)] + aW.w * uBones[int(aJ.w + 0.5)];
    vec4 p = sk * vec4(aPos, 1.0);
    vN = mat3(uRot) * (mat3(sk) * aNrm);
    vPos = mat3(uRot) * p.xyz;
    vUv = aUv;
    gl_Position = uMvp * p;
}
";

        /// <summary>판다 펫: 판다 메시(몸 행렬 + 머리 행렬을 정점 가중치로 섞는다)를 몬스터와 같은 조명으로 그린다.</summary>
        public const string PetVs = @"#version 330 core
layout(location = 0) in vec3 aPos;
layout(location = 1) in vec3 aNrm;
layout(location = 2) in vec2 aUv;
layout(location = 3) in float aW;
layout(location = 4) in vec2 aLimb;
uniform vec4 uLimb0;
uniform vec4 uLimb1;
uniform vec4 uLimb2;
uniform vec4 uLimb3;
uniform float uArm;
uniform vec4 uLift;
uniform vec4 uLiftZ;
uniform mat4 uBody;
uniform mat4 uHead;
uniform mat4 uMvp;
uniform mat4 uRot;
out vec3 vN;
out vec2 vUv;
void main()
{
    vec3 q = aPos;
    vec3 nn = aNrm;
    if (aLimb.x > 0.5)
    {
        vec4 L = aLimb.x < 1.5 ? uLimb0 : (aLimb.x < 2.5 ? uLimb1 : (aLimb.x < 3.5 ? uLimb2 : uLimb3));
        vec2 d = aPos.yz - L.xy;
        if (aLimb.x < 2.5) d.x *= uArm;
        float lf = aLimb.x < 1.5 ? uLift.x : (aLimb.x < 2.5 ? uLift.y : (aLimb.x < 3.5 ? uLift.z : uLift.w));
        float lz = aLimb.x < 1.5 ? uLiftZ.x : (aLimb.x < 2.5 ? uLiftZ.y : (aLimb.x < 3.5 ? uLiftZ.z : uLiftZ.w));
        q.yz = mix(aPos.yz, L.xy + vec2(L.z * d.x - L.w * d.y + lf, L.w * d.x + L.z * d.y + lz), aLimb.y);
        vec2 m = vec2(L.z * aNrm.y - L.w * aNrm.z, L.w * aNrm.y + L.z * aNrm.z);
        nn = normalize(mix(aNrm, vec3(aNrm.x, m), aLimb.y));
    }
    vec3 p = mix(q, (uHead * vec4(q, 1.0)).xyz, aW);
    vec3 n = mix(nn, mat3(uHead) * nn, aW);
    vec4 wp = uBody * vec4(p, 1.0);
    vN = mat3(uRot) * (mat3(uBody) * n);
    vUv = aUv;
    gl_Position = uMvp * wp;
}
";

        public const string PetFs = @"#version 330 core
in vec3 vN;
in vec2 vUv;
out vec4 oC;
uniform sampler2D uTex;
uniform vec3 uTint;
uniform float uFlash;
void main()
{
    vec3 n = normalize(vN);
    if (!gl_FrontFacing) n = -n;
    float lam = clamp(dot(n, vec3(-0.43553, 0.72590, 0.53233)), 0.0, 1.0);
    float rim = pow(clamp(1.0 - n.z, 0.0, 1.0), 3.0) * 0.10;
    vec3 albedo = texture(uTex, vUv).rgb * uTint;
    float fill = max(dot(n, normalize(vec3(0.65, 0.25, 0.70))), 0.0);
    vec3 c = albedo * (vec3(0.56, 0.59, 0.64) + vec3(0.52, 0.48, 0.42) * lam + 0.12 * fill + rim * 0.65);
    // Broad, restrained sheen: no artificial white outline on black fur.
    c += albedo * 0.07 * pow(max(dot(n, normalize(vec3(-0.25, 0.42, 1.0))), 0.0), 10.0);
    c = mix(c, vec3(1.0), uFlash * 0.45);
    oC = vec4(min(c, vec3(1.0)), 1.0);
}
";

        public const string Fs = @"#version 330 core
in vec3 vN;
in vec3 vPos;
in vec2 vUv;
out vec4 oC;
uniform sampler2D uTex;
uniform float uFlash;
uniform float uGain;
uniform float uHero;
uniform int uPbr;
uniform float uEnhance;
uniform float uWeaponTier;
uniform int uHasBase;
uniform vec4 uBase;
uniform vec3 uEmissive;
uniform float uMetal;
uniform float uRough;
uniform float uCutoff;
uniform sampler2D uNormalMap, uMrMap, uAoMap, uEmissiveMap;
uniform int uHasNormal, uHasMr, uHasAo, uHasEmissive;
uniform float uNormalScale, uAoStrength;
vec3 mappedNormal(vec3 n)
{
    vec3 px = dFdx(vPos), py = dFdy(vPos);
    vec2 ux = dFdx(vUv), uy = dFdy(vUv);
    float det = ux.x*uy.y-ux.y*uy.x;
    if (abs(det)<1e-10) return n;
    vec3 t = (px*uy.y-py*ux.y)/det;
    vec3 b = (py*ux.x-px*uy.x)/det;
    t -= n*dot(n,t);
    if (dot(t,t)<1e-12 || dot(b,b)<1e-12) return n;
    t = normalize(t);
    b = cross(n,t)*sign(dot(cross(n,t),b));
    vec3 q = texture(uNormalMap,vUv).xyz*2.0-1.0;
    q.xy *= uNormalScale;
    vec3 result = mat3(t,b,n)*q;
    return dot(result,result)>1e-12 ? normalize(result) : n;
}
vec3 linearColor(vec3 c) { return mix(c / 12.92, pow((c + 0.055) / 1.055, vec3(2.4)), step(vec3(0.04045), c)); }
vec3 displayColor(vec3 c) { c = max(c, vec3(0.0)); return mix(c * 12.92, 1.055 * pow(c, vec3(1.0/2.4)) - 0.055, step(vec3(0.0031308), c)); }
vec3 pbr(vec3 n, vec3 base, float metal, float rough, float ao, vec3 emission)
{
    vec3 l = vec3(-0.43553, 0.72590, 0.53233), v = vec3(0,0,1), h = normalize(l+v);
    float nl = max(dot(n,l),0.0), nv = max(dot(n,v),0.001), nh = max(dot(n,h),0.0), vh = max(dot(v,h),0.0);
    float r = clamp(rough,0.045,1.0), a = r*r, a2 = a*a;
    float d = nh*nh*(a2-1.0)+1.0;
    float D = a2 / max(3.14159265*d*d, 0.0000001);
    float k = (r+1.0)*(r+1.0)/8.0;
    float G = nv/(nv*(1.0-k)+k) * nl/(nl*(1.0-k)+k);
    vec3 f0 = mix(vec3(0.04),base,metal);
    vec3 F = f0+(1.0-f0)*pow(1.0-vh,5.0);
    vec3 diffuse = (1.0-F)*(1.0-metal)*base/3.14159265;
    vec3 spec = D*G*F/max(4.0*nv*nl,0.001);
    float sky = clamp(n.y*0.5+0.5,0.0,1.0);
    vec3 ambient = mix(vec3(0.17,0.15,0.13),vec3(0.36,0.42,0.50),sky);
    float fill = max(dot(n,normalize(vec3(0.65,0.25,0.70))),0.0);
    return (diffuse+spec)*nl*vec3(2.4,2.2,1.9)
        + (base*(1.0-metal)*(ambient+0.10*fill)+f0*ambient*0.45)*ao + emission;
}
void main()
{
    vec3 n = normalize(vN);
    float lam = clamp(dot(n, vec3(-0.43553, 0.72590, 0.53233)), 0.0, 1.0);
    float rim = pow(clamp(1.0 - n.z, 0.0, 1.0), 3.0) * 0.10;
    vec3 albedo0 = texture(uTex, vUv).rgb;
    float fill0 = max(dot(n, normalize(vec3(0.65, 0.25, 0.70))), 0.0);
    vec3 c = albedo0 * (vec3(0.57, 0.60, 0.64) + vec3(0.55, 0.51, 0.45)*lam + 0.08*fill0 + rim*0.65) * uGain;
    // Hero material approximation uses a separate restrained sheen.
    if (uHero > 0.5)
    {
        vec3 albedo = albedo0;
        vec3 key = vec3(-0.43553, 0.72590, 0.53233);
        vec3 halfDir = normalize(key + vec3(0.0, 0.0, 1.0));
        float fill = max(dot(n, normalize(vec3(0.65, 0.25, 0.70))), 0.0);
        float sheen = pow(max(dot(n, halfDir), 0.0), 24.0) * lam;
        float lum = dot(albedo, vec3(0.2126, 0.7152, 0.0722));
        float reflectance = mix(0.025, 0.13, smoothstep(0.22, 0.75, lum));
        vec3 lit = albedo * (vec3(0.53, 0.56, 0.62) + vec3(0.64, 0.59, 0.51) * lam + 0.13 * fill);
        lit += vec3(1.0, 0.91, 0.76) * sheen * reflectance;
        lit += albedo * rim * vec3(0.72, 0.85, 1.0);
        c = lit * max(uGain, 0.0);
        // Soft highlight compression, retaining dark texture detail.
        c = mix(c, vec3(0.85) + 0.15 * (1.0 - exp(-max(c - 0.85, vec3(0.0)) / 0.15)), step(vec3(0.85), c));
    }
    if (uPbr != 0)
    {
        vec4 texel = uHasBase != 0 ? texture(uTex,vUv) : vec4(1.0);
        if (uCutoff >= 0.0 && texel.a*uBase.a < uCutoff) discard;
        vec3 pn = gl_FrontFacing ? n : -n;
        if (uHasNormal != 0) pn = mappedNormal(pn);
        vec3 mr = uHasMr != 0 ? texture(uMrMap,vUv).rgb : vec3(1.0);
        float metal = clamp(uMetal*mr.b,0.0,1.0);
        float rough = clamp(uRough*mr.g,0.0,1.0);
        float ao = uHasAo != 0 ? mix(1.0,texture(uAoMap,vUv).r,uAoStrength) : 1.0;
        vec3 emission = uEmissive * (uHasEmissive != 0 ? linearColor(texture(uEmissiveMap,vUv).rgb) : vec3(1.0));
        // Restrained weapon-only emissive rim, no extra draw call.
        float edge = pow(1.0-clamp(pn.z,0.0,1.0),2.0);
        vec3 glow = mix(vec3(0.22,0.48,1.0),vec3(1.0,0.48,0.12),smoothstep(0.35,0.75,uEnhance));
        emission += glow * uEnhance * (0.12+0.45*edge);
        float tier = clamp((uWeaponTier-1.0)/5.0,0.0,1.0);
        vec3 base = linearColor(texel.rgb)*uBase.rgb;
        base = mix(base,base*vec3(1.12,1.02,0.84),tier*0.35);
        rough = mix(rough, max(0.12,rough*0.75),tier);
        c = displayColor(pbr(pn, base, metal, rough, ao, emission)*max(uGain,0.0));
    }
    c = mix(c, vec3(1.0), clamp(uFlash,0.0,1.0) * 0.48);
    oC = vec4(min(c, vec3(1.0)), 1.0);
}
";
    }
}
