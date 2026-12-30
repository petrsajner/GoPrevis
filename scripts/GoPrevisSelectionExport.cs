using Godot;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace GoPrevis;

/// <summary>
/// GP-004: Native portable export of a selected subset of objects, cameras, lights, environment settings and
/// transitive dependencies (parents, links, camera tracking/movement targets) into a standalone .goprevis + .assets
/// or .goprevispack archive, preserving world coordinates or applying an optional local origin offset and recording
/// full source provenance (sourceId -> copyId + sourceRevision) without modifying the source project.
/// </summary>
public partial class GoPrevisApp
{
    ProjectProvenanceData? _projectProvenance;

    static void ShiftCurveChannel(PropertyAnimationData? anim, string channelPath, double delta)
    {
        if (anim?.Channels == null || Math.Abs(delta) < 1e-9) return;
        if (!anim.Channels.TryGetValue(channelPath, out var curve) || curve.Keys == null) return;
        foreach (var key in curve.Keys)
            key.Value += delta;
    }

    static void ShiftObjectRootByOffset(ObjectData obj, Vector3 offset)
    {
        if (offset.LengthSquared() < 1e-12f) return;
        if (obj.Attachments.Count > 0)
        {
            // Only while the object is free in the world are its keys world positions.
            for (int axis = 0; axis < 3; axis++)
            {
                if (obj.PropertyAnimation.Channels.TryGetValue("Transform.Position." + "XYZ"[axis], out var curve))
                    foreach (var key in curve.Keys) if (AttachmentKeyData.At(obj.Attachments, key.Time)!.TargetId == "") key.Value -= offset[axis];
                if (AttachmentKeyData.At(obj.Attachments, 0)!.TargetId == "") { obj.Position[axis] -= offset[axis]; if (obj.PathOffset.Length == 3 && obj.Path.Enabled) foreach (var point in obj.Path.Points) point[axis] -= offset[axis]; }
            }
            return;
        }
        if (obj.Position.Length == 3)
        {
            obj.Position[0] -= offset.X;
            obj.Position[1] -= offset.Y;
            obj.Position[2] -= offset.Z;
        }
        if (obj.TransformAnimation?.Position != null)
        {
            foreach (var k in obj.TransformAnimation.Position)
                if (k.Value.Length == 3)
                {
                    k.Value[0] -= offset.X;
                    k.Value[1] -= offset.Y;
                    k.Value[2] -= offset.Z;
                }
        }
        if (obj.Path?.Points != null)
        {
            foreach (var pt in obj.Path.Points)
                if (pt.Length == 3)
                {
                    pt[0] -= offset.X;
                    pt[1] -= offset.Y;
                    pt[2] -= offset.Z;
                }
        }
        ShiftCurveChannel(obj.PropertyAnimation, "Transform.Position.X", -offset.X);
        ShiftCurveChannel(obj.PropertyAnimation, "Transform.Position.Y", -offset.Y);
        ShiftCurveChannel(obj.PropertyAnimation, "Transform.Position.Z", -offset.Z);
    }

    static void ShiftCameraByOffset(CameraTrackData cam, Vector3 offset)
    {
        if (offset.LengthSquared() < 1e-12f) return;
        if (cam.Position.Length == 3)
        {
            cam.Position[0] -= offset.X;
            cam.Position[1] -= offset.Y;
            cam.Position[2] -= offset.Z;
        }
        if (cam.Keys != null)
        {
            foreach (var k in cam.Keys)
                if (k.Position.Length == 3)
                {
                    k.Position[0] -= offset.X;
                    k.Position[1] -= offset.Y;
                    k.Position[2] -= offset.Z;
                }
        }
        if (cam.TransformAnimation?.Position != null)
        {
            foreach (var k in cam.TransformAnimation.Position)
                if (k.Value.Length == 3)
                {
                    k.Value[0] -= offset.X;
                    k.Value[1] -= offset.Y;
                    k.Value[2] -= offset.Z;
                }
        }
        if (cam.Movement?.Path?.Points != null)
        {
            foreach (var pt in cam.Movement.Path.Points)
                if (pt.Length == 3)
                {
                    pt[0] -= offset.X;
                    pt[1] -= offset.Y;
                    pt[2] -= offset.Z;
                }
        }
        if (cam.Movement?.AimPath?.Points != null)
        {
            foreach (var pt in cam.Movement.AimPath.Points)
                if (pt.Length == 3)
                {
                    pt[0] -= offset.X;
                    pt[1] -= offset.Y;
                    pt[2] -= offset.Z;
                }
        }
        if (cam.Movement != null && string.IsNullOrEmpty(cam.Movement.TargetId) && cam.Movement.TargetPosition.Length == 3)
        {
            cam.Movement.TargetPosition[0] -= offset.X;
            cam.Movement.TargetPosition[1] -= offset.Y;
            cam.Movement.TargetPosition[2] -= offset.Z;
        }
        ShiftCurveChannel(cam.PropertyAnimation, "Transform.Position.X", -offset.X);
        ShiftCurveChannel(cam.PropertyAnimation, "Transform.Position.Y", -offset.Y);
        ShiftCurveChannel(cam.PropertyAnimation, "Transform.Position.Z", -offset.Z);
    }

