using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace GoPrevis;

public sealed class ProjectData
{
    public const int CurrentVersion=14;
    public int Version { get; set; } = CurrentVersion;
    public double Fps { get; set; } = 24;
    public double Duration { get; set; } = 8;
    public List<ObjectData> Objects { get; set; } = new();
    public List<CameraData> CameraKeys { get; set; } = new();
    public float[] ShotPosition { get; set; } = Array.Empty<float>();
    public float[] ShotRotation { get; set; } = Array.Empty<float>();
    public float FocalLength { get; set; } = 35;
    public List<CameraTrackData> Cameras { get; set; } = new();
    public string ActiveCameraId { get; set; } = "";
    public bool DirectionalLightEnabled { get; set; }
    public SceneSettingsData SceneSettings { get; set; } = new();
    public PropertyAnimationData PropertyAnimation { get; set; } = new();
    public ProjectSetupData Setup { get; set; } = new();
    public WorkAreaData WorkArea { get; set; } = new();
    /// <summary>The shots in the order of the cut.</summary>
    public List<ShotData> Shots { get; set; } = new();
    public List<SoundData> Sounds { get; set; } = new();
    /// <summary>Folders of the scene tree.</summary>
    public List<SceneFolderData> Folders { get; set; } = new();
    /// <summary>Named variants of the scene and what differs in them or for single cameras.</summary>
    public List<SceneStateData> States { get; set; } = new();
    public List<StateChangeData> StateChanges { get; set; } = new();
    /// <summary>The state the editor shows. Empty: the shared scene.</summary>
    public string WorkingStateId { get; set; } = "";
    public List<ContinuityCheckData> Checks { get; set; } = new();
    public ProjectProvenanceData? Provenance { get; set; }
}

public sealed class ProjectProvenanceData
{
    public string SourceProjectPath { get; set; } = "";
    public string SourceRevision { get; set; } = "";
    public string ExportedUtc { get; set; } = "";
    public float[] OriginOffset { get; set; } = new float[3];
    public List<ProvenanceEntityMap> Entities { get; set; } = new();
}

public sealed class ProvenanceEntityMap
{
    public string SourceId { get; set; } = "";
    public string CopyId { get; set; } = "";
    public string Kind { get; set; } = "";
    public string Name { get; set; } = "";
}

public sealed class ObjectData
{
    public PropertyAnimationData PropertyAnimation { get; set; } = new();
    public bool Visible { get; set; } = true;
    public bool Locked { get; set; }
    public ObjectLinkData? Link {get;set;}
    public ObjectParentData? Parent { get; set; }
    /// <summary>Folder in the scene tree. While the object has a parent, it is listed under that.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public string? FolderId { get; set; }
    List<AttachmentKeyData> _attachments = new();
    /// <summary>What holds the object over time. While there is one, it replaces Parent.</summary>
    public List<AttachmentKeyData> Attachments { get => _attachments; set => _attachments = value ?? new(); }
    List<PointFollowData> _follows = new();
    /// <summary>Parts of the position that come from points of other objects. At most one for each axis.</summary>
    public List<PointFollowData> Follows { get => _follows; set => _follows = value ?? new(); }
    public SceneLightData? Light { get; set; }
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Kind { get; set; } = "box";
    public string Name { get; set; } = "Box";
    public float[] Position { get; set; } = new float[3];
    public float[] Rotation { get; set; } = new float[3];
    public float[] Scale { get; set; } = new float[] { 1, 1, 1 };
    public string? MotionPath { get; set; }
    public string? MotionName { get; set; }
    public string? ModelPath { get; set; }
    public string? ModelAnimation { get; set; }
    public string? LibraryModelId { get; set; }
    public float ModelUnitScale { get; set; } = 1;
    public bool ModelGrounded { get; set; }
    /// <summary>Keeps the model at the height the replaced one had, so the pivot stays.</summary>
    public float? ModelOffsetY { get; set; }
    public ModelSourceData? ModelSource { get; set; }
    /// <summary>Replacing the model in all objects that share it leaves this one alone.</summary>
    public bool OwnModel { get; set; }
    /// <summary>The numbers the model is made from, for a shape that can be edited.</summary>
    public ShapeData? Shape { get; set; }
    public BuiltPartData? Built { get; set; }
    public float SourceScale { get; set; } = .01f;
    public bool Loop { get; set; } = true;
    public bool InPlace { get; set; }
    public double Speed { get; set; } = 1;
    public List<MotionClipData> MotionClips { get; set; } = new();
    public ActorPathData Path { get; set; } = new();
    public float[] PathOffset { get; set; } = new float[3];
    public TransformAnimationData TransformAnimation { get; set; } = new();
    public string ActorFamily { get; set; } = "";
    /// <summary>A person whose left side is on its left. People of older projects have the sides swapped and keep them.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool TrueSides { get; set; }
    public StaticPoseData? StaticPose { get; set; }
    public PoseCorrectionAnimationData PoseCorrections { get; set; } = new();
    public ObjectAppearanceData Appearance { get; set; } = new();
}

public sealed class MotionClipData
{
    public PropertyAnimationData PropertyAnimation { get; set; } = new();
    public bool IsPlaceholder { get; set; }
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string MotionPath { get; set; } = "";
    public string Name { get; set; } = "Motion";
    public double Start { get; set; }
    public double Duration { get; set; } = 3;
    public double SourceOffset { get; set; }
    public double Speed { get; set; } = 1;
    public double BlendIn { get; set; } = .3;
    public bool Loop { get; set; } = true;
    public bool InPlace { get; set; }
    public float SourceScale { get; set; } = .01f;
    public string? SourceAnimation { get; set; }
}

public sealed class ActorPathData
{
    public float? ProgressOverride { get; set; }
    public bool Enabled { get; set; }
    public List<float[]> Points { get; set; } = new();
    public List<double> PointTimes { get; set; } = new();
    public List<KeyInterpolationData> PointInterpolation { get; set; } = new();
    public double Start { get; set; }
    public double Duration { get; set; } = 8;
    public bool OrientToPath { get; set; } = true;
}

public sealed class CameraTrackData
{
    public float[] PositionCorrection { get; set; } = new float[3];
    public float[] RotationCorrection { get; set; } = new float[3];
    public PropertyAnimationData PropertyAnimation { get; set; } = new();
    public CameraMovementData Movement {get;set;}=new();
    public CameraTrackingData Tracking { get; set; } = new();
    public CameraOpticsData Optics { get; set; } = new();
    public CameraReferenceData Reference { get; set; } = new();
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "Camera A";
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public string? FolderId { get; set; }
    public bool ShowLabel { get; set; } = true;
    public bool Locked { get; set; }
    public List<CameraData> Keys { get; set; } = new();
    public float[] Position { get; set; } = new float[] { 6, 3.2f, 7 };
    public float[] Rotation { get; set; } = new float[3];
    public float FocalLength { get; set; } = 35;
    public float[] Scale { get; set; } = new float[]{1,1,1};
    public TransformAnimationData TransformAnimation { get; set; } = new();
    public List<LensKeyData> LensKeys { get; set; } = new();
    public BuiltPartData? Built { get; set; }
}

public sealed class LensKeyData
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public double Time { get; set; }
    public float Value { get; set; } = 35;
    public KeyInterpolationData Interpolation { get; set; } = new();
}

public sealed class CameraData
{
    public double Time { get; set; }
    public float[] Position { get; set; } = new float[3];
    public float[] Quaternion { get; set; } = new float[] { 0, 0, 0, 1 };
    public float FocalLength { get; set; } = 35;
}
