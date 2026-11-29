shader_type spatial;
render_mode unshaded, cull_disabled, shadows_disabled;

uniform float afterburner;
uniform float wreck_span;
uniform float sweep;
uniform vec2 wing_pivot;
uniform float brake_angle;
uniform vec2 brake_pivot;
varying vec3 world_normal;
varying vec3 model_point;

void vertex() {
    if (sweep > 0.0) {
        float side = sign(VERTEX.x);
        float c = cos(sweep), s = sin(sweep);
        mat2 swing = mat2(vec2(c, s), vec2(-s, c));
        vec2 point = swing * (vec2(side * VERTEX.x, VERTEX.z) - wing_pivot) + wing_pivot;
        vec2 direction = swing * vec2(side * NORMAL.x, NORMAL.z);
        VERTEX.xz = vec2(side * point.x, point.y);
        NORMAL.xz = vec2(side * direction.x, direction.y);
    }
    if (brake_angle > 0.0) {
        float c = cos(brake_angle), s = sin(brake_angle);
        mat2 hinge = mat2(vec2(c, -s), vec2(s, c));
        VERTEX.yz = brake_pivot + hinge * (VERTEX.yz - brake_pivot);
        NORMAL.yz = hinge * NORMAL.yz;
    }
    model_point = VERTEX;
    world_normal = MODEL_NORMAL_MATRIX * NORMAL;
}

void fragment() {
    vec3 n = normalize(world_normal);
    vec3 sun = normalize(vec3(-0.55, 0.82, -0.24));
    float light = max(0.0, dot(n, sun));
    float shine = pow(max(0.0, dot(n, normalize(sun + vec3(0, 1, 0)))), 24.0);
    vec3 hull = COLOR.rgb * (0.61 + 0.39 * light) + shine * vec3(0.09, 0.11, 0.12);
    vec3 exhaust = mix(COLOR.rgb, vec3(1.0, 0.66, 0.34), afterburner);
    if (wreck_span > 0.0) {
        float rough = fract(sin(dot(floor(model_point.xz * 3.0), vec2(28.315, 61.47))) * 4537.13);
        float edge = model_point.x < 0.0 ? 0.57 : 0.83;
        if (abs(model_point.x) > wreck_span * (edge + rough * 0.09)) discard;
        float grain = fract(sin(dot(floor(model_point.xz * 0.62), vec2(19.726, 44.39))) * 2737.58);
        hull *= 0.36 + 0.37 * smoothstep(0.18, 0.78, grain);
        exhaust = hull;
    }
    ALBEDO = mix(hull, exhaust, COLOR.a);
}
