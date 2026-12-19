#version 450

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

const float pi = 3.14159265359;
const ivec2 corners[6] = ivec2[](ivec2(0,0), ivec2(1,0), ivec2(1,1),
                                ivec2(0,0), ivec2(1,1), ivec2(0,1));

void main() {
    int cell = gl_VertexIndex / 6;
    ivec2 corner = corners[gl_VertexIndex % 6];
    if (draw.shape.x == 0) {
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
        normal = vec3(0, 1, 0);
        position = draw.centerRadius.xyz + orbit;
    }
    gl_Position = draw.viewProjection * vec4(position, 1);
}
