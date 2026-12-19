#version 450

layout(push_constant) uniform Draw {
    mat4 viewProjection;
    vec4 centerRadius;
    vec4 color;
    vec4 shape; // geometry, inner radius, then sphere flags or orbit gap center and half width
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
    } else {
        float u = float(cell + corner.x) / 128;
        float angle = draw.shape.x == 1
            ? mix(draw.shape.z + draw.shape.w, draw.shape.z + 2 * pi - draw.shape.w, u)
            : 2 * pi * u;
        surface = vec2(corner.y, angle);
        float radius = mix(draw.shape.y, draw.centerRadius.w, surface.x);
        normal = vec3(0, 1, 0);
        position = draw.centerRadius.xyz + vec3(cos(angle), 0, sin(angle)) * radius;
    }
    gl_Position = draw.viewProjection * vec4(position, 1);
}
