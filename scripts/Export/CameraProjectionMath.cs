using Godot;
using System;

namespace GoPrevis;

/// <summary>
/// Shared exact camera projection and matrix helpers used by batch rendering (GP-001),
/// time-series sampling (GP-002), and visibility/raycast queries (GP-003).
/// Matches Godot's Camera3D projection so reprojected world points align with rendered pixels.
/// </summary>
public static class CameraProjectionMath
{
    public static readonly object Conventions = new
    {
        worldUp = "+Y",
        worldUnits = "metres",
        eulerOrder = "YXZ",
        eulerUnits = "degrees",
        cameraForward = "-Z",
        cameraRight = "+X",
        cameraUp = "+Y",
        matrixLayout = "row-major",
        pixelOrigin = "top-left",
        pixelCenterOffset = new[] { 0.5, 0.5 },
        ndcRange = new { x = new[] { -1, 1 }, y = new[] { -1, 1 }, yDirection = "up" }
    };

    public readonly record struct CameraSetup(
        int OutputWidth,
        int OutputHeight,
        int RenderWidth,
        int RenderHeight,
        int OffsetX,
        int OffsetY,
        string AspectFit,
        Camera3D.KeepAspectEnum KeepAspect,
        float GodotFovDegrees,
        double HorizontalFovDegrees,
        double VerticalFovDegrees,
        double TanHalfX,
        double TanHalfY,
        double CenterX,
        double CenterY,
        double ShiftX,
        double ShiftY,
        float FocalLengthMm,
        float SensorWidthMm,
        float Near,
        float Far,
        float ProjectAspect,
        double OutputAspect,
        Transform3D CameraWorld,
        Transform3D CameraView);

    public static string NormalizeAspectFit(string? raw)
    {
        string value = string.IsNullOrWhiteSpace(raw) ? "keep_width" : raw.Trim().ToLowerInvariant();
        return value switch
        {
            "keep_width" or "keep_height" or "crop" or "letterbox" => value,
            _ => throw new ArgumentException("aspectFit must be 'keep_width', 'keep_height', 'crop', or 'letterbox'.")
        };
    }

    public static CameraSetup ResolveCameraSetup(
        Camera3D shotCamera,
        float focalLengthMm,
        int outputWidth,
        int outputHeight,
        float projectAspect,
        string? aspectFitRaw = null,
        float sensorWidthMm = StudioCameraRig.FullFrameWidthMm,
        Vector2 shift = default)
    {
        if (outputWidth < 1 || outputHeight < 1)
            throw new ArgumentOutOfRangeException(nameof(outputWidth), "Output dimensions must be positive.");
        if (!float.IsFinite(projectAspect) || projectAspect <= 0) projectAspect = 16f / 9f;

        string aspectFit = NormalizeAspectFit(aspectFitRaw);
        double outputAspect = outputWidth / (double)outputHeight;
        double baseHorizontalFov = shotCamera.Fov;
        double baseTanHalfX = Math.Tan(baseHorizontalFov * (Math.PI / 360.0));
        double baseTanHalfY = baseTanHalfX / projectAspect;
        double baseVerticalFov = 2.0 * Math.Atan(baseTanHalfY) * (180.0 / Math.PI);

        int renderWidth = outputWidth, renderHeight = outputHeight, offsetX = 0, offsetY = 0;
        Camera3D.KeepAspectEnum keepAspect;
        float godotFov;
        double tanHalfX, tanHalfY;

        switch (aspectFit)
        {
            case "keep_height":
                keepAspect = Camera3D.KeepAspectEnum.Height;
                godotFov = (float)baseVerticalFov;
                tanHalfY = baseTanHalfY;
                tanHalfX = tanHalfY * outputAspect;
                break;

            case "crop":
                // Fill output without bars while matching project aspect on the tightest axis.
                if (outputAspect >= projectAspect)
                {
                    keepAspect = Camera3D.KeepAspectEnum.Width;
                    godotFov = (float)baseHorizontalFov;
                    tanHalfX = baseTanHalfX;
                    tanHalfY = tanHalfX / outputAspect;
                }
                else
                {
                    keepAspect = Camera3D.KeepAspectEnum.Height;
                    godotFov = (float)baseVerticalFov;
                    tanHalfY = baseTanHalfY;
                    tanHalfX = tanHalfY * outputAspect;
                }
                break;

            case "letterbox":
                if (outputAspect > projectAspect)
                {
                    renderHeight = outputHeight;
                    renderWidth = Math.Clamp((int)Math.Round(outputHeight * projectAspect), 1, outputWidth);
                }
                else
                {
                    renderWidth = outputWidth;
                    renderHeight = Math.Clamp((int)Math.Round(outputWidth / projectAspect), 1, outputHeight);
                }
                offsetX = (outputWidth - renderWidth) / 2;
                offsetY = (outputHeight - renderHeight) / 2;
                keepAspect = Camera3D.KeepAspectEnum.Width;
                godotFov = (float)baseHorizontalFov;
                tanHalfX = baseTanHalfX;
                tanHalfY = tanHalfX / (renderWidth / (double)renderHeight);
                break;

            default: // keep_width
                keepAspect = Camera3D.KeepAspectEnum.Width;
                godotFov = (float)baseHorizontalFov;
                tanHalfX = baseTanHalfX;
                tanHalfY = tanHalfX / outputAspect;
                break;
        }

        double hFov = 2.0 * Math.Atan(tanHalfX) * (180.0 / Math.PI);
        double vFov = 2.0 * Math.Atan(tanHalfY) * (180.0 / Math.PI);
        var world = new Transform3D(shotCamera.GlobalBasis.Orthonormalized(), shotCamera.GlobalPosition);
        var view = world.AffineInverse();

        return new CameraSetup(
            outputWidth, outputHeight, renderWidth, renderHeight, offsetX, offsetY,
            aspectFit, keepAspect, godotFov, hFov, vFov, tanHalfX, tanHalfY,
            2 * shift.X * baseTanHalfX, 2 * shift.Y * baseTanHalfX, shift.X, shift.Y,
            focalLengthMm, sensorWidthMm, shotCamera.Near, shotCamera.Far, projectAspect, outputAspect, world, view);
    }

