namespace EurekaHero;

// The UI consumes completed engine updates. It never submits requests or changes timing.
internal sealed partial class Engine
{
    private string? warningNotice,phaseNotice,haltNotice;
    internal HintState HintState=>new(Phase,Round,Renew,achieved,halt,TestOnly,
        High:HiMax,Low:LoMax,Warning:warningNotice,PhaseText:phaseNotice,HaltText:haltNotice);
}

internal readonly record struct HintState(Stage Phase,int Round=0,bool Renew=false,bool Achieved=false,
    bool Halt=false,bool Test=false,bool Manual=false,bool Pause=false,int High=0,int Low=0,
    string? Warning=null,string? PhaseText=null,string? HaltText=null);

internal static class EchoGuide
{
    public const string Prompt="，请点「快速返回标题画面」，重登取回超越之力。";
    public static bool Needed(Frame f)=>Engine.Allowed(f.Zone)&&f.Stacks==16&&!f.Echo&&
        f.Gear==Set.High&&TitleRequest.Eligible(f);
    public static string Complete(Frame f,bool renew)=>(renew?"续层已确认":"叠层完成")+
        (Needed(f)?Prompt:"，已回高装。");
}

internal readonly record struct CenterLine(string Text,double Since,double Life,bool Preview=false)
{
    public bool Visible(double now)=>Text!=null && now>=Since && now<Since+Life;
}

internal sealed class CenterHints
{
    internal readonly HintFeed Feed=new();
    private HintState prior;
    private bool began,alert,announcedReady;
    private (uint Player,uint Job,uint Zone) owner;
    public CenterLine Current {get;private set;}
    public void Clear()
    {
        Feed.Clear();Current=default;prior=default;owner=default;
        began=alert=announcedReady=false;
    }
    public void Ready(double now,bool eligible)
    {
        if(!eligible)
        {
            if(announcedReady)Feed.HideReady();
            announcedReady=false;
            return;
        }
        // Let an alert, result, or settings preview finish before showing an idle prompt.
        if(!announcedReady)announcedReady=Feed.TryReady(now);
    }
    public void Preview(double now)
    {
        if(prior.Phase!=Stage.Off)return;
        Current=new(HintFeed.WarningPreview,now,HintFeed.StandardLife,true);
        Feed.Show(Current);
    }
    public void Begin(Frame f,HintState state)
    {
        Clear();
        owner=(f.Player,f.Job,f.Zone);prior=state;
    }
    public void Observe(Frame f,HintState state)
    {
        if(owner!=(f.Player,f.Job,f.Zone)||f.Hp<=0){Clear();return;}
        var old=prior;prior=state;
        if(old.Phase==Stage.Off)return;
        bool changed=old.Phase!=state.Phase;
        void Show(string text,double life=HintFeed.StandardLife)
        {
            Current=new(text,f.Time,life);
            Feed.Show(Current);
        }
        if(state.Phase==Stage.Off)
        {
            if(!began){Show("准备已停止，请查看运行记录。");return;}
            if(f.Edge){Show("双刃剑仍在生效，请注意体力！",3);return;}
            if(old.Phase!=Stage.Finish||f.Gear!=Set.High){Show("本轮已停止，请检查当前装备。");return;}
            if(state.Achieved&&f.Stacks==16)
                Show(EchoGuide.Complete(f,state.Renew),EchoGuide.Needed(f)?5:3);
            else if(state.Renew)Show("未确认续层，请检查豪杰剩余时间。",3);
            else Show($"第 {state.Round} 轮结束，双刃剑已消失，已回高装。",3);
            return;
        }
        if(state.Test)return;
        // Ready can also be re-entered from Cast after losing HP. Only calibration
        // and validated reuse produce the equipment summary sent to chat.
        if(state.Phase==Stage.Ready)
        {
            if(old.Phase is Stage.Return or Stage.High && state.High>0 && state.Low>0 &&
                state.PhaseText is {Length:>0} caps)Show(caps);
            return;
        }
        bool warned=state.Warning!=null&&state.Warning!=old.Warning;
        if(warned)
        {
            began=alert=true;
            Show(state.Warning!);
        }
        if(state.Phase is Stage.Cancel or Stage.Guard or Stage.Exit)
        {
            began=true;alert=true;
            if(changed && state.Phase!=Stage.Cancel)Show(state.PhaseText??(state.Phase switch
            {
                Stage.Exit=>"正在尝试紧急退本！",
                _=>"正在确认无敌效果！"
            }),3);
            return;
        }
        if(state.Phase==Stage.Finish)
        {
            if(changed)Current=default;
            return;
        }
        if(state.Phase!=Stage.Run)return;
        bool first=!began;
        began=true;
        if(alert)
        {
            if(changed||warned)Show(state.PhaseText??"无敌已生效，继续监护双刃剑。");
            return;
        }
        if(state.Achieved)
        {
            if(!old.Achieved)Current=default;
            return;
        }
        if(state.Halt)
        {
            if(!old.Halt)Show(state.HaltText??"停止追层，正在取消双刃剑。");
            return;
        }
        if(first)Show(state.Renew?"开始刷新豪杰的持续时间。":$"开始第 {state.Round} 轮叠层。");
    }
}
