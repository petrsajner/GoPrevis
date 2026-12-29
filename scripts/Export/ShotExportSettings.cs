using System;
using System.Collections.Generic;
using System.IO;

namespace GoPrevis;

/// <summary>All selected outputs sample the same end-exclusive shot-time range.</summary>
public sealed class ShotExportSettings
{
    public string OutputDirectory { get; set; } = "";
    public int Width { get; set; } = 1920;
    public int Height { get; set; } = 1080;
    public double Fps { get; set; } = 24;
    public double StartSeconds { get; set; }
    public double EndSeconds { get; set; } = 8;
    public bool ExportMp4 { get; set; } = true;
    public bool ExportPngSequence { get; set; } = true;
    public bool IncludeColor { get; set; } = true;
    public bool IncludeDepth { get; set; } = true;
    public bool IncludePose { get; set; } = true;
    public bool IncludeNormal { get; set; }
    public bool IncludeSegmentation { get; set; }
    public bool Depth16Bit { get; set; }
    public bool IncludeNativeRigs { get; set; }
    public string CameraId { get; set; } = "";
    public bool ExportAllCameras { get; set; }
    /// <summary>The scene state to render, empty for the shared scene. Null: the one shown in the editor.</summary>
    public string? StateId { get; set; }
    /// <summary>Leaves out people and animals and what they hold: the empty set, with the same camera.</summary>
    public bool WithoutCharacters { get; set; }
    public float DepthNear { get; set; } = .05f;
    public float DepthFar { get; set; } = 30;
    public float PoseOcclusionTolerance { get; set; } = .18f;

    public int FrameCount => checked((int)Math.Ceiling((EndSeconds-StartSeconds)*Fps-1e-8));
    public double MediaDuration => FrameCount/Fps;
    public double FrameTime(int index)
    {
        if(index<0||index>=FrameCount)throw new ArgumentOutOfRangeException(nameof(index));
        return StartSeconds+index/Fps;
    }
    public IEnumerable<double> FrameTimes()
    {
        for(int i=0;i<FrameCount;i++)yield return FrameTime(i);
    }
    public void Validate(double sceneDuration=double.PositiveInfinity)
    {
        if(string.IsNullOrWhiteSpace(OutputDirectory))throw new ArgumentException("Choose an export folder.");
        _=Path.GetFullPath(OutputDirectory);
        if(Width<2||Height<2)throw new ArgumentOutOfRangeException(nameof(Width),"Export dimensions must be at least 2 pixels.");
        if(ExportMp4&&(Width%2!=0||Height%2!=0))throw new ArgumentException("MP4 requires even image dimensions.");
        if(!double.IsFinite(Fps)||Fps<=0)throw new ArgumentOutOfRangeException(nameof(Fps),"Export frame rate must be positive.");
        if(!double.IsFinite(StartSeconds)||!double.IsFinite(EndSeconds)||StartSeconds<0||EndSeconds<=StartSeconds||EndSeconds>sceneDuration+1e-7)throw new ArgumentException("Choose a positive shot range within the scene duration.");
        if(!ExportMp4&&!ExportPngSequence)throw new ArgumentException("Choose MP4, PNG sequence, or both.");
        if(!IncludeColor&&!IncludeDepth&&!IncludePose&&!IncludeNormal&&!IncludeSegmentation)throw new ArgumentException("Choose at least one render pass.");
        if(!float.IsFinite(DepthNear)||!float.IsFinite(DepthFar)||DepthNear<0||DepthFar<=DepthNear)throw new ArgumentException("Depth far distance must be greater than its nonnegative near distance.");
        if(!float.IsFinite(PoseOcclusionTolerance)||PoseOcclusionTolerance<0)throw new ArgumentException("Pose occlusion tolerance must not be negative.");
        if(FrameCount<1)throw new ArgumentException("The export range contains no frame.");
    }
}
