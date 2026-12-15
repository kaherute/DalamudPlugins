namespace EurekaHero;

internal readonly record struct StartPlan(Route Path,int Next,bool Inferred,bool Measured)
{
    public string Label=>Button(Next);
    public static string Button(int number)
    {
        if(number==0)return "双刃剑续层";
        const string digits="零一二三四五六七八九";
        string count=number switch
        {
            >0 and <10=>digits[number].ToString(),
            >=10 and <100=>(number<20?"":digits[number/10].ToString())+"十"+(number%10==0?"":digits[number%10].ToString()),
            _=>number.ToString()
        };
        return $"开始第{count}次叠层";
    }
    public string Progress=>Next==0?"续层":Path.Error!=null?"":(Inferred?$"推测已叠 {Next-1} 次":$"已发动 {Next-1} 次")+
        (Path.Limit>0&&!Inferred?$" · 模型内共不超过 {Next-1+Path.Limit} 次":"");
}

internal sealed partial class Engine
{
    // Attempts and calibration have different lifetimes. Gear changes, a test,
    // a refused action or a change in party bonus do not spend a round.
    private int attempts,highest,requestedRound;
    private bool guessedHistory;
    private Frame owner;
    private double expires;
    private (Frame Sample,Loadout Caps)? verified;
    private (Loadout Caps,int Stacks,int Attempts,bool Measured)? planKey;
    private StartPlan idlePlan;

    public void ResetSeries()
    {
        attempts=highest=0;guessedHistory=false;verified=null;planKey=null;
        Forget();
    }
    private void ObserveSeries(Frame f)
    {
        if(attempts==0)return;
        if(f.Player!=owner.Player || f.Job!=owner.Job || f.Zone!=owner.Zone ||
           f.Time<owner.Time || f.Time>expires || f.Stacks<highest || f.Hp<=0)
        {attempts=highest=0;guessedHistory=false;return;}
        RecordStacks(f);
    }
    private void RecordStacks(Frame f)
    {
        if(attempts==0)return;
        highest=Math.Max(highest,f.Stacks);
        if(f.Stacks>0&&float.IsFinite(f.StackTime)&&f.StackTime>0)
            expires=f.Time+f.StackTime+1;
    }
    private void CountEdge(Frame f)
    {
        if(Renew){Round=0;return;}
        Round=requestedRound>0?requestedRound:Math.Max(1,attempts+1);
        if(attempts==0)guessedHistory=Round>1;
        attempts=Round;owner=f;highest=f.Stacks;expires=f.Time+900;
        RecordStacks(f);
        port.Note($"双刃剑已生效，本次计为第 {Round} 次，起始 {baseStacks} 层");
    }
    public StartPlan Plan(Frame f,Loadout preview)
    {
        ObserveSeries(f);
        bool fromTest=false;
        if(verified is {} v)
        {
            var a=v.Sample;
            int expected=f.Gear==Set.High?v.Caps.HighAt(f.Stacks):v.Caps.Cap(f.Gear,f.Stacks);
            if(f.Player!=a.Player||f.Job!=a.Job||f.Zone!=a.Zone||f.PartyBonus!=a.PartyBonus||f.Meal!=a.Meal||
                f.SetKey!=a.SetKey||f.HasAlt!=a.HasAlt||f.Echo||f.Hp<=0||f.Time<a.Time||f.Time-a.Time>900||
                f.Stacks<a.Stacks || (f.Gear!=Set.Other && Math.Abs(f.Max-expected)>2))
                verified=null;
            else {preview=v.Caps;fromTest=true;}
        }
        preview=preview.WithSupplies(f);
        var key=(preview,f.Stacks,attempts,fromTest);
        if(planKey==key)return idlePlan;
        var path=preview.Preview(f.Stacks);
        bool infer=attempts==0&&f.Stacks is >0 and <16;
        int next=f.Stacks==16?0:infer?preview.Preview(0).InferNext(f.Stacks):attempts+1;
        planKey=key;
        return idlePlan=new(path,next,infer||guessedHistory,fromTest);
    }
}
