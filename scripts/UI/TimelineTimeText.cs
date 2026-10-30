using System;
using System.Globalization;

namespace GoPrevis;

public static class TimelineTimeText
{
    public static string Label(double time,double visibleSpan)
    {
        int decimals=visibleSpan<.5?3:visibleSpan<5?2:visibleSpan<30?1:0;
        string sign=time<0?"−":"";time=Math.Abs(time);
        double rounded=Math.Round(time,decimals);string fraction=decimals>0?"."+new string('0',decimals):"";
        return rounded>=60?sign+((int)(rounded/60)).ToString(CultureInfo.InvariantCulture)+":"+(rounded%60).ToString("00"+fraction,CultureInfo.InvariantCulture):sign+rounded.ToString("0"+fraction,CultureInfo.InvariantCulture)+"s";
    }
}
