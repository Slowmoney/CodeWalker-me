#include "Shadowmap.hlsli"


struct PS_OUTPUT
{
    float4 Colour : SV_TARGET;
    float Depth : SV_DEPTH;
};

cbuffer PSLightVars : register(b0)
{
    ShaderGlobalLightParams GlobalLights;
    float4x4 ViewProjInv;
    float4 CameraPos;
    uint EnableShadows;
    uint RenderMode; //0=default, 1=normals, 2=tangents, 3=colours, 4=texcoords, 5=diffuse, 6=normalmap, 7=spec, 8=direct
    uint RenderModeIndex;
    uint RenderSamplerCoord;
    uint LightType; //0=directional, 1=Point, 2=Spot, 4=Capsule
    uint IsLOD; //useful or not?
    uint SampleCount;//for MSAA
    float SampleMult;//for MSAA
    uint LookMode; //0=default, 1=the game look ("Как в игре": GameLookDirectional, albedo^2 for the lamps)
    uint LookAoScale; //the game look's AO: 0 = none, else G-buffer px per AO px (LookAOTex)
    float LookAoPower; //the game's AO strength (SSAOPass.Power)
    uint LookPad2;
    float4 LookArtificialIntUp; //the interior artificial ambient (GlobalLights.LightArtificialAmb* is the exterior one)
    float4 LookArtificialIntDown;
    float4 LookDirAmbDir; //xyz: the directional ambient's direction, towards the light
    float4 LookAmbParams; //x: down wrap, y: 1/(1+wrap), z: natural push, w: shadow filter step (see Shadowmap.hlsli)
}

//The game look's fog (LookMode 1), the game's globalFogParams/globalFogColor*: see GameLookParams.ComputeFog
cbuffer GameLookFogVars : register(b3)
{
    float4 FogParams0; //x: start
    float4 FogParams1; //x: -haze density, y: haze alpha, z: near-to-far colour rate, w: -density at the camera's height
    float4 FogParams2; //x: haze start, y: fog alpha, z: height falloff
    float4 FogMoon; //xyz: towards the moon, w: pow
    float4 FogSun; //xyz: towards the sun, w: pow
    float4 FogColour; //rgb: towards the sun, w: haze r
    float4 FogColourE; //rgb: away from the sun, w: haze g
    float4 FogColourN; //rgb: close by, w: haze b
    float4 FogColourMoon;
}

cbuffer PSLightInstVars : register(b2)
{
    float3 InstPosition;//camera relative
    float InstIntensity;
    float3 InstColour;
    float InstFalloff;
    float3 InstDirection;
    float InstFalloffExponent;
    float3 InstTangentX;
    float InstConeInnerAngle;
    float3 InstTangentY;
    float InstConeOuterAngle;
    float3 InstCapsuleExtent;
    uint InstType;
    float3 InstCullingPlaneNormal;
    float InstCullingPlaneOffset;
    uint InstCullingPlaneEnable;
    uint InstUnused1;
    uint InstUnused2;
    uint InstUnused3;
}



struct LODLight
{
    float3 Position;
    uint Colour;
    float3 Direction;
    uint TimeAndStateFlags;
    float4 TangentX;
    float4 TangentY;
    float Falloff;
    float FalloffExponent;
    float InnerAngle; //for cone
    float OuterAngleOrCapExt; //outer angle for cone, cap extent for capsule
};

StructuredBuffer<LODLight> LODLights : register(t6);

Texture2D<float2> LookAOTex : register(t7); //the game look's AO (SSAOPass): x = AO
static uint2 LookPixel = 0; //the pixel being lit, set by the directional PS for the AO lookup




//Debug views of the vertex lighting (RenderMode 9-12), shown instead of the lit scene: no sun, no lamps.
//irradiance.r = natural ambient factor (vertex colour R), irradiance.g = artificial ambient factor (vertex colour G)
bool VertexLightDebug(uint mode, float3 norm, float4 diffuse, float4 irradiance, out float3 colour)
{
    colour = 0;
    if (mode == 9) //natural (R), grey
    {
        colour = irradiance.rrr;
        return true;
    }
    if (mode == 10) //artificial (G), grey
    {
        colour = irradiance.ggg;
        return true;
    }
    if (mode == 11) //what is left in the shade: texture * (natural ambient * R + artificial ambient * G)
    {
        float3 fc = saturate(diffuse.rgb);
        colour = AmbientLight(fc, norm.z, GlobalLights.LightNaturalAmbUp, GlobalLights.LightNaturalAmbDown, irradiance.r);
        colour += AmbientLight(fc, norm.z, GlobalLights.LightArtificialAmbUp, GlobalLights.LightArtificialAmbDown, saturate(irradiance.g));
        return true;
    }
    if (mode == 12) //black vertices (both R and G nearly 0) in bright magenta, the rest as dim grey
    {
        float grey = dot(saturate(diffuse.rgb), float3(0.3, 0.59, 0.11)) * 0.5;
        bool black = (irradiance.r < 5.0 / 255.0) && (irradiance.g < 5.0 / 255.0);
        colour = black ? float3(1, 0, 1) : grey.xxx;
        return true;
    }
    return false;
}

