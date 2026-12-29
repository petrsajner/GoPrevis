using Godot;

namespace GoPrevis;

/// <summary>
/// Rays through viewport points and points of the scene in the viewport, also for a shifted lens. The engine's own functions
/// leave the shift out of rays and read the size of such a picture along the wrong side.
/// </summary>
public static class CameraPicking
{
    static (Vector2 Viewport, Vector2 Picture) Sizes(Camera3D camera)
    {
        var size = camera.GetViewport().GetVisibleRect().Size; float width = camera.Size, height = camera.Size;
        if (camera.KeepAspect == Camera3D.KeepAspectEnum.Width) height *= size.Y / size.X; else width *= size.X / size.Y;
        return (size, new Vector2(width, height));
    }
    // A point of the picture on the plane one metre in front of the camera.
    static Vector3 Local(Camera3D camera, Vector2 point)
    {
        var (size, picture) = Sizes(camera);
        return new Vector3(camera.FrustumOffset.X + (point.X / size.X - .5f) * picture.X, camera.FrustumOffset.Y + (.5f - point.Y / size.Y) * picture.Y, -camera.Near) / camera.Near;
    }
    static bool Shifted(Camera3D camera) => camera.Projection == Camera3D.ProjectionType.Frustum;

    public static Vector3 PickRayOrigin(this Camera3D camera, Vector2 point) => Shifted(camera) ? camera.GlobalPosition : camera.ProjectRayOrigin(point);
    public static Vector3 PickRayNormal(this Camera3D camera, Vector2 point) => Shifted(camera) ? (camera.GlobalBasis.Orthonormalized() * Local(camera, point)).Normalized() : camera.ProjectRayNormal(point);
    public static Vector3 PickPosition(this Camera3D camera, Vector2 point, float depth) =>
        Shifted(camera) ? camera.GlobalPosition + camera.GlobalBasis.Orthonormalized() * (Local(camera, point) * depth) : camera.ProjectPosition(point, depth);

    public static Vector2 ScreenPoint(this Camera3D camera, Vector3 world)
    {
        if (!Shifted(camera)) return camera.UnprojectPosition(world);
        var (size, picture) = Sizes(camera); var local = (world - camera.GlobalPosition) * camera.GlobalBasis.Orthonormalized();
        var plane = new Vector2(local.X, local.Y) * (camera.Near / Mathf.Max(1e-6f, -local.Z)) - camera.FrustumOffset;
        return new Vector2((plane.X / picture.X + .5f) * size.X, (.5f - plane.Y / picture.Y) * size.Y);
    }
}
