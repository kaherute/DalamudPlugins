namespace EurekaHero;

// A request being accepted does not mean the inventory has changed.
// Only preparation uses this gate. The timed swaps after Edge keep their existing cadence.
internal sealed class SwapFeedback
{
    public Set Goal {get;private set;}
    public int Number {get;private set;}
    public int Tries {get;private set;}
    public double Started {get;private set;}
    public string? GameReason {get;private set;}
    public bool Dialog {get;private set;}
    public bool Acknowledged {get;private set;}
    private double next;
    public void Clear()
    {
        Goal=Set.Other;Number=Tries=0;next=Started=0;
        Dialog=Acknowledged=false;GameReason=null;
    }
    public bool Waiting=>Goal!=Set.Other;
    public void Target(Set goal,int number,double now)
    {
        if(goal==Goal && number==Number)return;
        Clear();Goal=goal;Number=number;Started=now;
    }
    public bool Send(double now)
    {
        if(!Waiting||Dialog||GameReason!=null||Tries>=4||now<next)return false;
        next=now+(++Tries switch {1=>.70,2=>1.18,_=>1.55});
        return true;
    }
    public bool SawDialog()
    {
        if(!Waiting||Dialog)return false;
        Dialog=true;return true;
    }
    public bool Error(string? why)
    {
        if(!Waiting||Tries==0||why==null||GameReason!=null)return false;
        GameReason=why;return true;
    }
    public bool Ack()
    {
        if(!Waiting||Tries==0||Acknowledged)return false;
        Acknowledged=true;return true;
    }
    public string Describe(Set current,string? difference,bool inBag=false)
    {
        string goal=Goal==Set.High?"高装":"低装";
        string status=GameReason??(Dialog?"游戏有确认窗口，请先处理":
            Acknowledged?"游戏提示已换装，实际穿着与登记不符":"未收到换装成功或明确报错");
        string detail=current==Set.Other&&difference!=null?"，"+difference:current switch
        {
            Set.High=>"，仍穿高装",Set.Low=>"，仍穿低装",_=>""
        };
        if(GameReason==null&&!Dialog&&difference=="主手不符")
            status+=inBag?"。目标主手在背包，请右键选择「放入兵装库」":
                "。请手动装备目标主手，若退回背包，请右键选择「放入兵装库」";
        return $"{Number} 号{goal}未确认{detail}。{status}。未发动双刃剑。";
    }
    // CN client LogMessage table. No player-generated text, chat, or dialog content is persisted.
    public static string? Explain(uint id)=>id switch
    {
        709 or 722 or 747 or 759 or 762 or 785=>"游戏提示兵装库已满",
        760=>"游戏提示缺少必要装备",
        708=>"游戏提示现在无法更换装备",
        710=>"游戏提示请先装备主手武器",
        703 or 714=>"游戏提示当前职业不能装备该物品",
        707 or 1252=>"游戏提示等级不足",
        702 or 713 or 798 or 4271=>"游戏提示装备或部位不匹配",
        1906 or 1907=>"游戏提示仅部分装备切换成功",
        _=>null
    };
    public static string? ExplainToast(string text)
    {
        if(text.Contains("兵装库")&&(text.Contains("满")||text.Contains("空间不足")))return Explain(759);
        if(text.Contains("缺少必要的装备")||text.Contains("缺少一部分装备"))return Explain(760);
        if(text.Contains("现在无法更换装备"))return Explain(708);
        if(text.Contains("主手")&&text.Contains("没有发现"))return "游戏提示找不到登记的主手";
        if(text.Contains("无法装备")||text.Contains("无法更改套装"))return "游戏提示无法装备或更改套装";
        return null;
    }

    public static string? Verify(int number,string label,int free,int wornCount,ReadOnlySpan<uint> held,uint one,uint two=0)
    {
        int need=(one!=0?1:0)+(two!=0?1:0);
        int missing=wornCount-need-free;
        if(missing>0)return $"{number} 号套装需要在兵装库的{label}栏再腾出 {missing} 格";
        if(one!=0 && !held.Contains(one) || two!=0 && (!held.Contains(two)||one==two && held.Count(two)<2))
            return $"{number} 号套装的{label}未在已装备物品或兵装库中找到，请核对数量与品质";
        return null;
    }
}
