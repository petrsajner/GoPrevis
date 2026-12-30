using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

namespace GoPrevis;

public partial class GoPrevisApp
{
    static bool IsNullHelperKind(string kind) => kind == "null";
    static bool IsEditorHelperKind(string kind) => IsSceneLightKind(kind) || IsNullHelperKind(kind);

    static Node3D CreateNullHelper()
    {
        var root = new Node3D();

        // Crisp RGB 3D axes cross on EditorLayer (visible in working viewport, invisible in camera preview & exports).
        var axisColors = new[] { new Color("ef7373"), new Color("71cf91"), new Color("77aaff") };
        for (int axis = 0; axis < 3; axis++)
        {
            var dir = ObjectGizmoAxisVector(axis);
            var side = ObjectGizmoAxisVector((axis + 1) % 3);
            var lines = new ImmediateMesh();
            lines.SurfaceBegin(Mesh.PrimitiveType.Lines);
            lines.SurfaceAddVertex(-dir * 0.16f);
            lines.SurfaceAddVertex(dir * 0.42f);
            // Small arrowhead tick at positive end
            lines.SurfaceAddVertex(dir * 0.42f);
            lines.SurfaceAddVertex(dir * 0.34f + side * 0.045f);
            lines.SurfaceAddVertex(dir * 0.42f);
            lines.SurfaceAddVertex(dir * 0.34f - side * 0.045f);
            lines.SurfaceEnd();
            var mat = new StandardMaterial3D
            {
                AlbedoColor = axisColors[axis],
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded
            };
            root.AddChild(new MeshInstance3D
            {
                Name = "NullAxis_" + "XYZ"[axis],
                Layers = StudioCameraRig.EditorLayer,
                Mesh = lines,
                MaterialOverride = mat,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
            });
        }

        // Octahedron wireframe locator diamond around origin
        var diamond = new ImmediateMesh();
        diamond.SurfaceBegin(Mesh.PrimitiveType.Lines);
        float r = 0.16f;
        var px = new Vector3(r, 0, 0); var nx = new Vector3(-r, 0, 0);
        var py = new Vector3(0, r, 0); var ny = new Vector3(0, -r, 0);
        var pz = new Vector3(0, 0, r); var nz = new Vector3(0, 0, -r);
        Vector3[] ring = { px, pz, nx, nz };
        for (int i = 0; i < 4; i++)
        {
            var a = ring[i];
            var b = ring[(i + 1) % 4];
            diamond.SurfaceAddVertex(a); diamond.SurfaceAddVertex(b);
            diamond.SurfaceAddVertex(py); diamond.SurfaceAddVertex(a);
            diamond.SurfaceAddVertex(ny); diamond.SurfaceAddVertex(a);
        }
        diamond.SurfaceEnd();
        var locatorMat = new StandardMaterial3D
        {
            AlbedoColor = new Color("7ce0d8"),
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded
        };
        root.AddChild(new MeshInstance3D
        {
            Name = "NullLocator",
            Layers = StudioCameraRig.EditorLayer,
            Mesh = diamond,
            MaterialOverride = locatorMat,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
        });
        root.AddChild(new MeshInstance3D
        {
            Name = "NullOriginDot",
            Layers = StudioCameraRig.EditorLayer,
            Mesh = new SphereMesh { Radius = 0.032f, Height = 0.064f },
            MaterialOverride = locatorMat,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
        });

        var picker = new StaticBody3D { Name = "PickBody", CollisionLayer = 1, CollisionMask = 0 };
        picker.SetMeta("scene_root", root);
        picker.AddChild(new CollisionShape3D { Shape = new SphereShape3D { Radius = 0.25f } });
        root.AddChild(picker);
        return root;
    }

    string NextNullName()
    {
        if (_entries.All(e => e.Data.Name != "Null")) return "Null";
        int n = 2;
        while (_entries.Any(e => e.Data.Name == $"Null {n}")) n++;
        return $"Null {n}";
    }

    Entry AddNullHelper(Vector3? position = null, string? name = null, bool pushUndo = true)
    {
        StopPoseEditing();
        if (pushUndo) PushUndo();
        var pos = position ?? new Vector3(_orbitTarget.X, SceneGroundHeight + 0.5f, _orbitTarget.Z);
        var entry = AddObject("null", pos, name ?? NextNullName());
        Select(entry);
        SetTime(_time);
        RefreshProjectDirtyState();
        Status($"Added {entry.Data.Name} pivot helper (editor only; excluded from exports). Drag objects onto it in Outliner to parent.");
        return entry;
    }

    void GroupSelectedUnderNull()
    {
        var targets = SelectedEntries().Where(e => !HasSelectedAncestor(e)).ToList();
        if (targets.Count == 0)
        {
            AddNullHelper();
            return;
        }
        StopPoseEditing();
        PushUndo();
        Vector3 pivot = targets.Count > 1 ? GroupSelectionPivotWorld() : targets[0].Node.GlobalPosition;
        var nullEntry = AddObject("null", pivot, NextNullName());
        // The group stays in the folder its members share.
        var folders = targets.Select(e => FolderOf(e)?.Id).Distinct().ToList(); if (folders.Count == 1) nullEntry.Data.FolderId = folders[0];
        foreach (var child in targets)
            AttachObjectParent(child, nullEntry.Data.Id, "", keepWorldPose: true, pushUndo: false);
        _outlinerCollapsedIds.Remove("obj:" + nullEntry.Data.Id);
        Select(nullEntry);
        SetTime(_time);
        RefreshObjects();
        RefreshProjectDirtyState();
        Status($"Grouped {targets.Count} {(targets.Count == 1 ? "object" : "objects")} under {nullEntry.Data.Name}. Move, rotate, or scale it to transform all children.");
    }
}
