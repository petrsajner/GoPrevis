using System;
using System.Collections.Generic;

namespace GoPrevis;

public sealed class AiScenePlan
{
    public string Summary {get;set;}="";
    public double Duration {get;set;}
    public double Fps {get;set;}
    public int Width {get;set;}
    public int Height {get;set;}
    public SceneSettingsData? SceneSettings {get;set;}
    public string ActiveCameraId {get;set;}="";
    public List<string> RemoveIds {get;set;}=new();
    public List<AiPropertyKey> ScenePropertyKeys {get;set;}=new();
    public List<AiObject> Objects {get;set;}=new();
    public List<AiCamera> Cameras {get;set;}=new();
    /// <summary>The complete cut in the order it plays. Null keeps the shots as they are.</summary>
    public List<AiShot>? Shots {get;set;}
}
public sealed class AiShot
{
    public string Id {get;set;}="";
    public string Name {get;set;}="";
    public string CameraId {get;set;}="";
    /// <summary>Seconds of the scene.</summary>
    public double Start {get;set;}
    public double End {get;set;}
    /// <summary>Null keeps the state of an existing shot, empty is the shared scene.</summary>
    public string? StateId {get;set;}
    /// <summary>Null keeps the notes of an existing shot.</summary>
    public string? Notes {get;set;}
}
public sealed class AiPropertyKey
{
    public string Path {get;set;}="";
    public double Time {get;set;}
    public double Value {get;set;}
    public string Easing {get;set;}="Linear";
}
public sealed class AiObject
{
    public string TravelFacing {get;set;}="Forward";
    public string PathTiming {get;set;}="Authored";
    public string Id {get;set;}="";
    public string AssetId {get;set;}="";
    public string SourceObjectId {get;set;}="";
    public string SourcePart {get;set;}="";
    /// <summary>A complete copy: values, keys and, for a group, everything in it.</summary>
    public string CopyObjectId {get;set;}="";
    public AiShape? Shape {get;set;}
    public AiExtrusionProfile? Profile {get;set;}
    public AiMeshGeometry? Geometry {get;set;}
    public string Name {get;set;}="";
    public float[] Position {get;set;}=Array.Empty<float>();
    public float[] Rotation {get;set;}=Array.Empty<float>();
    public float[] Scale {get;set;}=Array.Empty<float>();
    public float[] Color {get;set;}=Array.Empty<float>();
    public float[] PathOffset {get;set;}=Array.Empty<float>();
    public string PoseId {get;set;}="";
    public string PlaceOnId {get;set;}="";
    public bool ReplaceMotions {get;set;}
    public List<AiMotion> Motions {get;set;}=new();
    public bool ReplacePath {get;set;}
    public bool OrientToPath {get;set;}=true;
    public List<AiPathPoint> Path {get;set;}=new();
    public List<AiKey> Keys {get;set;}=new();
    public bool ReplaceKeys {get;set;}
    public bool ReplacePoseKeys {get;set;}
    public List<AiPoseKey> PoseKeys {get;set;}=new();
    public SceneLightData? Light {get;set;}
    public ObjectLinkData? Link {get;set;}
    public ObjectParentData? Parent {get;set;}
    /// <summary>Null keeps what the object belongs to, empty takes it out into the world.</summary>
    public string? ParentId {get;set;}
    public List<AiFollow> Follows {get;set;}=new();
    public List<AiHandOver> HandOvers {get;set;}=new();
    public List<AiReach> Reaches {get;set;}=new();
    public List<AiPropertyKey> PropertyKeys {get;set;}=new();
}
public sealed class AiShape
{
    public string Type {get;set;}="dome";
    public List<AiShapeValue> Values {get;set;}=new();
}
public sealed class AiShapeValue
{
    public string Name {get;set;}="";
    public double Value {get;set;}
}
public sealed class AiFollow
{
    public string Axis {get;set;}="Y";
    /// <summary>Empty disconnects the axis.</summary>
    public string SourceId {get;set;}="";
    public string Point {get;set;}="top";
    /// <summary>Null keeps the object where it stands.</summary>
    public double? Offset {get;set;}
    public bool Overwrite {get;set;}
}
public sealed class AiReach
{
    /// <summary>LeftHand or RightHand; empty takes the closer one.</summary>
    public string Hand {get;set;}="";
    public double Time {get;set;}
    public string TargetId {get;set;}="";
    public string Bone {get;set;}="";
    public string Part {get;set;}="";
    public float[] Position {get;set;}=Array.Empty<float>();
    public double? From {get;set;}
    public double? Until {get;set;}
    public double? Back {get;set;}
    public bool Lean {get;set;}=true;
    public string Easing {get;set;}="Ease in/out";
}
public sealed class AiHandOver
{
    public string Action {get;set;}="Attach";
    public double Time {get;set;}
    public string TargetId {get;set;}="";
    public string Bone {get;set;}="";
    public string Part {get;set;}="";
    public double? Until {get;set;}
    public float[] Position {get;set;}=Array.Empty<float>();
    public float[] Rotation {get;set;}=Array.Empty<float>();
    public bool InheritRotation {get;set;}=true;
    public bool KeepMotion {get;set;}
}
public sealed class AiPathPoint
{
    public double Time {get;set;}
    public float[] Position {get;set;}=Array.Empty<float>();
    public string Easing {get;set;}="Linear";
}
public sealed class AiKey
{
    public string Channel {get;set;}="Position";
    public double Time {get;set;}
    public float[] Value {get;set;}=Array.Empty<float>();
    public string Easing {get;set;}="Linear";
}
public sealed class AiPoseKey
{
    public string Bone {get;set;}="Head";
    public double Time {get;set;}
    public float[] Value {get;set;}=Array.Empty<float>();
    public string Easing {get;set;}="Linear";
}
public sealed class AiMotion
{
    public string MotionId {get;set;}="";
    public double Start {get;set;}
    public double Duration {get;set;}=3;
    public double Speed {get;set;}=1;
    public double SourceIn {get;set;}
    public double BlendIn {get;set;}=.3;
    public bool Loop {get;set;}=true;
    public bool InPlace {get;set;}=true;
}
public sealed class AiCamera
{
    public string Intent {get;set;}="Auto";
    public AiCameraMovement? Movement {get;set;}
    public string Id {get;set;}="";
    public string Name {get;set;}="";
    public float[] Position {get;set;}=Array.Empty<float>();
    public float[] Rotation {get;set;}=Array.Empty<float>();
    public float[] LookAtPoint {get;set;}=Array.Empty<float>();
    public float FocalLength {get;set;}=35;
    public string TargetId {get;set;}="";
    public bool Follow {get;set;}
    public bool LookAt {get;set;}
    public bool RelativeOffsets {get;set;}=true;
    public float[] FollowOffset {get;set;}=new[]{0f,2f,6f};
    public float[] LookAtOffset {get;set;}=new[]{0f,.8f,0f};
    public double Smoothness {get;set;}
    public bool ReplaceKeys {get;set;}
    public List<AiKey> Keys {get;set;}=new();
    public List<AiPropertyKey> PropertyKeys {get;set;}=new();
}

public sealed class AiCameraMovement
{
    public string Mode {get;set;}="Orbit";
    public string TargetId {get;set;}="";
    public float[] TargetPosition {get;set;}=new float[3];
    public float[] TargetOffset {get;set;}=new[]{0f,.8f,0f};
    public bool AimAtTarget {get;set;}=true;
    public double Start {get;set;}
    public double Duration {get;set;}=8;
    public float Radius {get;set;}=8;
    public float StartAngleDegrees {get;set;}
    public float OrbitDegrees {get;set;}=360;
    public float StartHeight {get;set;}=2;
    public float EndHeight {get;set;}=2;
    public string Easing {get;set;}="Linear";
    public string PathTiming {get;set;}="Smooth authored";
    public List<AiPathPoint> Path {get;set;}=new();
    public List<AiPathPoint> AimPath {get;set;}=new();
    public string AimPathTiming {get;set;}="Smooth authored";
}