    static void RemapSubsetIds(ProjectData subset, Dictionary<string, string> idMap)
    {
        string Map(string? id) => !string.IsNullOrEmpty(id) && idMap.TryGetValue(id, out string? mapped) ? mapped : id ?? "";

        foreach (var obj in subset.Objects)
        {
            obj.Id = Map(obj.Id);
            if (obj.Parent != null && !string.IsNullOrEmpty(obj.Parent.TargetId))
                obj.Parent.TargetId = Map(obj.Parent.TargetId);
            foreach (var key in obj.Attachments) key.TargetId = Map(key.TargetId);
            foreach (var follow in obj.Follows) follow.SourceId = Map(follow.SourceId);
            if (obj.Link != null)
            {
                obj.Link.StartTargetId = Map(obj.Link.StartTargetId);
                obj.Link.EndTargetId = Map(obj.Link.EndTargetId);
            }
        }
        foreach (var cam in subset.Cameras)
        {
            cam.Id = Map(cam.Id);
            if (cam.Tracking != null)
            {
                if (!string.IsNullOrEmpty(cam.Tracking.FollowTargetId))
                    cam.Tracking.FollowTargetId = Map(cam.Tracking.FollowTargetId);
                if (!string.IsNullOrEmpty(cam.Tracking.LookAtTargetId))
                    cam.Tracking.LookAtTargetId = Map(cam.Tracking.LookAtTargetId);
            }
            if (cam.Movement != null && !string.IsNullOrEmpty(cam.Movement.TargetId))
                cam.Movement.TargetId = Map(cam.Movement.TargetId);
        }
        if (!string.IsNullOrEmpty(subset.ActiveCameraId))
            subset.ActiveCameraId = Map(subset.ActiveCameraId);
        foreach (var change in subset.StateChanges) { change.TargetId = Map(change.TargetId); change.CameraId = Map(change.CameraId); }
        foreach (var shot in subset.Shots) shot.CameraId = Map(shot.CameraId);
        foreach (var check in subset.Checks) { check.CameraId = Map(check.CameraId); foreach (var point in check.Points) point.ObjectId = Map(point.ObjectId); check.AllowedBlockers = check.AllowedBlockers.Select(Map).ToList(); }
    }

