using System;
using System.Collections.Generic;
using System.Linq;

namespace GoPrevis;

/// <summary>
/// Single source of truth for classifying and clearing schema-14 PropertyAnimation channels
/// alongside legacy animation tracks so Timeline, AI Director, Inspector and Presets stay in sync.
/// </summary>
public static class AnimationChannelPolicy
{
    public static bool IsTransformPath(string path, string channel = "All")
    {
        if (string.IsNullOrEmpty(path)) return false;
        return channel switch
        {
            "All" => path.StartsWith("Transform.", StringComparison.Ordinal) || path == "Lens",
            "Lens" => path == "Lens",
            _ => path.StartsWith("Transform." + channel + ".", StringComparison.Ordinal)
        };
    }

    public static bool IsPosePath(string path, string bone = "All")
    {
        if (string.IsNullOrEmpty(path)) return false;
        return bone switch
        {
            "All" => path.StartsWith("Pose.", StringComparison.Ordinal),
            "Root" => path.StartsWith("Pose.Root.", StringComparison.Ordinal),
            _ => path.StartsWith("Pose.Bones." + bone + ".", StringComparison.Ordinal)
        };
    }

    public static bool IsPathChannel(string path) =>
        !string.IsNullOrEmpty(path) && path.StartsWith("Path.", StringComparison.Ordinal);

    public static bool IsCameraMovementPath(string path) =>
        !string.IsNullOrEmpty(path) && path.StartsWith("Movement.", StringComparison.Ordinal);

    public static bool IsCameraOrbitConflictPath(string path) =>
        !string.IsNullOrEmpty(path) &&
        (path.StartsWith("Transform.", StringComparison.Ordinal)
         || path.StartsWith("Movement.", StringComparison.Ordinal)
         || path.StartsWith("Correction.", StringComparison.Ordinal)
         || path == "Lens");

    public static bool IsCameraSyncPath(string path) =>
        !string.IsNullOrEmpty(path) &&
        (path.StartsWith("Transform.", StringComparison.Ordinal)
         || path.StartsWith("Correction.", StringComparison.Ordinal)
         || path == "Lens");

    public static bool IsGeneralPropertyPath(string path) =>
        !string.IsNullOrEmpty(path)
        && !path.StartsWith("Transform.", StringComparison.Ordinal)
        && !path.StartsWith("Pose.", StringComparison.Ordinal)
        && !path.StartsWith("Motion.", StringComparison.Ordinal)
        && !path.StartsWith("Correction.", StringComparison.Ordinal)
        && path != "Lens";

    public static bool HasChannels(PropertyAnimationData? data, Func<string, bool> match) =>
        data?.Channels != null && data.Channels.Any(pair => match(pair.Key) && pair.Value.Keys.Count > 0);

    public static bool RemoveChannels(PropertyAnimationData? data, Func<string, bool> match)
    {
        if (data?.Channels == null || data.Channels.Count == 0) return false;
        var keys = data.Channels.Keys.Where(match).ToArray();
        bool hadKeys = false;
        foreach (string key in keys)
        {
            if (data.Channels[key].Keys.Count > 0) hadKeys = true;
            data.Channels.Remove(key);
        }
        return hadKeys;
    }

    public static bool ClearTransform(PropertyAnimationData? data, string channel = "All") =>
        RemoveChannels(data, path => IsTransformPath(path, channel));

    public static bool ClearPose(PropertyAnimationData? data, string bone = "All") =>
        RemoveChannels(data, path => IsPosePath(path, bone));

    public static bool ClearPath(PropertyAnimationData? data) =>
        RemoveChannels(data, IsPathChannel);

    public static bool ClearCameraMovement(PropertyAnimationData? data) =>
        RemoveChannels(data, IsCameraMovementPath);

    public static bool ClearCameraOrbitConflicts(PropertyAnimationData? data) =>
        RemoveChannels(data, IsCameraOrbitConflictPath);

    public static bool ClearCameraSync(PropertyAnimationData? data) =>
        RemoveChannels(data, IsCameraSyncPath);

    public static bool ClearCameraAnimation(PropertyAnimationData? data, string channel = "All") =>
        channel == "All"
            ? RemoveChannels(data, path => IsTransformPath(path, "All") || IsCameraMovementPath(path) || path.StartsWith("Correction.", StringComparison.Ordinal))
            : RemoveChannels(data, path => IsTransformPath(path, channel));

    public static bool HasKeyNear(PropertyAnimationData? data, string group, double time, double fps)
    {
        if (data?.Channels == null || data.Channels.Count == 0) return false;
        double tolerance = 0.5 / Math.Max(1, fps);
        string prefix = "Transform." + group + ".";
        foreach (var pair in data.Channels)
        {
            if (!pair.Key.StartsWith(prefix, StringComparison.Ordinal)) continue;
            foreach (var key in pair.Value.Keys)
                if (Math.Abs(key.Time - time) < tolerance) return true;
        }
        return false;
    }
}