    public static void ApplyToCaptureCamera(Camera3D captureCamera, in CameraSetup setup)
    {
        captureCamera.GlobalTransform = setup.CameraWorld;
        captureCamera.KeepAspect = setup.KeepAspect;
        captureCamera.Near = setup.Near;
        captureCamera.Far = setup.Far;
        StudioCameraRig.SetLens(captureCamera, setup.GodotFovDegrees, new Vector2((float)setup.CenterX, (float)setup.CenterY));
    }

    public static Image ApplyLetterboxIfNeeded(Image rendered, in CameraSetup setup)
    {
        if (setup.AspectFit != "letterbox" ||
            (setup.RenderWidth == setup.OutputWidth && setup.RenderHeight == setup.OutputHeight))
            return rendered;

        var framed = Image.CreateEmpty(setup.OutputWidth, setup.OutputHeight, false, rendered.GetFormat());
        framed.Fill(Colors.Black);
        framed.BlitRect(rendered, new Rect2I(0, 0, rendered.GetWidth(), rendered.GetHeight()), new Vector2I(setup.OffsetX, setup.OffsetY));
        rendered.Dispose();
        return framed;
    }

    /// <summary>Places rendered RGB pixels in the output frame with black bars where the setup asks for them.</summary>
    public static byte[] ApplyLetterboxIfNeeded(byte[] rgb, in CameraSetup setup)
    {
        if (setup.AspectFit != "letterbox" ||
            (setup.RenderWidth == setup.OutputWidth && setup.RenderHeight == setup.OutputHeight))
            return rgb;

        var framed = new byte[checked(setup.OutputWidth * setup.OutputHeight * 3)];
        for (int y = 0; y < setup.RenderHeight; y++)
            Array.Copy(rgb, y * setup.RenderWidth * 3, framed, ((y + setup.OffsetY) * setup.OutputWidth + setup.OffsetX) * 3, setup.RenderWidth * 3);
        return framed;
    }

    public static ushort[] ApplyLetterbox16IfNeeded(ushort[] pixels16, in CameraSetup setup)
    {
        if (setup.AspectFit != "letterbox" ||
            (setup.RenderWidth == setup.OutputWidth && setup.RenderHeight == setup.OutputHeight))
            return pixels16;

        var framed = new ushort[checked(setup.OutputWidth * setup.OutputHeight)];
        for (int y = 0; y < setup.RenderHeight; y++)
        {
            int srcRow = y * setup.RenderWidth;
            int dstRow = (y + setup.OffsetY) * setup.OutputWidth + setup.OffsetX;
            Array.Copy(pixels16, srcRow, framed, dstRow, setup.RenderWidth);
        }
        return framed;
    }

    public static double[] RowMajorMatrix(Transform3D t)
    {
        var b = t.Basis;
        var o = t.Origin;
        return new double[]
        {
            b.X.X, b.Y.X, b.Z.X, o.X,
            b.X.Y, b.Y.Y, b.Z.Y, o.Y,
            b.X.Z, b.Y.Z, b.Z.Z, o.Z,
            0,     0,     0,     1
        };
    }

    public static double[] PerspectiveProjectionMatrix(in CameraSetup setup)
    {
        double fx = 1.0 / setup.TanHalfX;
        double fy = 1.0 / setup.TanHalfY;
        double near = setup.Near;
        double far = setup.Far;
        double a = -(far + near) / (far - near);
        double b = -(2.0 * far * near) / (far - near);
        return new double[]
        {
            fx, 0,  setup.CenterX * fx, 0,
            0,  fy, setup.CenterY * fy, 0,
            0,  0,  a,  b,
            0,  0, -1,  0
        };
    }

    public readonly record struct ProjectedPoint(
        double PixelX,
        double PixelY,
        double NdcX,
        double NdcY,
        double CameraDepthMetres,
        bool BehindCamera,
        bool InDepthRange,
        bool InsideFrame,
        Vector3 ViewSpace);

