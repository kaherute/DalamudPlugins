namespace EurekaHero;

internal readonly record struct Window(Set Gear,int Cap,bool Guaranteed)
{
    public bool Valid=>Gear is Set.Low or Set.Alt;
    public string Name=>Gear==Set.Alt?"低装 B":Gear==Set.Low?"低装":"高装";
}
internal readonly record struct Route(int First,int Stable,int[]? Ends,bool NeedsRoll,string? Error,
    int Limit=0,int RiskAt=-1,int Needed=0)
{
    public int Rounds=>Ends?.Length??0;
    public string Category=>Error!=null?"无法开始":NeedsRoll?"次数不定":Limit==0?"无保底轮数":$"模型内最多还需 {Limit} 次";
    public int InferNext(int stacks)
    {
        if(stacks<=0)return 1;
        if(stacks>=16)return 0;
        if(Ends!=null)
            for(int i=0;i<Ends.Length;i++)if(stacks<=Ends[i])return i+2;
        return 2;
    }
    public string Summary(int start)
    {
        if(Error!=null)return Error;
        string gate=Stable==0?$"第 {First} 跳起有机会":First==Stable?$"第 {First} 跳起可达半血":$"第 {First} 跳起有机会，第 {Stable} 跳起最低伤害也够";
        if(NeedsRoll)
        {
            string step=RiskAt==16?"满层续时":$"{RiskAt} → {RiskAt+1} 层";
            return $"{Category} · {step} 需至少 {Needed:N0} 伤害，第 16 跳为 5,472～6,048，可能整轮不涨层";
        }
        if(Limit==0)return "无保底轮数 · 半血门槛可达，但保守回血量可能不足";
        if(start==16)return "续层 · "+gate;
        return $"{Category} · {gate} · 中间伤害估算 {start} → "+string.Join(" → ",Ends??[]);
    }
}

// The survival gate uses the same maximum damage, 2 HP rounding buffer
// and reserve as the live switch. The forecast never grants a live heal.
internal readonly record struct Loadout(int High,int A,int B,int Source,bool HasInstant=true,bool CountInstant=true)
{
    // The entry gate asks what is possible. The displayed midpoint cannot
    // count on an item that may still be cooling down at the time of use.
    public Loadout WithSupplies(Frame f)=>this with {
        HasInstant=f.ExtraHealing && (f.PotionStock!=0 || f.Job==21),
        CountInstant=f.ExtraHealing && f.PotionStock!=0 && f.WaitRecovery
    };
    public int At(int hp,int count)
    {
        if(hp<=0)return 0;
        // floor(base * (10+s) / 10) is injective for nonnegative s.
        int zero=(hp*10+9+Source)/(10+Source);
        return zero*(10+Source)/10==hp ? zero*(10+count)/10 :
            (int)Math.Ceiling(hp*(10+count)/(10.0+Source));
    }
    public int HighAt(int count)=>At(High,count);
    public int Cap(Set set,int count)=>At(set==Set.Alt?B:A,count);
    private static int Minimum(int n)=>378*n+Engine.Margin+3;
    public Window Pick(int n,int count)
    {
        if(n is <5 or >16)return default;
        Window best=default;
        int high=HighAt(count);
        foreach(var set in (ReadOnlySpan<Set>)[Set.Low,Set.Alt])
        {
            int cap=Cap(set,count);
            if(cap<Minimum(n)||cap>high||cap>756*n)continue;
            bool guaranteed=cap<=684*n;
            if(!best.Valid || guaranteed&&!best.Guaranteed ||
               guaranteed==best.Guaranteed && (guaranteed?cap>best.Cap:cap<best.Cap))
                best=new(set,cap,guaranteed);
        }
        return best;
    }
    public int Next(int from,int count,bool certain=false)
    {
        for(int n=Math.Max(5,from);n<=16;n++)
        {
            var pick=Pick(n,count);
            if(pick.Valid&&(!certain||pick.Guaranteed))return n;
        }
        return 0;
    }
    private string Explain(Set set,int k)
    {
        int cap=Cap(set,k),high=HighAt(k),half=(cap+1)/2;
        string name=B>0?(set==Set.Low?"低装 A":"低装 B"):"低装";
        // Largest base with floor(base * (10+k) / 10) <= 2 * max hit.
        int maxBase=((2*Engine.UpperFor(16,true)+1)*10-1)/(10+k);
        if(half>6048)return $"{name} 上限 {cap:N0}，半血需 {half:N0}，第 16 跳最高 6,048，差 {half-6048:N0} 伤害。建议零层低装降到 {maxBase:N0} HP 以内";
        if(cap<Minimum(5))return $"{name} 上限 {cap:N0}，第 5 跳至少需 {Minimum(5):N0} HP 才有安全余量，差 {Minimum(5)-cap:N0} HP";
        if(cap>high)return $"{name} 上限 {cap:N0}，比高装多 {cap-high:N0} HP，请核对套装顺序";
        return $"{name} 没有同时达到半血和安全余量的跳数";
    }
    private string? Blocker(int k)
    {
        string where=k==16?"16 层无法续层":$"无法从 {k} 叠到 {k+1} 层";
        int first=Next(5,k);
        if(first==0)return where+"。"+Explain(Set.Low,k)+(B>0?"。"+Explain(Set.Alt,k):"");
        // Even with minimum opening damage and complete expected regeneration,
        // a fresh round must reach its first eligible hit under the live guard.
        int high=HighAt(k),hp=high;
        for(int n=1;n<=first;n++)
        {
            int need=378*n+(n==first?Engine.Margin:0)+1;
            if(HasInstant && n==first && hp<need)hp=Math.Min(high,hp+high/4);
            if(hp<need)return $"{where}。第 {n} 跳前预计最多 {hp:N0} HP，安全线 {need:N0}，差 {need-hp:N0} HP，请提高高装体力";
            hp=Math.Min(high,hp-342*n+high/10+(n>=5?1200:0));
        }
        return null;
    }
    private int Estimate(int s)
    {
        int hp=HighAt(s);
        bool instant=CountInstant;
        for(int n=1;n<=16 && s<16;n++)
        {
            int hi=HighAt(s);
            var w=Pick(n,s);
            if(w.Valid)
            {
                if(instant && hp<w.Cap && (n>=14||hp<=378*n+Engine.Margin)){hp=Math.Min(hi,hp+hi/4);instant=false;}
                hp=Math.Min(hp,w.Cap);
                if(hp<=378*n+Engine.Margin)break;
            }
            if(hp<=378*n)break;
            hp-=360*n;
            if(w.Valid&&w.Cap<=720*n)s++;
            hi=HighAt(s);
            hp=Math.Min(hi,hp+hi/10+(n>=5?1200:0));
        }
        return s;
    }
    public Route Preview(int s)
    {
        if(s is <0 or >16 || High<=0 || A<=0)
            return new(0,0,null,false,"缺少有效的装备血量，请核对高低装和同步等级后重试");
        // At 15 we need exactly one more gain. A new hit at 16 is a
        // separate renewal request and must not invalidate a stacking run.
        int risk=-1;
        for(int k=s;k<=Math.Max(s,15);k++)
        {
            if(Blocker(k) is {} reason)return new(0,0,null,false,reason);
            if(Next(5,k,true)==0)risk=k;
        }
        var ends=new List<int>();
        for(int at=s;at<16;)
        {
            int end=Estimate(at);
            // Keep an optimistic sequence only to estimate prior attempts
            // after a reload. It never supplies the limit or a promise.
            if(end==at)end=at+1;
            ends.Add(end);
            at=end;
        }
        return new(Next(5,s),Next(5,s,true),ends.ToArray(),risk>=0,null,
            risk<0?RoundBound.Remaining(this,s):0,risk,risk<0?0:(Pick(16,risk).Cap+1)/2);
    }
}

