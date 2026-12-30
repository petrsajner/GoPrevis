using Godot;
using System;

namespace GoPrevis;

/// <summary>A compact AE-style overview, with independently draggable window ends.</summary>
public partial class TimelineNavigator : Control
{
    public TimelineNavigationRange Range = null!;
    public Func<double>? Playhead;
    public Func<(bool Enabled, double Start, double End)>? WorkArea;
    public Action? WorkAreaBeginEdit;
    public Action<double, double>? WorkAreaChanged;
    enum DragPart { None,Window,Start,End,WorkIn,WorkOut }
    DragPart _drag;
    float _pointerStart;
    double _from,_to,_workStart,_workEnd,_lastPlayhead=double.NaN;
    /// <summary>Where time is shown. The lanes above use the same column.</summary>
    public Func<Rect2>? Column;
    Rect2 Track=>Column?.Invoke() is {} column?new(column.Position.X,7,Math.Max(1,column.Size.X),10):new(8,7,Math.Max(1,Size.X-16),10);
    float X(double t)=>Track.Position.X+(float)((t-Range.Minimum)/Math.Max(1e-9,Range.Maximum-Range.Minimum))*Track.Size.X;
    double Seconds(float x)=>Range.Minimum+(x-Track.Position.X)/Track.Size.X*(Range.Maximum-Range.Minimum);
    internal Rect2 WindowRect{get{float from=Math.Max(Track.Position.X,Math.Min(X(Range.Start),Track.End.X-2)),to=Math.Max(from+2,Math.Min(X(Range.End),Track.End.X));return new(from,4,to-from,16);}}
    public override void _Ready()
    {
        CustomMinimumSize=new Vector2(110,24);MouseFilter=MouseFilterEnum.Stop;FocusMode=FocusModeEnum.All;
        TooltipText="Time navigator: drag the highlighted window to pan, or drag either end to zoom. When Work Area is enabled, drag the amber top brackets to trim In/Out (B / N).";
        Range.Changed+=QueueRedraw;
    }
    public override void _ExitTree(){if(Range!=null)Range.Changed-=QueueRedraw;}
    public override void _Process(double delta)
    {double time=Playhead?.Invoke()??0;if(time!=_lastPlayhead){_lastPlayhead=time;QueueRedraw();}}
    public override void _Draw()
    {
        if(Range==null)return;
        DrawRect(new Rect2(Vector2.Zero,Size),new Color("16171c"));
        DrawRect(Track,new Color("34333e"));
        var window=WindowRect;DrawRect(window,new Color("65527f"));DrawRect(window,new Color("a78bcf"),false,1);
        foreach(float edge in new[]{window.Position.X,window.End.X})DrawRect(new Rect2(edge-2,5,4,14),new Color("c1a9e7"));
        if(WorkArea?.Invoke() is {Enabled:true} area)
        {
            float inX=Math.Clamp(X(area.Start),Track.Position.X,Track.End.X);
            float outX=Math.Clamp(X(area.End),Track.Position.X,Track.End.X);
            if(outX>inX)
            {
                DrawRect(new Rect2(inX,1,outX-inX,3),new Color("e3b963"));
                DrawRect(new Rect2(inX-2,0,4,7),new Color("f4d282"));
                DrawRect(new Rect2(outX-2,0,4,7),new Color("f4d282"));
            }
        }
        float head=X(Playhead?.Invoke()??0);if(head>=Track.Position.X&&head<=Track.End.X)DrawLine(new(head,2),new(head,22),new Color("efe3ff"),1.5f);
    }
    public override void _GuiInput(InputEvent input)
    {
        if(input is not InputEventMouseButton{Pressed:true} mouse)return;
        GrabFocus();
        if(mouse.ButtonIndex is MouseButton.WheelUp or MouseButton.WheelDown)
        {Range.Zoom(mouse.ButtonIndex==MouseButton.WheelUp?.8:1.25,Math.Clamp(Seconds(mouse.Position.X),Range.Start,Range.End));AcceptEvent();return;}
        if(mouse.ButtonIndex!=MouseButton.Left||mouse.Position.X<Track.Position.X-8)return;
        var window=WindowRect;_pointerStart=mouse.Position.X;_from=Range.Start;_to=Range.End;
        if(WorkArea?.Invoke() is {Enabled:true} area && mouse.Position.Y<=8)
        {
            float inX=X(area.Start),outX=X(area.End);
            if(Math.Abs(mouse.Position.X-inX)<=7){_workStart=area.Start;_workEnd=area.End;_drag=DragPart.WorkIn;WorkAreaBeginEdit?.Invoke();AcceptEvent();return;}
            if(Math.Abs(mouse.Position.X-outX)<=7){_workStart=area.Start;_workEnd=area.End;_drag=DragPart.WorkOut;WorkAreaBeginEdit?.Invoke();AcceptEvent();return;}
        }
        if(Math.Abs(mouse.Position.X-window.Position.X)<=7)_drag=DragPart.Start;
        else if(Math.Abs(mouse.Position.X-window.End.X)<=7)_drag=DragPart.End;
        else if(window.HasPoint(mouse.Position))_drag=DragPart.Window;
        else{double centre=Seconds(mouse.Position.X);Range.SetWindow(centre-Range.Span*.5,centre+Range.Span*.5);_from=Range.Start;_to=Range.End;_drag=DragPart.Window;}
        AcceptEvent();
    }
    public override void _Input(InputEvent input)
    {
        if(_drag==DragPart.None)return;
        if(input is InputEventMouseMotion motion)
        {
            var at=GetGlobalTransformWithCanvas().AffineInverse()*motion.Position;
            double change=(at.X-_pointerStart)/Track.Size.X*(Range.Maximum-Range.Minimum);
            if(_drag==DragPart.WorkIn)WorkAreaChanged?.Invoke(Math.Clamp(_workStart+change,0,_workEnd-Range.MinimumSpan),_workEnd);
            else if(_drag==DragPart.WorkOut)WorkAreaChanged?.Invoke(_workStart,Math.Clamp(_workEnd+change,_workStart+Range.MinimumSpan,Range.Maximum));
            else if(_drag==DragPart.Window)Range.SetWindow(_from+change,_to+change);
            else if(_drag==DragPart.Start)Range.SetWindow(Math.Clamp(_from+change,Range.Minimum,_to-Range.MinimumSpan),_to);
            else Range.SetWindow(_from,Math.Clamp(_to+change,_from+Range.MinimumSpan,Range.Maximum));
            GetViewport().SetInputAsHandled();
        }
        else if(input is InputEventMouseButton{ButtonIndex:MouseButton.Left,Pressed:false}){_drag=DragPart.None;GetViewport().SetInputAsHandled();}
    }
}