    public static ProjectedPoint ProjectWorldPoint(in CameraSetup setup, Vector3 worldPoint)
    {
        Vector3 view = setup.CameraView * worldPoint;
        double depth = -view.Z;
        if (depth <= 1e-7)
        {
            return new ProjectedPoint(double.NaN, double.NaN, double.NaN, double.NaN, depth, true, false, false, view);
        }
        double ndcX = (view.X / depth - setup.CenterX) / setup.TanHalfX;
        double ndcY = (view.Y / depth - setup.CenterY) / setup.TanHalfY;
        double px = setup.OffsetX + (ndcX * 0.5 + 0.5) * setup.RenderWidth;
        double py = setup.OffsetY + (0.5 - ndcY * 0.5) * setup.RenderHeight;
        bool inDepth = depth >= setup.Near - 1e-6 && depth <= setup.Far + 1e-4;
        bool inside = inDepth &&
            px >= setup.OffsetX && px <= setup.OffsetX + setup.RenderWidth &&
            py >= setup.OffsetY && py <= setup.OffsetY + setup.RenderHeight;
        return new ProjectedPoint(px, py, ndcX, ndcY, depth, false, inDepth, inside, view);
    }

    public static Vector3 UnprojectPixelRayDirection(in CameraSetup setup, double pixelX, double pixelY)
    {
        double ndcX = ((pixelX - setup.OffsetX) / setup.RenderWidth) * 2.0 - 1.0;
        double ndcY = 1.0 - ((pixelY - setup.OffsetY) / setup.RenderHeight) * 2.0;
        var localDir = new Vector3((float)(ndcX * setup.TanHalfX + setup.CenterX), (float)(ndcY * setup.TanHalfY + setup.CenterY), -1f).Normalized();
        return (setup.CameraWorld.Basis * localDir).Normalized();
    }

    public static object DescribeCameraSample(string cameraId, string cameraName, double timeSeconds, in CameraSetup setup)
    {
        var euler = setup.CameraWorld.Basis.GetEuler() * (180f / Mathf.Pi);
        var forward = (-setup.CameraWorld.Basis.Z).Normalized();
        var right = setup.CameraWorld.Basis.X.Normalized();
        var up = setup.CameraWorld.Basis.Y.Normalized();
        return new
        {
            cameraId,
            cameraName,
            timeSeconds = Math.Round(timeSeconds, 6),
            position = new double[] { setup.CameraWorld.Origin.X, setup.CameraWorld.Origin.Y, setup.CameraWorld.Origin.Z },
            rotationDegrees = new double[] { euler.X, euler.Y, euler.Z },
            forward = new double[] { forward.X, forward.Y, forward.Z },
            right = new double[] { right.X, right.Y, right.Z },
            up = new double[] { up.X, up.Y, up.Z },
            focalLengthMm = setup.FocalLengthMm,
            sensorWidthMm = setup.SensorWidthMm,
            shiftX = setup.ShiftX,
            shiftY = setup.ShiftY,
            horizontalFovDegrees = setup.HorizontalFovDegrees,
            verticalFovDegrees = setup.VerticalFovDegrees,
            near = setup.Near,
            far = setup.Far,
            outputWidth = setup.OutputWidth,
            outputHeight = setup.OutputHeight,
            aspectFit = setup.AspectFit,
            keepAspect = setup.KeepAspect == Camera3D.KeepAspectEnum.Width ? "width" : "height",
            projectAspect = setup.ProjectAspect,
            outputAspect = setup.OutputAspect,
            contentRect = new[] { setup.OffsetX, setup.OffsetY, setup.RenderWidth, setup.RenderHeight },
            worldMatrix = RowMajorMatrix(setup.CameraWorld),
            viewMatrix = RowMajorMatrix(setup.CameraView),
            projectionMatrix = PerspectiveProjectionMatrix(setup)
        };
    }

    public static object DescribeObjectTransform(string id, string name, Transform3D world, Aabb? worldBounds = null)
    {
        var basis = world.Basis;
        var scale = basis.Scale;
        var ortho = basis.Orthonormalized();
        var euler = ortho.GetEuler() * (180f / Mathf.Pi);
        var quat = ortho.GetRotationQuaternion();
        return new
        {
            id,
            name,
            position = new double[] { world.Origin.X, world.Origin.Y, world.Origin.Z },
            rotationDegrees = new double[] { euler.X, euler.Y, euler.Z },
            quaternion = new double[] { quat.X, quat.Y, quat.Z, quat.W },
            scale = new double[] { scale.X, scale.Y, scale.Z },
            worldMatrix = RowMajorMatrix(world),
            worldBounds = worldBounds is { } b ? new
            {
                min = new double[] { b.Position.X, b.Position.Y, b.Position.Z },
                max = new double[] { b.End.X, b.End.Y, b.End.Z },
                size = new double[] { b.Size.X, b.Size.Y, b.Size.Z }
            } : null
        };
    }
}
