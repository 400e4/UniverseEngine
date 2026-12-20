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
layout(location = 0) out vec4 outColor;

void main() {
    vec3 color = draw.color.rgb;
    if (draw.shape.x == 5) {
        float h=clamp(terrainHeight*12.0+0.5,0.0,1.0);
        color=mix(vec3(.08,.19,.28),vec3(.67,.58,.42),smoothstep(0.0,.72,h));
        color=mix(color,vec3(.92,.89,.78),smoothstep(.72,1.0,h));
        vec3 lodColor=terrainLod<1.0?vec3(.12,.34,.82):terrainLod<2.0?vec3(.10,.62,.72):terrainLod<3.0?vec3(.30,.72,.32):vec3(.92,.55,.13);
        float cell=min(min(fract(surface.x*4.0),1.0-fract(surface.x*4.0)),min(fract(surface.y*4.0),1.0-fract(surface.y*4.0)));
        float line=1.0-smoothstep(0.0,max(fwidth(surface.x*4.0),fwidth(surface.y*4.0))*1.25,cell);
        color=mix(color,lodColor,.16+line*.52);
        float facing=max(dot(normalize(normal),normalize(-position)),0.0);
        color*=.28+.72*facing;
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