float3 GetReflectedDir(float3 camRel, float3 norm)
{
    float3 incident = normalize(camRel);
    float3 refl = normalize(reflect(incident, norm));
    return refl;
}

float4 GetLineSegmentNearestPoint(float3 v, float3 a, float3 b)
{
    float3 ab = b - a;
    float3 av = v - a;
    if (dot(av, ab) <= 0.0f)// Point is lagging behind start of the segment, so perpendicular distance is not viable.
    {
        return float4(av, length(av));
    }
    else
    {
        float3 bv = v - b;
        if (dot(bv, ab) >= 0.0f)// Point is advanced past the end of the segment, so perpendicular distance is not viable.
        {
            return float4(bv, length(bv));
        }
        else
        {
            float3 abv = cross(ab, av);
            float d = length(abv) / length(ab);
            return float4(normalize(cross(abv, ab)) * d, d); //improve this!
        }
    }
}

float GetAttenuation(float ldist, float falloff, float falloffExponent)
{
    if (LookMode == 1) //the game look: point/spot/capsule .fxc, x / (k + (1 - k) x), x = saturate(1 - d^2 / R^2); GameLookReference.Attenuation
    {                  //k (deferredLightParams[7].x) is set on the CPU: taken as the falloff exponent (a reconstruction)
        float x = saturate(1 - (ldist * ldist) / max(falloff * falloff, 1e-6));
        float k = max(falloffExponent, 1e-4);
        return x / (k + (1 - k) * x);
    }
    float d = ldist / falloff;
    return saturate((1 - d) / (1 + d*d*falloffExponent));
}

float GetSpotCone(float cosAngle, float inner, float outer) //the cone factor for angles in radians
{
    if (LookMode == 1) //the game: saturate(cos * scale + offset), linear in the cosine; GameLookReference.SpotCone
    {
        float ci = cos(inner), co = cos(outer);
        return saturate((cosAngle - co) / max(ci - co, 1e-4));
    }
    float ang = acos(cosAngle);
    if (ang > outer) return 0;
    return saturate(1 - ((ang - inner) / (outer - inner)));
}


//The game's depth fog (postfx.fxc PS_DepthEffects, the branch without fog rays); GameLookReference.Fog mirrors it.
//camRel: pixel - camera (world axes). Returns rgb = fog colour, a = how much of it covers the pixel.
float4 GameLookFog(float3 camRel)
{
    float d = length(camRel);
    float ds = max(d - FogParams0.x, 0);
    float k = (d > 0) ? ds / d * camRel.z : 0;
    float y = k * FogParams2.z;
    float h = (abs(k) > 0.01) ? (1 - exp(-y)) / y : 1;
    float a = (1 - min(exp(min(h * ds * FogParams1.w, 1)), 1)) * FogParams2.y;
    float3 dir = (d > 0) ? camRel / d : 0;
    float sun = pow(max(saturate(dot(dir, FogSun.xyz)), 1e-6), FogSun.w);
    float moon = pow(max(saturate(dot(dir, FogMoon.xyz)), 1e-6), FogMoon.w);
    float hz = (1 - a) * FogParams1.y;
    float haze = 1 - exp(max(ds - FogParams2.x, 0) * FogParams1.x);
    float alpha = saturate(hz * haze + a);
    float t2 = 1 - exp(-ds * FogParams1.z);
    float3 col = lerp(FogColourE.rgb, FogColourMoon.rgb, moon);
    col = lerp(col, FogColour.rgb, sun);
    col = lerp(FogColourN.rgb, col, t2);
    col = lerp(col, float3(FogColour.w, FogColourE.w, FogColourN.w), hz);
    return float4(col, alpha);
}