internal sealed partial class Engine
{
    private Loadout measured;
    private Set probe;
    private int measuredParty;
    private double highMismatchAt=-1;
    private int plannedHit=-1,plannedStacks=-1;
    public int AltMax {get;private set;}
    public Route Route {get;private set;}
    public Window Target {get;private set;}
    public string NextWindow {get;private set;}="";
    public string RouteText=>Route==default?"":Route.Summary(baseStacks);
    private void SelectWindow()
    {
        if(Hit==plannedHit && Stacks==plannedStacks)return;
        plannedHit=Hit;plannedStacks=Stacks;
        Target=measured.Pick(Hit,Stacks);
        ProjectedLow=Target.Valid?Target.Cap:measured.Cap(Set.Low,Stacks);
        int next=Hit==0?0:measured.Next(Hit,Stacks);
        NextWindow=Hit==0?"":Target.Valid?$"{Target.Name} {ProjectedLow:N0} · "+(Target.Guaranteed?"最低伤害可达半血":"伤害浮动，可能漏层"):
            next>0?$"保持高装，最早第 {next} 跳可叠":"本轮已无合适的低装窗口";
        if(Hit>0 && !achieved && !halt)
            port.Note($"规划 第 {Hit} 跳 {Stacks} 层 低装={measured.Cap(Set.Low,Stacks)}"+(measured.B>0?$" B={measured.Cap(Set.Alt,Stacks)}":"")+" "+NextWindow);
    }
    private void CheckHighCap(Frame f)
    {
        if(f.Gear!=Set.High || halt || achieved || Math.Abs(measured.HighAt(f.Stacks)-f.Max)<=2)
        {highMismatchAt=-1;return;}
        if(highMismatchAt<0)highMismatchAt=now;
        if(now-highMismatchAt<.25)return;
        Forget();Hold($"高装上限变动，实测 {f.Max}，预计 {measured.HighAt(f.Stacks)}，下轮重新实测");
    }
}
