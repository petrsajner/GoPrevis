using Godot;
using System;

namespace GoPrevis;

/// <summary>
/// Depth of field for one camera. The Compatibility renderer has none, so a full-screen quad gathers the blurred picture from the
/// colour and depth behind it. The quad lives only in the rendering server, on a layer that only its camera sees, so the scene and its exports never contain it.
/// </summary>
public sealed class LensFocusEffect : IDisposable
{
    public const uint PreviewLayer = 1u << 10, PilotLayer = 1u << 11, CaptureLayer = 1u << 12;
    static Shader? _shader;
    readonly QuadMesh _mesh = new() { Size = new Vector2(2, 2) };
    readonly ShaderMaterial _material;
    readonly Rid _instance;
    bool _disposed;

    /// <param name="samples">Samples of the blur per pixel: more give smoother large discs.</param>
    public LensFocusEffect(World3D world, uint layer, int samples)
    {
        _shader ??= new Shader { Code = Code };
        _material = new ShaderMaterial { Shader = _shader, RenderPriority = (int)Material.RenderPriorityMin };
        _material.SetShaderParameter("samples", samples);
        _instance = RenderingServer.InstanceCreate2(_mesh.GetRid(), world.Scenario);
        RenderingServer.InstanceSetLayerMask(_instance, layer);
        RenderingServer.InstanceGeometrySetMaterialOverride(_instance, _material.GetRid());
        RenderingServer.InstanceGeometrySetCastShadowsSetting(_instance, RenderingServer.ShadowCastingSetting.Off);
        // In view of every camera. Turning culling off instead would also ignore the layer and blur the other views.
        RenderingServer.InstanceSetCustomAabb(_instance, new Aabb(-1e6f, -1e6f, -1e6f, 2e6f, 2e6f, 2e6f));
        RenderingServer.InstanceSetVisible(_instance, false);
    }

    /// <summary>Takes over the lens of a camera, or hides the effect.</summary>
    public void Update(StudioCameraRig rig, bool visible = true)
    {
        visible &= rig.DepthOfField;
        RenderingServer.InstanceSetVisible(_instance, visible);
        if (!visible) return;
        float focal = rig.FocalLengthMm / 1000, focus = Math.Max(rig.FocusDistance, focal * 1.01f);
        _material.SetShaderParameter("focus", focus);
        // Radius of the blur disc of a point at infinity, in units of half the focal length: the projection turns it into pixels.
        _material.SetShaderParameter("strength", focal / (4 * rig.Aperture * (focus - focal)));
    }

    public void Dispose()
    {
        if (_disposed) return; _disposed = true;
        RenderingServer.FreeRid(_instance); _material.Dispose(); _mesh.Dispose();
    }

    const string Code = """
        shader_type spatial;
        render_mode unshaded, cull_disabled, depth_test_disabled, depth_draw_never, shadows_disabled, fog_disabled;
        uniform sampler2D picture : hint_screen_texture, source_color, repeat_disable, filter_linear;
        uniform sampler2D depths : hint_depth_texture, repeat_disable, filter_nearest;
        uniform float focus = 5.0;
        uniform float strength = 0.0;
        uniform int samples = 128;

        void vertex() { POSITION = vec4(VERTEX.xy, 1.0, 1.0); }

        float metres(vec2 uv, mat4 inverse_projection) {
            float depth = textureLod(depths, uv, 0.0).x;
            vec4 view = inverse_projection * vec4(uv * 2.0 - 1.0, depth * 2.0 - 1.0, 1.0);
            return max(0.0001, -view.z / view.w);
        }
        float radius(float distance_metres, float unit, float limit) {
            return min(limit, unit * abs(distance_metres - focus) / distance_metres);
        }

        void fragment() {
            float unit = strength * VIEWPORT_SIZE.x * PROJECTION_MATRIX[0][0];
            // A point at a third of the focus distance is blurred twice as much as one at infinity; closer ones keep that size.
            float limit = min(unit * 2.0, VIEWPORT_SIZE.x * 0.15);
            float own_distance = metres(SCREEN_UV, INV_PROJECTION_MATRIX);
            float own = radius(own_distance, unit, limit);
            vec3 sum = textureLod(picture, SCREEN_UV, 0.0).rgb;
            float total = 1.0;
            float blurred = 0.0;
            float ring = max(0.5, limit * limit / (2.0 * float(samples)));
            float r = ring;
            float angle = 0.0;
            vec2 pixel = 1.0 / VIEWPORT_SIZE;
            for (int i = 0; i < samples * 2 && r < limit; i++) {
                vec2 uv = SCREEN_UV + vec2(cos(angle), sin(angle)) * pixel * r;
                float other_distance = metres(uv, INV_PROJECTION_MATRIX);
                float other = radius(other_distance, unit, limit);
                // Something behind this point must not spread over it further than the point itself is blurred.
                if (other_distance > own_distance) { other = min(other, own * 2.0); }
                float inside = smoothstep(r - 0.5, r + 0.5, other);
                sum += mix(sum / total, textureLod(picture, uv, 0.0).rgb, inside);
                blurred += inside;
                total += 1.0;
                angle += 2.39996323;
                r += ring / r;
            }
            ALBEDO = sum / total;
            ALPHA = clamp(blurred, 0.0, 1.0);
        }
        """;
}