//The game look's sun/moon + ambient, after the game's directional pass (formula and sources: GameLookLighting.cs;
//GameLookLighting.Ambient mirrors the ambient part). irradiance.b: 1 = emissive, 0.5 = interior (BasicPS_Deferred).
float3 GameLookDirectional(float3 camRel, float3 norm, float4 diffuse, float4 specular, float4 irradiance)
{
    float3 albedo = diffuse.rgb * diffuse.rgb; //the G-buffer holds the texture colour in gamma space
    float3 V = -normalize(camRel);
    float3 L = GlobalLights.LightDir;
    float3 H = normalize(V + L);
    float NdotV = saturate(dot(norm, V));
    float NdotL = saturate(dot(norm, L));
    float NdotH = saturate(dot(norm, H));
    float HdotL = saturate(dot(H, L));

    float specInt = min(specular.x * specular.x, 1);
    float p = specular.y * specular.y * 512;
    float power = 3 * min(p, 500) + 558 * max(p - 500, 0);
    const float f0 = 0.02; //1 - default.fxc's fresnel (0.98); CodeWalker's G-buffer has no fresnel of the game's
    float fv = f0 + (1 - f0) * pow(1 - NdotV, 5);
    float fl = f0 + (1 - f0) * pow(1 - HdotL, 5);
    float kd = 1 - specInt * fv;

    float4 lightspacepos;
    float shadowdepth = ShadowmapSceneDepth(camRel, lightspacepos);
    float shadowlit = 1;
    if ((EnableShadows == 1) && (abs(shadowdepth) < ShadowMaxDistance))
    {
        shadowlit = ShadowAmount(lightspacepos, shadowdepth);
    }
    float spec = (power + 2) * 0.125 * pow(max(NdotH, 0.0001), power) * fl * specInt * NdotL;
    float3 sun = (albedo * (NdotL * kd) + spec) * GlobalLights.LightDirColour.rgb * shadowlit;

    float t = max((norm.z + LookAmbParams.x) * LookAmbParams.y, 0);
    bool interior = (irradiance.b > 0.25) && (irradiance.b < 0.75);
    float emiss = saturate(irradiance.b * 2 - 1);
    float3 natural = lerp(GlobalLights.LightNaturalAmbUp.rgb, GlobalLights.LightNaturalAmbDown.rgb, t);
    float3 dirAmb = GlobalLights.LightDirAmbColour.rgb * saturate(dot(norm, LookDirAmbDir.xyz));
    float3 artif = interior ? lerp(LookArtificialIntUp.rgb, LookArtificialIntDown.rgb, t)
                            : lerp(GlobalLights.LightArtificialAmbUp.rgb, GlobalLights.LightArtificialAmbDown.rgb, t);
    float natF = irradiance.r + LookAmbParams.z;
    natF *= natF; //the game decodes the vertex colour squared
    float artF = irradiance.g * irradiance.g;
    if (LookAoScale > 0) //AO darkens only the ambient terms (the game multiplies it into both ambient factors)
    {
        float ao = pow(max(saturate(LookAOTex.Load(int3(LookPixel / LookAoScale, 0)).x), 1e-4), LookAoPower); //never pow(0, x): NaN at x 0
        natF *= ao;
        artF *= ao;
    }
    float3 amb = (natural + dirAmb) * natF + artif * artF;

    float3 c = albedo * amb * kd + sun + albedo * emiss;
    float4 fog = GameLookFog(camRel); //the game fogs the lit scene; the lamps below are scaled by (1 - fog.a), the same thing
    return lerp(c, fog.rgb, fog.a);
}

float3 DefaultDirectionalLight(float3 camRel, float3 norm, float4 diffuse, float4 specular, float4 irradiance)
{
    float3 refl = GetReflectedDir(camRel, norm);
    float specb = saturate(dot(refl, GlobalLights.LightDir));
    float specp = max(exp(specb * 10) - 1, 0);
    float3 spec = GlobalLights.LightDirColour.rgb * 0.00006 * specp * specular.r;
    float4 lightspacepos;
    float shadowdepth = ShadowmapSceneDepth(camRel, lightspacepos);
    float3 c = FullLighting(diffuse.rgb, spec, norm, irradiance, GlobalLights, EnableShadows, shadowdepth, lightspacepos);
    c += diffuse.rgb * irradiance.b; //emissive multiplier
    return c;
}

float3 DeferredDirectionalLight(float3 camRel, float3 norm, float4 diffuse, float4 specular, float4 irradiance)
{
    float3 c;
    [branch] if (LookMode == 1) c = GameLookDirectional(camRel, norm, diffuse, specular, irradiance);
    else c = DefaultDirectionalLight(camRel, norm, diffuse, specular, irradiance);
    return c;
}

