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
    public double Fps { get; private set; } = 24;
    public double Span => End - Start;
    public double MinimumSpan => Math.Min(Maximum-Minimum,1.0/Fps);
    public bool IsShotRange => Math.Abs(Start)<1e-7&&Math.Abs(End-Duration)<1e-7&&Minimum==0&&Math.Abs(Maximum-Duration)<1e-7;
    public event Action? Changed;

    public void SetDocument(double duration,double fps)
    {
        duration=double.IsFinite(duration)?Math.Max(duration,.001):8;fps=fps>0?fps:24;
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
        Minimum=Math.Min(0,from);Maximum=Math.Max(Duration,to);
        SetWindow(Minimum,Maximum,true);
    }
    /// <param name="beyond">How far the window may reach over the ends of the shot, so that the first and the last key do not stick to the edge.</param>
    public void SetWindow(double from,double to,bool force=false,double beyond=0)
    {
        if(!double.IsFinite(from)||!double.IsFinite(to))return;
        double low=Minimum-beyond,high=Maximum+beyond,span=Math.Clamp(to-from,Math.Max(.000001,MinimumSpan),Math.Max(.000001,high-low));
        from=Math.Clamp(from,low,Math.Max(low,high-span));to=from+span;
        if(!force&&Math.Abs(Start-from)<1e-10&&Math.Abs(End-to)<1e-10)return;
        Start=from;End=to;Changed?.Invoke();
    }
    public void Pan(double delta){if(double.IsFinite(delta))SetWindow(Start+delta,End+delta,beyond:Math.Max(Beyond,Span*.5));}
    double Beyond=>Math.Max(0,Math.Max(Minimum-Start,End-Maximum));
    public void Zoom(double factor,double pivot)
    {
        if(!double.IsFinite(factor)||factor<=0||!double.IsFinite(pivot))return;
        double ratio=Math.Clamp((pivot-Start)/Math.Max(1e-9,Span),0,1);
        double span=Math.Clamp(Span*factor,Math.Max(.000001,MinimumSpan),Math.Max(Span,Maximum-Minimum));
        SetWindow(pivot-span*ratio,pivot+span*(1-ratio),beyond:Beyond);
    }
    public bool FitKeys(IEnumerable<double> times)
    {
        var keys=times.Where(double.IsFinite).Where(t=>t>=0&&t<=Duration).ToArray();if(keys.Length==0)return false;
        Minimum=0;Maximum=Duration;double from=keys.Min(),to=keys.Max();
        double span=Math.Max(to-from,Math.Min(Duration,Math.Max(.5,8.0/Fps))),padding=Math.Max(2.0/Fps,span*.12);
        double centre=(from+to)*.5;SetWindow(centre-span*.5-padding,centre+span*.5+padding,true,padding);return true;
    }
}
