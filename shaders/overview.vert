#version 450
#include "surface_field.glsl"

layout(push_constant) uniform Draw {
    mat4 viewProjection;
    vec4 centerRadius;
    vec4 color;
    vec4 shape; // geometry, eccentricity/inner radius, ascending node, inclination
    vec4 light;
} draw;

layout(location = 0) out vec3 normal;
layout(location = 1) out vec3 position;
layout(location = 2) out vec2 surface;
layout(location = 3) out float terrainHeight;
layout(location = 4) out float terrainLod;
layout(location = 5) out vec4 terrainDebug;
layout(location = 6) out vec4 terrainMaterial;
layout(location = 7) out vec4 terrainMaterialWeights0;
layout(location = 8) out vec2 terrainMaterialWeights1;
layout(location = 9) flat out int terrainBodyIndex;
layout(location = 10) out vec3 bodyFixedDirection;
layout(location = 11) out float terrainTemperature;
layout(location = 12) out float terrainUpwindHeight;
layout(location = 13) out vec3 terrainFieldNormal;
struct TerrainPatchData { vec4 centerBodyIndex; vec4 centerDirection; vec4 bodyRotation; vec4 tintRadius; vec4 tile; vec4 edgeFlags; };
layout(std430,set=0,binding=1) readonly buffer TerrainPatches { TerrainPatchData items[]; } patchData;
struct TerrainVertexDiagnostic { vec4 clipPosition; vec4 relativePosition; vec4 material; vec4 weights0; vec4 weights1; vec4 identity; };
layout(std430,set=0,binding=2) writeonly buffer TerrainVertexDiagnostics { TerrainVertexDiagnostic items[]; } vertexDiagnostics;

const float pi = 3.14159265359;
const ivec2 corners[6] = ivec2[](ivec2(0,0), ivec2(1,0), ivec2(1,1),
                                ivec2(0,0), ivec2(1,1), ivec2(0,1));
vec3 faceVector(int face, float u, float v);
vec3 quatRotate(vec4 q,vec3 v);