    JsonObject McpExportSelectionProject(JsonObject args)
    {
        RequireMcpProjectRevision(args);
        string target = LocalProjectPath(McpText(args, "path"));
        string folder = Path.GetDirectoryName(target)!;
        string targetAssets = Path.ChangeExtension(target, ".assets");
        bool archive = SceneArchive.IsArchive(target);
        bool overwrite = args["overwrite"]?.GetValue<bool>() ?? false;

        if (!overwrite && (File.Exists(target) || Directory.Exists(target) || (!archive && (Directory.Exists(targetAssets) || File.Exists(targetAssets)))))
            throw new IOException("Target project path or asset folder already exists. Choose an unused filename or pass overwrite=true.");
        if (!Directory.Exists(folder))
            throw new DirectoryNotFoundException("Destination folder does not exist: " + folder);

        bool includeLights = args["includeLights"]?.GetValue<bool>() ?? true;
        bool includeChildren = args["includeChildren"]?.GetValue<bool>() ?? false;
        bool includeCameraReferences = args["includeCameraReferences"]?.GetValue<bool>() ?? true;
        bool preserveIds = args["preserveIds"]?.GetValue<bool>() ?? true;
        bool recenterToLocalOrigin = args["recenterToLocalOrigin"]?.GetValue<bool>() ?? false;
        Vector3? explicitOrigin = InspectionPoint(args, "localOrigin");

        var full = Snapshot();
        var objectsById = full.Objects.ToDictionary(o => o.Id, StringComparer.Ordinal);
        var camerasById = full.Cameras.ToDictionary(c => c.Id, StringComparer.Ordinal);

        var requestedObjectIds = new HashSet<string>(StringComparer.Ordinal);
        if (args["objectIds"] is JsonArray objArr)
        {
            foreach (var n in objArr)
            {
                string id = n?.GetValue<string>() ?? "";
                if (id == "selected") id = _selected?.Data.Id ?? throw new ArgumentException("No scene object is selected.");
                if (!objectsById.ContainsKey(id)) throw new ArgumentException($"Unknown objectId '{id}'.");
                requestedObjectIds.Add(id);
            }
        }
        else
        {
            foreach (var e in SelectedEntries()) requestedObjectIds.Add(e.Data.Id);
        }

        var requestedCameraIds = new HashSet<string>(StringComparer.Ordinal);
        if (args["cameraIds"] is JsonArray camArr && camArr.Count > 0)
        {
            foreach (var n in camArr)
            {
                string cid = n?.GetValue<string>() ?? "";
                if (cid == "active") cid = ActiveCameraId;
                if (!camerasById.ContainsKey(cid)) throw new ArgumentException($"Unknown cameraId '{cid}'.");
                requestedCameraIds.Add(cid);
            }
        }
        else
        {
            requestedCameraIds.Add(ActiveCameraId);
        }

        if (requestedObjectIds.Count == 0 && requestedCameraIds.Count == 0)
            throw new ArgumentException("Select at least one object or camera to export.");

        // Resolve transitive forced dependencies.
        var includedObjectIds = new HashSet<string>(requestedObjectIds, StringComparer.Ordinal);
        var dependencyReasons = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        void AddDependency(string targetId, string reason)
        {
            if (string.IsNullOrEmpty(targetId) || !objectsById.ContainsKey(targetId)) return;
            if (!requestedObjectIds.Contains(targetId))
            {
                if (!dependencyReasons.TryGetValue(targetId, out var list)) dependencyReasons[targetId] = list = new();
                if (!list.Contains(reason)) list.Add(reason);
            }
            includedObjectIds.Add(targetId);
        }

        if (includeLights)
        {
            foreach (var obj in full.Objects)
                if (IsSceneLightKind(obj.Kind)) AddDependency(obj.Id, "scene light (includeLights=true)");
        }

        foreach (string cid in requestedCameraIds)
        {
            var cam = camerasById[cid];
            if (cam.Tracking?.FollowEnabled == true && !string.IsNullOrEmpty(cam.Tracking.FollowTargetId))
                AddDependency(cam.Tracking.FollowTargetId, $"camera '{cam.Name}' follow target");
            if (cam.Tracking?.LookAtEnabled == true && !string.IsNullOrEmpty(cam.Tracking.LookAtTargetId))
                AddDependency(cam.Tracking.LookAtTargetId, $"camera '{cam.Name}' lookAt target");
            if (cam.Movement != null && cam.Movement.Mode != "None" && !string.IsNullOrEmpty(cam.Movement.TargetId))
                AddDependency(cam.Movement.TargetId, $"camera '{cam.Name}' movement target");
        }

        // Fixed-point transitive closure over parents, links, and optional children.
        bool changed = true;
        while (changed)
        {
            changed = false;
            foreach (string oid in includedObjectIds.ToArray())
            {
                var obj = objectsById[oid];
                if (obj.Parent != null && !string.IsNullOrEmpty(obj.Parent.TargetId) && objectsById.ContainsKey(obj.Parent.TargetId))
                {
                    if (!includedObjectIds.Contains(obj.Parent.TargetId)) changed = true;
                    AddDependency(obj.Parent.TargetId, $"parent of '{obj.Name}'");
                }
                foreach (string holder in obj.Attachments.Select(k => k.TargetId).Where(objectsById.ContainsKey).Distinct())
                {
                    if (!includedObjectIds.Contains(holder)) changed = true;
                    AddDependency(holder, $"holder of '{obj.Name}'");
                }
                foreach (string source in obj.Follows.Select(f => f.SourceId).Where(objectsById.ContainsKey).Distinct())
                {
                    if (!includedObjectIds.Contains(source)) changed = true;
                    AddDependency(source, $"followed by '{obj.Name}'");
                }
                if (obj.Link != null)
                {
                    if (!string.IsNullOrEmpty(obj.Link.StartTargetId) && objectsById.ContainsKey(obj.Link.StartTargetId))
                    {
                        if (!includedObjectIds.Contains(obj.Link.StartTargetId)) changed = true;
                        AddDependency(obj.Link.StartTargetId, $"link start of '{obj.Name}'");
                    }
                    if (!string.IsNullOrEmpty(obj.Link.EndTargetId) && objectsById.ContainsKey(obj.Link.EndTargetId))
                    {
                        if (!includedObjectIds.Contains(obj.Link.EndTargetId)) changed = true;
                        AddDependency(obj.Link.EndTargetId, $"link end of '{obj.Name}'");
                    }
                }
                if (includeChildren)
                {
                    foreach (var child in full.Objects)
                    {
                        if ((child.Parent?.TargetId == oid || child.Attachments.Any(k => k.TargetId == oid)) && !includedObjectIds.Contains(child.Id))
                        {
                            changed = true;
                            AddDependency(child.Id, $"child of '{obj.Name}'");
                        }
                    }
                }
            }
        }

        // Build subset document (deep clone so live scene is completely untouched).
        var subset = JsonSerializer.Deserialize<ProjectData>(JsonSerializer.SerializeToUtf8Bytes(full))!;
        subset.Objects = subset.Objects.Where(o => includedObjectIds.Contains(o.Id)).ToList();
        subset.Cameras = subset.Cameras.Where(c => requestedCameraIds.Contains(c.Id)).ToList();
        var usedFolders = subset.Objects.Select(o => o.FolderId).Concat(subset.Cameras.Select(c => c.FolderId)).Where(id => !string.IsNullOrEmpty(id)).Distinct().ToList();
        subset.Folders = subset.Folders.Where(f => usedFolders.Any(id => SceneFolders.Inside(full.Folders, id!, f.Id))).ToList();
        if (!includeCameraReferences)
            foreach (var c in subset.Cameras) c.Reference = new CameraReferenceData();

        string requestedActive = args["activeCameraId"]?.GetValue<string>() ?? "";
        subset.ActiveCameraId = !string.IsNullOrEmpty(requestedActive) && subset.Cameras.Any(c => c.Id == requestedActive)
            ? requestedActive
            : subset.Cameras.Any(c => c.Id == full.ActiveCameraId) ? full.ActiveCameraId : subset.Cameras[0].Id;

        // States, exceptions and checks come along as far as they concern what is exported.
        subset.StateChanges = subset.StateChanges.Where(c => (c.TargetId == "scene" || includedObjectIds.Contains(c.TargetId)) && (c.CameraId == "" || requestedCameraIds.Contains(c.CameraId))).ToList();
        subset.Shots = subset.Shots.Where(s => requestedCameraIds.Contains(s.CameraId)).ToList();
        foreach (var check in subset.Checks) { check.Points = check.Points.Where(p => p.ObjectId == "" || includedObjectIds.Contains(p.ObjectId)).ToList(); check.AllowedBlockers = check.AllowedBlockers.Where(includedObjectIds.Contains).ToList(); check.Result = null; }
        subset.Checks = subset.Checks.Where(c => c.Points.Count > 0 && requestedCameraIds.Contains(c.CameraId)).ToList();
        var usedStates = subset.StateChanges.Select(c => c.StateId).Concat(subset.Shots.Select(s => s.StateId)).Concat(subset.Checks.Select(c => c.StateId)).ToHashSet(StringComparer.Ordinal);
        subset.States = subset.States.Where(s => usedStates.Contains(s.Id)).ToList(); if (!usedStates.Contains(subset.WorkingStateId)) subset.WorkingStateId = "";

        // Compute optional local origin offset.
        Vector3 originOffset = Vector3.Zero;
        if (explicitOrigin is { } eo)
        {
            originOffset = eo;
        }
        else if (recenterToLocalOrigin)
        {
            Aabb? combined = null;
            foreach (var e in _entries.Where(x => includedObjectIds.Contains(x.Data.Id) && x.Data.Light == null))
            {
                var b = PlacementWorldBounds(e);
                combined = combined?.Merge(b) ?? b;
            }
            if (combined is { } c)
                originOffset = new Vector3((c.Position.X + c.End.X) * 0.5f, c.Position.Y, (c.Position.Z + c.End.Z) * 0.5f);
        }

        if (originOffset.LengthSquared() >= 1e-12f)
        {
            // Only shift unparented objects; children inherit their parent's shift automatically!
            foreach (var obj in subset.Objects)
                if (obj.Parent == null || string.IsNullOrEmpty(obj.Parent.TargetId))
                    ShiftObjectRootByOffset(obj, originOffset);
            foreach (var cam in subset.Cameras)
                ShiftCameraByOffset(cam, originOffset);
            foreach (var change in subset.StateChanges)
                if (change.TargetId != "scene" && subset.Objects.First(o => o.Id == change.TargetId) is { } moved && string.IsNullOrEmpty(moved.Parent?.TargetId))
                    for (int axis = 0; axis < 3; axis++)
                        if (change.Values.TryGetValue("Transform.Position." + "XYZ"[axis], out double place)) change.Values["Transform.Position." + "XYZ"[axis]] = place - originOffset[axis];
            foreach (var point in subset.Checks.SelectMany(c => c.Points))
                if (point.ObjectId == "" && point.Local is { Length: 3 } world) for (int axis = 0; axis < 3; axis++) world[axis] -= originOffset[axis];
        }

        // Record provenance and optionally remap copy IDs.
        string sourceRevision = McpDocumentRevision();
        var idMap = new Dictionary<string, string>(StringComparer.Ordinal);
        var entityMaps = new List<ProvenanceEntityMap>();
        foreach (var obj in subset.Objects)
        {
            string copyId = preserveIds ? obj.Id : Guid.NewGuid().ToString("N");
            idMap[obj.Id] = copyId;
            entityMaps.Add(new ProvenanceEntityMap { SourceId = obj.Id, CopyId = copyId, Kind = obj.Kind, Name = obj.Name });
        }
        foreach (var cam in subset.Cameras)
        {
            string copyId = preserveIds ? cam.Id : Guid.NewGuid().ToString("N");
            idMap[cam.Id] = copyId;
            entityMaps.Add(new ProvenanceEntityMap { SourceId = cam.Id, CopyId = copyId, Kind = "camera", Name = cam.Name });
        }
        if (!preserveIds) RemapSubsetIds(subset, idMap);

        subset.Provenance = new ProjectProvenanceData
        {
            SourceProjectPath = _projectPath,
            SourceRevision = sourceRevision,
            ExportedUtc = DateTime.UtcNow.ToString("O"),
            OriginOffset = Array3(originOffset),
            Entities = entityMaps
        };

        // Write portable subset to disk atomically (source project remains active and untouched).
        string stage = Path.Combine(folder, ".goprevis-subset-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(stage);
        string stagedFile = Path.Combine(stage, Path.GetFileName(target));
        try
        {
            if (archive)
            {
                string baseDir = string.IsNullOrEmpty(_projectPath) ? Directory.GetCurrentDirectory() : Path.GetDirectoryName(Path.GetFullPath(_projectPath))!;
                SceneArchive.Write(stagedFile, subset, baseDir, _time, WriteSceneInterchange, ConvertFbxToPortableModel);
                File.Move(stagedFile, target, overwrite);
            }
            else
            {
                WritePlainProjectDocument(subset, stagedFile, out _);
                string stagedAssets = Path.ChangeExtension(stagedFile, ".assets");
                if (overwrite && Directory.Exists(targetAssets)) Directory.Delete(targetAssets, true);
                Directory.Move(stagedAssets, targetAssets);
                try { File.Move(stagedFile, target, overwrite); }
                catch { if (!Directory.Exists(stagedAssets) && Directory.Exists(targetAssets)) Directory.Move(targetAssets, stagedAssets); throw; }
            }
        }
        finally
        {
            if (Directory.Exists(stage))
            {
                try { Directory.Delete(stage, true); } catch { }
            }
        }

        // Report omitted environment / shadow / reflection contributors.
        int omittedMeshes = full.Objects.Count(o => !includedObjectIds.Contains(o.Id) && !IsSceneLightKind(o.Kind) && !IsNullHelperKind(o.Kind));
        int omittedLights = full.Objects.Count(o => !includedObjectIds.Contains(o.Id) && IsSceneLightKind(o.Kind));
        var warnings = new List<string>();
        if (omittedMeshes > 0)
            warnings.Add($"{omittedMeshes} surrounding object(s) from the source project were omitted; shadows, indirect bounce, reflections or occluders from those objects will not appear in the exported local scene.");
        if (omittedLights > 0)
            warnings.Add($"{omittedLights} scene light(s) from the source project were omitted.");

        return McpResult(new
        {
            exportedPath = target,
            assetsDirectory = archive ? null : targetAssets,
            archive,
            sourceProjectPath = _projectPath,
            sourceRevision,
            originOffset = Array3(originOffset),
            objectCount = subset.Objects.Count,
            cameraCount = subset.Cameras.Count,
            activeCameraId = subset.ActiveCameraId,
            addedDependencies = dependencyReasons.Select(kv => new
            {
                id = kv.Key,
                copyId = idMap.GetValueOrDefault(kv.Key, kv.Key),
                name = objectsById[kv.Key].Name,
                reasons = kv.Value
            }).ToArray(),
            entities = entityMaps.Select(e => new { sourceId = e.SourceId, copyId = e.CopyId, kind = e.Kind, name = e.Name }).ToArray(),
            warnings
        });
    }
}