float4 DeferredLODLight(float3 camRel, float3 norm, float4 diffuse, float4 specular, float4 irradiance, uint iid)
{
    if (LookMode == 1) diffuse.rgb *= diffuse.rgb; //the game look: linear albedo, as in GameLookDirectional
    LODLight lodlight = LODLights[iid];
    float3 srpos = lodlight.Position - (camRel + CameraPos.xyz); //light position relative to surface position
    float ldist = length(srpos);
    if (LightType == 4)//capsule
    {
        float3 ext = lodlight.Direction.xyz * lodlight.OuterAngleOrCapExt;
        float4 lsn = GetLineSegmentNearestPoint(srpos, ext, -ext);
        ldist = lsn.w;
        srpos.xyz = lsn.xyz;
    }

    if (ldist > lodlight.Falloff) return 0; //out of range of the light...
    if (ldist <= 0) return 0;
    
    float4 rgbi = Unpack4x8UNF(lodlight.Colour).gbar;
    float3 lcol = rgbi.rgb * rgbi.a * 96.0f;
    float3 ldir = srpos / ldist;
    float pclit = saturate(dot(ldir, norm));
    float lamt = 1;
    
    if (LightType == 1)//point (sphere)
    {
        lamt *= GetAttenuation(ldist, lodlight.Falloff, lodlight.FalloffExponent);
    }
    else if (LightType == 2)//spot (cone)
    {
        lamt *= GetSpotCone(-dot(ldir, lodlight.Direction), lodlight.InnerAngle, lodlight.OuterAngleOrCapExt);
        if (lamt <= 0) return 0;
        lamt *= GetAttenuation(ldist, lodlight.Falloff, lodlight.FalloffExponent);
    }
    else if (LightType == 4)//capsule
    {
        lamt *= GetAttenuation(ldist, lodlight.Falloff, lodlight.FalloffExponent); //TODO! proper capsule lighting... (use point-line dist!)
    }
    
    pclit *= lamt;
    
    if (pclit <= 0) return 0;
    
    float3 refl = GetReflectedDir(camRel, norm);
    float specb = saturate(dot(refl, ldir));
    float specp = max(exp(specb * 10) - 1, 0);
    float3 spec = lcol * (0.00006 * specp * specular.r * lamt);

    lcol = lcol * diffuse.rgb * pclit + spec;
    if (LookMode == 1) lcol *= 1 - GameLookFog(camRel).a;

    return float4(lcol, 1);
}

float4 DeferredLight(float3 camRel, float3 norm, float4 diffuse, float4 specular, float4 irradiance)
{
    if (LookMode == 1) diffuse.rgb *= diffuse.rgb; //the game look: linear albedo, as in GameLookDirectional
    float3 srpos = InstPosition - camRel; //light position relative to surface position
    float ldist = length(srpos);
    if (InstCullingPlaneEnable == 1)
    {
        float d = dot(srpos, InstCullingPlaneNormal) - InstCullingPlaneOffset;
        if (d > 0) return 0;
    }
    if (InstType == 4)//capsule
    {
        float3 ext = InstDirection.xyz * (InstCapsuleExtent.x * 0.5);
        float4 lsn = GetLineSegmentNearestPoint(srpos, ext, -ext);
        ldist = lsn.w;
        srpos.xyz = lsn.xyz;
    }
    if (ldist > InstFalloff) return 0;
    if (ldist <= 0) return 0;
    float4 rgbi = float4(InstColour, InstIntensity);
    float3 lcol = rgbi.rgb;// * rgbi.a; // * 5.0f;
    float3 ldir = srpos / ldist;
    float pclit = saturate(dot(ldir, norm));
    float lamt = 1;
    
    if (InstType == 1)//point (sphere)
    {
        lamt *= GetAttenuation(ldist, InstFalloff, InstFalloffExponent);
    }
    else if (InstType == 2)//spot (cone)
    {
        lamt *= GetSpotCone(-dot(ldir, InstDirection), InstConeInnerAngle, InstConeOuterAngle);
        if (lamt <= 0) return 0;
        lamt *= GetAttenuation(ldist, InstFalloff, InstFalloffExponent);
    }
    else if (InstType == 4)//capsule
    {
        lamt *= GetAttenuation(ldist, InstFalloff, InstFalloffExponent);
    }
    
    pclit *= lamt;
    
    if (pclit <= 0) return 0;
    
    float3 refl = GetReflectedDir(camRel, norm);
    float specb = saturate(dot(refl, ldir));
    float specp = max(exp(specb * 10) - 1, 0);
    float3 spec = lcol * (0.00006 * specp * specular.r * lamt);

    lcol = lcol * diffuse.rgb * pclit + spec;
    if (LookMode == 1) lcol *= 1 - GameLookFog(camRel).a;

    return float4(lcol, 1);
}





