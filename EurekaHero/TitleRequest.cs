namespace EurekaHero;

internal enum TitleAction { Idle, Direct, Stop, Observe }

// One manual click may issue one direct request. Never retry or act on a game dialog.
internal sealed class TitleRequest
{
    private Frame origin;
    private double until;
    internal bool Active {get;private set;}
    internal bool Observing {get;private set;}
    internal bool Expired(double now)=>now>=until;
    public string Result {get;private set;}="";
    public static bool Eligible(Frame f)=>f.Player!=0 && f.Zone>0 && f.Hp>0 && !f.Combat && !f.Busy && !f.Edge && !f.Walking;
    internal bool Begin(Frame f,double now)
    {
        if(Active||!Eligible(f))return false;
        origin=f;until=now+1;Active=true;Observing=false;
        Result="准备快速返回标题画面";return true;
    }
    public TitleAction Stop(string result)
    {
        Result=result;Active=Observing=false;return TitleAction.Stop;
    }
    internal TitleAction Step(Frame f,bool existing)
    {
        if(!Active)return TitleAction.Idle;
        if(f.Player!=origin.Player || f.Zone!=origin.Zone || f.Job!=origin.Job)return Stop("角色、职业或区域已变化，停止观察登出");
        if(Observing)return Expired(f.Time)?Stop("未观察到客户端登出，未重试"):TitleAction.Observe;
        if(Expired(f.Time))return Stop("快速返回请求已过期，未执行");
        if(!Eligible(f)||existing)return Stop("当前无法登出或已有弹窗，未发出请求");
        Observing=true;until=f.Time+12;
        Result="已请求快速返回标题画面，等待登出事件";
        return TitleAction.Direct;
    }
}