void main() {
    int cell = gl_VertexIndex / 6;
    ivec2 corner = corners[gl_VertexIndex % 6];
    if (draw.shape.x == 5) {
        TerrainPatchData terrainPatch=patchData.items[gl_InstanceIndex];
        int face=int(terrainPatch.tile.x), level=int(terrainPatch.tile.y), tx=int(terrainPatch.tile.z), ty=int(terrainPatch.tile.w);
        int bodyIndex=int(terrainPatch.centerBodyIndex.w);
        float scale=exp2(float(level));
        int vertex=gl_VertexIndex%192;
        vec2 grid;
        if(vertex<96)
        {
            int cell=vertex/6, corner=vertex%6;
            ivec2 c=corners[corner]; int ix=cell%4, iy=cell/4;
            int bits=int(terrainPatch.edgeFlags.x);
            bool replaced=((iy==0 && (bits&4)!=0 && corner<3) || (ix==3 && (bits&2)!=0 && corner<3) ||
                (iy==3 && (bits&8)!=0 && corner>=3) || (ix==0 && (bits&1)!=0 && corner>=3));
            if(replaced){
                if((int(draw.shape.w+0.5)&1024)!=0) vertexDiagnostics.items[gl_InstanceIndex*192+vertex]=TerrainVertexDiagnostic(
                    vec4(2,2,2,1),vec4(0),vec4(0),vec4(0),vec4(0,0,0,1),vec4(face+1,level,tx,ty));
                gl_Position=vec4(2,2,2,1);return;
            }
            grid=vec2(ix+c.x,iy+c.y);
        }
        else
        {
            int extra=vertex-96,edge=extra/24,segment=(extra%24)/6,corner=extra%6;
            int bit=edge==0?1:edge==1?2:edge==2?4:8;
            if((int(terrainPatch.edgeFlags.x)&bit)==0){gl_Position=vec4(2,2,2,1);if((int(draw.shape.w+0.5)&1024)!=0)vertexDiagnostics.items[gl_InstanceIndex*192+vertex]=TerrainVertexDiagnostic(gl_Position,vec4(0),vec4(0),vec4(0),vec4(0,0,0,1),vec4(face+1,level,tx,ty));return;}
            float x=float(segment), y=float(segment), m=float(segment)+.5;
            if(edge==2){grid=corner==0?vec2(x,0):corner==1?vec2(m,0):corner==2?vec2(x+1,1):corner==3?vec2(m,0):corner==4?vec2(x+1,0):vec2(x+1,1);}
            else if(edge==1){grid=corner==0?vec2(4,y):corner==1?vec2(4,m):corner==2?vec2(3,y):corner==3?vec2(4,m):corner==4?vec2(4,y+1):vec2(3,y);}
            else if(edge==3){grid=corner==0?vec2(x+1,4):corner==1?vec2(m,4):corner==2?vec2(x,3):corner==3?vec2(m,4):corner==4?vec2(x,4):vec2(x,3);}
            else {grid=corner==0?vec2(0,y+1):corner==1?vec2(0,m):corner==2?vec2(1,y+1):corner==3?vec2(0,m):corner==4?vec2(0,y):vec2(1,y+1);}
        }
        float u=2.0*(float(tx)+(grid.x/4.0))/scale-1.0;
        float v=2.0*(float(ty)+(grid.y/4.0))/scale-1.0;
        float uc=2.0*(float(tx)+0.5)/scale-1.0, vc=2.0*(float(ty)+0.5)/scale-1.0;
        vec3 raw=faceVector(face,u,v), rawCenter=faceVector(face,uc,vc);
        vec3 q=normalize(raw); vec3 qCenter=terrainPatch.centerDirection.xyz;
        Query d=inputData.items[bodyIndex]; d.directionSeason=vec4(q,0.0);
        Result field=evaluate(d);
        int mode=int(draw.shape.w+0.5)&255;
        int prototype=(mode>=17&&mode<=20)?mode:(mode>=21&&mode<=24)?mode-4:0;
        if(prototype!=0)applyMaterialContrast(field,d,prototype);
        float radius=terrainPatch.tintRadius.w, elevation=clamp(field.elevation.y,-0.25*radius,0.25*radius);
        vec3 deltaRaw=raw-rawCenter;
        float centerLength=length(rawCenter);
        float along=dot(qCenter,deltaRaw);
        vec3 tangent=deltaRaw-qCenter*along;
        float tangentSquared=dot(tangent,tangent);
        float norm=sqrt((centerLength+along)*(centerLength+along)+tangentSquared);
        vec3 sphereDelta=tangent/norm-qCenter*(tangentSquared/(norm*(norm+centerLength+along)));
        vec3 localDelta=sphereDelta*radius+q*elevation;
        vec3 rotatedDelta=quatRotate(terrainPatch.bodyRotation, localDelta);
        position=terrainPatch.centerBodyIndex.xyz+rotatedDelta;
        normal=quatRotate(terrainPatch.bodyRotation,q);
        surface=grid/4.0;
        terrainHeight=field.elevation.x;
        terrainLod=float(level);
        terrainDebug=vec4(field.relief.w,field.climate.x,field.climate.z,float(face));
        terrainMaterial=field.material;
        terrainMaterialWeights0=field.materialWeights0;
        terrainMaterialWeights1=field.materialWeights1.xy;
        terrainBodyIndex=bodyIndex;
        bodyFixedDirection=q;
        terrainTemperature=field.climate.w;
        gl_Position=draw.viewProjection*vec4(position,1.0);
        terrainUpwindHeight=0.0;
        terrainFieldNormal=normal;
        bool sourceVertexVisible=gl_Position.w>0.0 && abs(gl_Position.x)<=gl_Position.w*2.0
            && abs(gl_Position.y)<=gl_Position.w*2.0 && gl_Position.z>=-gl_Position.w && gl_Position.z<=gl_Position.w*2.0;
        if(mode==25 && sourceVertexVisible)
        {
            d.directionSeason.xyz=normalize(q+vec3(0.08,0.0,0.04));
            terrainUpwindHeight=evaluateHeight(d);
            vec3 tangent=normalize(vec3(q.z,0.0,-q.x));
            vec3 bitangent=normalize(cross(q,tangent));
            const float normalStep=0.003;
            float sea=-0.013+sqrt(max(d.seedRadiusTempWater.w,0.0))*0.030;
            float ocean=step(0.015,d.seedRadiusTempWater.w);
            float h0=mix(field.elevation.x,max(field.elevation.x,sea),ocean);
            d.directionSeason.xyz=normalize(q+tangent*normalStep);
            float hxField=evaluateHeight(d);
            float hx=mix(hxField,max(hxField,sea),ocean);
            d.directionSeason.xyz=normalize(q+bitangent*normalStep);
            float hyField=evaluateHeight(d);
            float hy=mix(hyField,max(hyField,sea),ocean);
            terrainFieldNormal=quatRotate(terrainPatch.bodyRotation,
                normalize(q-tangent*((hx-h0)/normalStep)-bitangent*((hy-h0)/normalStep)));
        }
        if(mode>=7 && mode<=9) terrainDebug.x=field.morphology[mode-7];
        if((int(draw.shape.w+0.5)&1024)!=0)
            vertexDiagnostics.items[gl_InstanceIndex*192+vertex]=TerrainVertexDiagnostic(
                gl_Position,vec4(position,field.elevation.x),field.material,field.materialWeights0,field.materialWeights1,vec4(face+1,level,tx,ty));
        return;
    } else if (draw.shape.x == 0) {
        surface = vec2(cell % 28 + corner.x, cell / 28 + corner.y) / vec2(28, 18);
        float longitude = 2 * pi * surface.x;
        float latitude = pi * surface.y;
        normal = vec3(cos(longitude) * sin(latitude), cos(latitude), sin(longitude) * sin(latitude));
        position = draw.centerRadius.xyz + normal * draw.centerRadius.w;
    } else if (draw.shape.x == 1 || draw.shape.x == 2) {
        float u = float(cell + corner.x) / 128;
        float angle = draw.shape.x == 1
            ? mix(draw.shape.z + draw.shape.w, draw.shape.z + 2 * pi - draw.shape.w, u)
            : 2 * pi * u;
        surface = vec2(corner.y, angle);
        float radius = mix(draw.shape.y, draw.centerRadius.w, surface.x);
        if (draw.shape.x == 1) {
            normal = vec3(0, 1, 0);
            position = draw.centerRadius.xyz + vec3(cos(angle), 0, sin(angle)) * radius;
        } else {
            vec3 axis = normalize(draw.light.xyz);
            vec3 reference = abs(axis.y) < .9 ? vec3(0, 1, 0) : vec3(1, 0, 0);
            vec3 tangent = normalize(cross(axis, reference));
            vec3 bitangent = normalize(cross(axis, tangent));
            normal = axis;
            position = draw.centerRadius.xyz + (tangent * cos(angle) + bitangent * sin(angle)) * radius;
        }
    } else {
        float mean = 2 * pi * float(cell + corner.x) / 128;
        float eccentricity = clamp(draw.shape.y, 0, .999);
        float eccentric = mean;
        for (int i = 0; i < 5; i++)
            eccentric -= (eccentric - eccentricity * sin(eccentric) - mean) / (1 - eccentricity * cos(eccentric));
        float x = draw.centerRadius.w * (cos(eccentric) - eccentricity);
        float z = draw.centerRadius.w * sqrt(1 - eccentricity * eccentricity) * sin(eccentric);
        float periapsis = draw.light.x;
        float node = draw.shape.z;
        float inclination = draw.shape.w;
        // Match KeplerianOrbit.OrbitalBasis in Universe.Core (N2 inertial XYZ).
        vec3 periapsisAxis = vec3(cos(node) * cos(periapsis) - sin(node) * sin(periapsis) * cos(inclination),
                                  sin(node) * cos(periapsis) + cos(node) * sin(periapsis) * cos(inclination),
                                  sin(periapsis) * sin(inclination));
        vec3 transverseAxis = vec3(-cos(node) * sin(periapsis) - sin(node) * cos(periapsis) * cos(inclination),
                                   -sin(node) * sin(periapsis) + cos(node) * cos(periapsis) * cos(inclination),
                                   cos(periapsis) * sin(inclination));
        vec3 orbit = periapsisAxis * x + transverseAxis * z;
        if (draw.shape.x == 4) {
            float radius = length(orbit);
            orbit *= radius > 0 ? 12 * log(1 + radius / 149597870700.0 / 12) / radius : 0;
        }
        float orbitRadius = length(orbit);
        if (orbitRadius > 0)
            orbit += orbit / orbitRadius * ((corner.y * 2 - 1) * draw.light.y);
        surface = vec2(0);
        terrainHeight = 0.0;
        terrainDebug = vec4(0.0);
        terrainMaterial=vec4(0.25,0.2,0.16,0.85); terrainMaterialWeights0=vec4(1,0,0,0); terrainMaterialWeights1=vec2(0);
        normal = vec3(0, 1, 0);
        position = draw.centerRadius.xyz + orbit;
    }
    if(draw.shape.x!=5){terrainMaterial=vec4(0.25,0.2,0.16,0.85);terrainMaterialWeights0=vec4(1,0,0,0);terrainMaterialWeights1=vec2(0);}
    gl_Position = draw.viewProjection * vec4(position, 1);
}

vec3 faceVector(int face, float u, float v) {
    if(face==0)return vec3(1,v,-u); if(face==1)return vec3(-1,v,u);
    if(face==2)return vec3(u,1,-v); if(face==3)return vec3(u,-1,v);
    if(face==4)return vec3(u,v,1); return vec3(-u,v,-1);
}
vec3 quatRotate(vec4 q,vec3 v) { return v+2.0*cross(q.xyz,cross(q.xyz,v)+q.w*v); }
