#version 450
#include "surface_field.glsl"

layout(push_constant) uniform Draw {
    mat4 viewProjection;
    vec4 centerRadius;
    vec4 color;
    vec4 shape;
    vec4 light; // direction towards the host, manual gamma for UNORM swapchains
} draw;

layout(location = 0) in vec3 normal;
layout(location = 1) in vec3 position;
layout(location = 2) in vec2 surface;
layout(location = 3) in float terrainHeight;
layout(location = 4) in float terrainLod;
layout(location = 5) in vec4 terrainDebug;
layout(location = 6) in vec4 terrainMaterial;
layout(location = 7) in vec4 terrainMaterialWeights0;
layout(location = 8) in vec2 terrainMaterialWeights1;
layout(location = 9) flat in int terrainBodyIndex;
layout(location = 10) in vec3 bodyFixedDirection;
layout(location = 11) in float terrainTemperature;
layout(location = 12) in float terrainUpwindHeight;
layout(location = 13) in vec3 terrainFieldNormal;
layout(location = 0) out vec4 outColor;

void main() {
    vec3 color = draw.color.rgb;
    if (draw.shape.x == 5) {
        int packedMode=int(draw.shape.w+0.5);
        int debugMode=packedMode & 255;
        bool showLod=(packedMode & 256)!=0;
        bool showPatch=(packedMode & 512)!=0;
        color=terrainMaterial.rgb;
        if(debugMode==25){
            Query source=inputData.items[terrainBodyIndex];
            vec3 q=normalize(bodyFixedDirection);
            float sea=-0.013+sqrt(max(source.seedRadiusTempWater.w,0.0))*0.030;
            float h=terrainHeight;
            vec3 sourceNormal=normalize(terrainFieldNormal);
            if(dot(sourceNormal,normal)<0.0)sourceNormal=-sourceNormal;
            float seed=source.seedRadiusTempWater.x;
            vec3 s=q+vec3(randv(int(seed),101,0),randv(int(seed),102,0),randv(int(seed),103,0))*2.0;
            float detail=fb(s*45.0);
            float mineral=smoothstep(0.24,0.76,terrainDebug.x+0.18*(fb(s*12.0)-0.5));
            vec3 rock=mix(source.sourceRockColor.rgb,source.sourceAccentColor.rgb,mineral*0.75)*(0.65+0.65*detail+terrainDebug.z);
            float dust=clamp((1.0-source.seedRadiusTempWater.w)*source.airGeoAgeMorph.x*(1.0-source.sourceIceTint.w),0.0,1.0);
            rock=mix(rock,vec3(0.55,0.29,0.10),dust*0.65);
            float volcano=source.erosionVolcanicLatitudeSeason.y;
            rock=mix(rock,vec3(0.19,0.12,0.055),volcano*smoothstep(0.38,0.65,fb(s*9.0))*1.4);
            float depth=max(0.0,sea-h);
            vec3 extinction=source.sourceLiquidAbsorption.rgb+source.sourceLiquidScatter.rgb;
            vec3 deep=0.45*source.sourceLiquidScatter.rgb/max(extinction,vec3(0.001));
            vec3 seaColor=mix(deep,rock*0.65,exp(-extinction*depth/max(0.0001,0.0025)*12.0));
            float ocean=(1.0-smoothstep(sea-0.0005,sea+0.0005,h))*step(0.015,source.seedRadiusTempWater.w);
            float coast=exp(-abs(h-sea)/max(0.0001,0.0025*0.3))*step(0.015,source.seedRadiusTempWater.w);
            rock=mix(rock,vec3(0.53,0.43,0.28),coast*0.55);
            float latitude=abs(q.y);
            float shadow=clamp((terrainUpwindHeight-h)*180.0,0.0,1.0);
            float humid=clamp(source.seedRadiusTempWater.w*2.5+source.sourceIceTint.w*0.12,0.0,1.0)
                *clamp(1.0-abs(latitude-0.52)*1.5,0.0,1.0)
                *exp(-max(0.0,h-sea)*45.0)*(1.0-shadow*0.65)*(0.45+0.7*fb(s*5.0));
            rock=mix(rock,vec3(0.65,0.39,0.17)*(0.8+0.4*detail),(1.0-humid)*dust*0.55);
            rock=mix(rock,vec3(0.26,0.29,0.25)*(0.7+0.5*detail),humid*0.65);
            vec3 surface=mix(rock,seaColor,ocean);
            float frost=source.sourceIceTint.w;
            float iceMask=(1.0-smoothstep(261.0,281.0,terrainTemperature))*frost;
            vec3 sourceAlbedo=mix(surface,source.sourceIceTint.rgb*(0.85+0.25*detail),iceMask);
            float facing=max(dot(sourceNormal,normalize(-position)),0.0);
            float diffuse=max(dot(sourceNormal,normalize(draw.light.xyz)),0.0);
            color=sourceAlbedo*(0.22+0.68*facing+0.28*diffuse);
        }
        vec3 lodColor=terrainLod<1.0?vec3(.12,.34,.82):terrainLod<2.0?vec3(.10,.62,.72):terrainLod<3.0?vec3(.30,.72,.32):vec3(.92,.55,.13);
        float cell=min(min(fract(surface.x*4.0),1.0-fract(surface.x*4.0)),min(fract(surface.y*4.0),1.0-fract(surface.y*4.0)));
        float line=1.0-smoothstep(0.0,max(fwidth(surface.x*4.0),fwidth(surface.y*4.0))*1.25,cell);
        if(debugMode==1){float p=fract(terrainDebug.x*7.0);color=vec3(.25+.7*p,.32+.45*fract(p+.33),.35+.55*fract(p+.66));}
        else if(debugMode==2){float c=clamp(terrainDebug.y,0.0,1.0);color=vec3(c,1.0-abs(2.0*c-1.0),1.0-c);}
        else if(debugMode==3){float crater=clamp(abs(terrainDebug.z)*28.0,0.0,1.0);color=mix(vec3(.08,.10,.18),vec3(1.0,.42,.08),crater);}
        else if(debugMode==4){int f=int(terrainDebug.w+.5);color=f==0?vec3(.92,.25,.25):f==1?vec3(.25,.92,.4):f==2?vec3(.25,.48,.98):f==3?vec3(.95,.78,.2):f==4?vec3(.75,.3,.95):vec3(.2,.9,.9);}
        else if(debugMode==5)color=lodColor;
        else if(debugMode==6)color=vec3(.11,.13,.18);
        else if(debugMode>=7 && debugMode<=9){float v=clamp(terrainDebug.x,0.0,1.0);color=mix(vec3(.08,.13,.25),vec3(.95,.74,.3),v); }
        else if(debugMode==10)color=terrainMaterial.rgb;
        else if(debugMode==11)color=vec3(terrainMaterial.a);
        else if(debugMode==12)color=mix(vec3(.14,.12,.10),vec3(.86,.94,1.0),terrainMaterialWeights1.y);
        else if(debugMode==13)color=mix(vec3(.18,.13,.09),vec3(.74,.54,.30),terrainMaterialWeights0.w);
        else if(debugMode==14)color=mix(vec3(.20,.25,.34),vec3(.76,.31,.15),terrainMaterialWeights0.y);
        else if(debugMode==15)color=mix(vec3(.12,.09,.08),vec3(.82,.27,.12),terrainMaterialWeights0.z);
        else if(debugMode==21)color=mix(vec3(.14,.12,.10),vec3(.86,.94,1.0),terrainMaterialWeights1.y);
        else if(debugMode==22)color=mix(vec3(.20,.25,.34),vec3(.76,.31,.15),terrainMaterialWeights0.y);
        else if(debugMode==23)color=mix(vec3(.12,.09,.08),vec3(.82,.27,.12),terrainMaterialWeights0.z);
        else if(debugMode==24)color=mix(vec3(.18,.13,.09),vec3(.74,.54,.30),terrainMaterialWeights0.w);
        if(showLod && debugMode!=5)color=mix(color,lodColor,.34);
        if(showPatch)color=mix(color,debugMode==6?vec3(.92,.92,.98):vec3(.97,.94,.86),line*.78);
        if(debugMode!=16 && (debugMode<21 || debugMode>25)){
            vec3 terrainNormal=normalize(cross(dFdx(position),dFdy(position)));
            if(dot(terrainNormal,normal)<0.0)terrainNormal=-terrainNormal;
            float facing=max(dot(terrainNormal,normalize(-position)),0.0);
            float rough=terrainMaterial.a;
            vec3 lightDirection=normalize(draw.light.xyz);
            float diffuse=max(dot(terrainNormal,lightDirection),0.0);
            vec3 halfVector=normalize(lightDirection+normalize(-position));
            float spec=pow(max(dot(terrainNormal,halfVector),0.0),mix(96.0,5.0,rough))*(1.0-rough)*.12;
            color=color*(.22+.68*facing+.28*diffuse)+vec3(spec);
        }
    } else if (draw.shape.x == 0) {
        vec3 n = normalize(normal);
        float facing = max(dot(n, normalize(-position)), 0);
        if (draw.shape.z > 0) {
            color *= .62 + .38 * facing;
        } else {
            float diffuse = max(dot(n, draw.light.xyz), 0);
            color *= .25 + .75 * diffuse;
            float longitude = fract(surface.x + draw.color.a / 6.28318530718);
            color *= .87 + .13 * cos(longitude * 2 * 3.14159265 * 6);
        }
        color += draw.shape.w * pow(1 - facing, 3) * vec3(.15, .39, .61);
    } else if (draw.shape.x == 2) {
        float bands = .7 + .25 * cos(surface.x * 43) * cos(surface.x * 16);
        color *= bands;
    }
    if (draw.light.w > 0)
        color = pow(clamp(color, 0, 1), vec3(1.0 / 2.2));
    outColor = vec4(color, 1);
}
