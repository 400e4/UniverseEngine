#version 450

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
layout(location = 0) out vec4 outColor;

void main() {
    vec3 color = draw.color.rgb;
    if (draw.shape.x == 5) {
        int packedMode=int(draw.shape.w+0.5);
        int debugMode=packedMode & 255;
        bool showLod=(packedMode & 256)!=0;
        bool showPatch=(packedMode & 512)!=0;
        color=terrainMaterial.rgb;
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
        if(debugMode!=16 && (debugMode<21 || debugMode>24)){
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
