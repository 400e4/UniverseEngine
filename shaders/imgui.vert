#version 450
layout(push_constant) uniform UiPush { vec2 displaySize; } ui;
layout(location=0) in vec2 inPosition;
layout(location=1) in vec2 inUv;
layout(location=2) in vec4 inColor;
layout(location=0) out vec2 uv;
layout(location=1) out vec4 color;
void main() {
    vec2 p = inPosition / ui.displaySize;
    gl_Position = vec4(p.x * 2.0 - 1.0, p.y * 2.0 - 1.0, 0.0, 1.0);
    uv = inUv;
    color = inColor;
}
