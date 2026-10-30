using System;
using System.Collections.Generic;
using System.Linq;

namespace GoPrevis;

/// <summary>View-only time navigation shared by every animation panel.</summary>
public sealed class TimelineNavigationRange
{
    public double Start { get; private set; }
    public double End { get; private set; } = 8;
    public double Minimum { get; private set; }
    public double Maximum { get; private set; } = 8;
    public double Duration { get; private set; } = 8;
    public int Fps { get; private set; } = 24;
    public double Span => End - Start;
    public double MinimumSpan => Math.Min(Maximum-Minimum,1.0/Math.Max(1,Fps));
    public bool IsShotRange => Math.Abs(Start)<1e-7&&Math.Abs(End-Duration)<1e-7&&Minimum==0&&Math.Abs(Maximum-Duration)<1e-7;
    public event Action? Changed;

    public void SetDocument(double duration,int fps)
    {
        duration=double.IsFinite(duration)?Math.Clamp(duration,.001,600):8;fps=Math.Clamp(fps,1,120);
        if(Math.Abs(Duration-duration)<1e-9&&fps==Fps)return;
        bool fit=IsShotRange;double oldDuration=Duration;Duration=duration;Fps=fps;
        if(fit){Minimum=0;Maximum=Duration;Start=0;End=Duration;Changed?.Invoke();return;}
        Minimum=Math.Min(0,Minimum);Maximum=Math.Abs(Maximum-oldDuration)<1e-7?Duration:Math.Max(Duration,Maximum);
        SetWindow(Start,End,true);
    }
    public void FitShot()
    {Minimum=0;Maximum=Duration;Start=0;End=Duration;Changed?.Invoke();}
    public void FitSource(double from,double to)
    {
        if(!double.IsFinite(from)||!double.IsFinite(to))return;
        Minimum=Math.Min(0,Math.Clamp(from,-600,600));Maximum=Math.Max(Duration,Math.Clamp(to,0,600));
        SetWindow(Minimum,Maximum,true);
    }
    public void SetWindow(double from,double to,bool force=false)
    {
        if(!double.IsFinite(from)||!double.IsFinite(to))return;
        double span=Math.Clamp(to-from,Math.Max(.000001,MinimumSpan),Math.Max(.000001,Maximum-Minimum));
        from=Math.Clamp(from,Minimum,Math.Max(Minimum,Maximum-span));to=from+span;
        if(!force&&Math.Abs(Start-from)<1e-10&&Math.Abs(End-to)<1e-10)return;
        Start=from;End=to;Changed?.Invoke();
    }
    public void Pan(double delta){if(double.IsFinite(delta))SetWindow(Start+delta,End+delta);}
    public void Zoom(double factor,double pivot)
    {
        if(!double.IsFinite(factor)||factor<=0||!double.IsFinite(pivot))return;
        double ratio=Math.Clamp((pivot-Start)/Math.Max(1e-9,Span),0,1);
        double span=Math.Clamp(Span*factor,Math.Max(.000001,MinimumSpan),Maximum-Minimum);
        SetWindow(pivot-span*ratio,pivot+span*(1-ratio));
    }
    public bool FitKeys(IEnumerable<double> times)
    {
        var keys=times.Where(double.IsFinite).Where(t=>t>=0&&t<=Duration).ToArray();if(keys.Length==0)return false;
        Minimum=0;Maximum=Duration;double from=keys.Min(),to=keys.Max();
        double span=Math.Max(to-from,Math.Min(Duration,Math.Max(.5,8.0/Fps))),padding=Math.Max(2.0/Fps,span*.12);
        double centre=(from+to)*.5;SetWindow(centre-span*.5-padding,centre+span*.5+padding,true);return true;
    }
}
