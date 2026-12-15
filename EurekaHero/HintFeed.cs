namespace EurekaHero;

// Keep the stock width for short text. Extend the middle of the strip before scaling long text.
internal readonly record struct HintLayout(float Width,float IconLeft,float IconSize,float TextOffset,float Factor)
{
    public static HintLayout Fit(float scale,float naturalWidth,bool icon,float screen)
    {
        float side=icon?24*scale:0;
        float lead=icon?side+5*scale:0;
        float room=Math.Min(640*scale,screen-20);
        float width=Math.Min(room,Math.Max(512*scale,naturalWidth+lead+32*scale));
        float factor=Math.Min(1,(width-32*scale-lead)/Math.Max(naturalWidth,.01f));
        return new(width,-(lead+naturalWidth*factor)/2,side,lead/2,factor);
    }
}

internal readonly record struct HintFrame(CenterLine Line,double End,float Offset,float Progress)
{
    internal double Left(double now)=>End-now;
}

internal sealed class HintFeed
{
    internal const int Capacity=5;
    internal const double StandardLife=3.75, Rise=.145;
    internal const string WarningPreview="预警 HP 5249 ≤ 第 15 跳上限 5670，尝试取消文理双刃剑（预览）";
    private static readonly string[] Examples=[
        "高 17843 / 低装 3010，等待满血和技能就绪（预览）",WarningPreview,"未及时确认取消，等待无敌实际生效（预览）",
        "无敌已生效，继续监护双刃剑。（预览）","双刃剑已消失，已回高装。（预览）",
        "叠层完成，请重登取回超越之力。（预览）"];
    private readonly List<Row> rows=new(Capacity);
    private int sample;
    private double sampleTime;
    private sealed class Row(CenterLine line)
    {
        public readonly CenterLine Line=line;
        public double End=line.Since+line.Life;
        private double pushed=line.Since;
        private float from,progress;
        private int target;
        public float Offset(double t)
        {
            float rest=(float)Math.Clamp(1-(t-pushed)/Rise,0,1);
            return target-(target-from)*rest*rest*rest;
        }
        public float Progress(double t)=>progress+(1-progress)*(float)Math.Clamp((t-pushed)/Math.Max(.001,End-pushed),0,1);
        public void Push(double t,int above)
        {
            // Preserve the current animation phase when shortening a live row.
            progress=Progress(t);
            from=Line.Since==t?above:Math.Max(above-1.12f,Offset(t));
            if(pushed==t && Line.Since<t)from=above-1;
            target=above;pushed=t;
            End=Math.Min(End,t+(above switch {1=>2.80,2=>2.05,3=>1.34,_=>.78}));
        }
    }
    public void Clear(){lock(rows){rows.Clear();sample=0;}}
    public bool TryReady(double now)
    {
        lock(rows)
        {
            Expire(now);
            if(sample!=0||rows.Count!=0)return false;
            Insert(new(StartReadiness.Prompt,now,3.2));
            return true;
        }
    }
    public void HideReady()
    {
        lock(rows)rows.RemoveAll(static r=>r.Line.Text==StartReadiness.Prompt);
    }
    private void Expire(double now)
    {
        for(int i=rows.Count-1;i>=0;i--)if(rows[i].End<=now)rows.RemoveAt(i);
    }
    private void Insert(CenterLine line)
    {
        Expire(line.Since);
        if(rows.Count==Capacity)rows.RemoveAt(0);
        for(int i=0;i<rows.Count;i++)rows[i].Push(line.Since,rows.Count-i);
        rows.Add(new(line));
    }
    public void Show(CenterLine line)
    {
        lock(rows)
        {
            sample=0;
            if(!line.Preview)
            {
                rows.RemoveAll(static r=>r.Line.Preview);
            }
            Insert(line);
        }
    }
    public void Series(double now)
    {
        lock(rows)
        {
            rows.Clear();sampleTime=now;sample=1;
            Insert(new(Examples[0],now,StandardLife,true));
        }
    }
    public void Adjust(double now)
    {
        lock(rows)
        {
            Expire(now);
            if(rows.Count>0&&rows[^1].Line.Preview&&rows[^1].End>now+.45)return;
            rows.Clear();sample=0;
            Insert(new(WarningPreview,now-.7,StandardLife,true));
        }
    }
    public int Snapshot(double now,Span<HintFrame> output)
    {
        lock(rows)
        {
            while(sample>0&&sample<Examples.Length&&now>=sampleTime+sample*.38)
            {
                Insert(new(Examples[sample],sampleTime+sample*.38,StandardLife,true));
                if(++sample==Examples.Length)sample=0;
            }
            Expire(now);
            for(int i=0;i<rows.Count;i++)
            {
                var r=rows[i];
                output[i]=new(r.Line,r.End,r.Offset(now),r.Progress(now));
            }
            return rows.Count;
        }
    }
}
