namespace EurekaHero;

internal enum Stage { Off, Echo, High, Low, Return, Ready, Cast, Run, Finish, Cancel, Guard, Exit }
internal enum Set { Other, High, Low, Alt }
internal enum Spell : uint { Hero=14480, Edge=13006, Tbn=7393, Regen=22306, Potion=1047701, Aurora=16151, Equilibrium=3552, Living=3638, Hallowed=30, Holmgang=43, Superbolide=16152 }

internal readonly record struct Frame(
    double Time, uint Player, uint Zone, uint Job, int Hp, int Max, int Mp,
    bool Hero, bool Edge, int Param, float Remaining, int Stacks,
    bool Hot, bool Walking, Set Gear, bool Busy=false, bool Combat=false,
    bool Echo=false, float StackTime=0, float Immune=0, bool BlackestNight=false,
    long SetKey=0, int WornKey=0, int RegenStock=-1, int PotionStock=-1, bool Aurora=false,
    bool HasAlt=false,int PartyBonus=0,int Meal=0,bool ExtraHealing=true,bool WaitRecovery=false);
internal interface IPort
{
    void Equip(Set gear);
    string? GearFailure(Set target)=>null;
    bool Cast(Spell action);
    bool EdgeCooling()=>false;
    Availability Inspect(Spell action)=>default;
    bool RemoveEcho()=>false;
    bool RemoveEdge();
    bool Leave();
    void Note(string message, bool announce=false);
}

// Learn the opening phase from natural HP recovery only. The self-damage clock is independent.
internal sealed class RecoveryClock
{
    private int samples;
    public double Last {get;private set;}
    public bool Locked=>samples>=2;
    public void Reset(){samples=0;Last=0;}
    public void Restore(double time){samples=2;Last=time;}
    public void Observe(Frame prior,Frame f)
    {
        if(f.Gear!=Set.High||prior.Gear!=Set.High||f.Max!=prior.Max||f.Hot||prior.Hot||f.Hp<prior.Hp)
        {Reset();return;}
        if(f.Hp==prior.Hp)return;
        int gain=f.Hp-prior.Hp;
        int expected=Math.Min(f.Max/10,f.Max-prior.Hp);
        double gap=f.Time-Last;
        // A small final heal is useful only on the established cadence. Never anchor on an arbitrary top-up.
        if(Math.Abs(gain-expected)>2 || f.Time-prior.Time>.35)return;
        if((samples>0 && Math.Abs(gap-3)<=.28) || (Locked && gap>3 && Math.Abs(Math.IEEERemainder(gap,3))<=.20))samples++;
        else if(f.Hp<f.Max)samples=1;
        else return;
        Last=f.Time;
    }
    public bool InWindow(double time)=>!Locked || (time-Last)%3<=.25;
}

// Time values are monotonic seconds. No game state is mutated by the forecast itself.
internal sealed class Clock
{
    public int Done { get; private set; }
    public double Due { get; private set; }
    public double Last { get; private set; }
    public bool Locked => Done>0;
    public int PredictedOnly { get; private set; }
    private double began;
    private Frame prior;
    public void Start(Frame f)
    {
        began=f.Time; prior=f; Done=PredictedOnly=0; Last=0; Due=f.Time+3;
    }
    public int Next(Frame f)
    {
        if (Done>=16) return 0;
        int byTime=Locked ? Done+1 : 1+(int)((f.Time-began+0.12)/3);
        return Math.Clamp(Math.Max(byTime,f.Param),1,16);
    }
    public bool Update(Frame f)
    {
        double now=f.Time;
        int drop=prior.Hp-f.Hp;
        bool lost=drop>0 && (prior.Max==f.Max || f.Gear==prior.Gear);
        bool inc=f.Param>prior.Param && f.Param<=16;
        bool gained=f.Stacks>prior.Stacks && f.Stacks<=16;
        prior=f;
        if(Done>=16)return false;
        if(!Locked)
        {
            // First unshielded hit of the opening, while the HP cap is stable.
            int i=(int)Math.Round(drop/360.0);
            if(lost && !f.Hot && i is >=1 and <=5 && drop>=342*i && drop<=378*i
                && now-began >= (i-1)*3-.50 && now-began<=i*3+.50)
            { Done=i; }
            else if(inc && now-began<3.3 && f.Param==2) Done=1;
            else if(inc && now-began>=3.3) Done=Math.Clamp((int)((now-began)/3)+1,1,16);
            else return false;
            Last=now; Due=now+3;return true;
        }
        if(now<Due-.40)return false;
        bool confirmed=lost||inc||gained;
        if(!confirmed && now<Due+.16)return false;
        int count=1+Math.Max(0,(int)Math.Floor((now-Due+.30)/3.0));
        Done=Math.Min(16,Done+count);
        Last=Due+(count-1)*3;
        if(confirmed && Math.Abs(now-Last)<.30) Last+=Math.Clamp(now-Last,-.05,.05);
        Due=Last+3;
        PredictedOnly=confirmed?0:PredictedOnly+count;
        return true;
    }
}

internal sealed partial class Engine(IPort port)
{
    public Stage Phase {get;private set;}
    public bool Active => Phase!=Stage.Off;
    public int Round {get;private set;}
    public readonly Clock Beats=new();
    public double Left {get;private set;}
    public int Hit {get;private set;}
    public int HiMax {get;private set;}
    public int LoMax {get;private set;}
    public int Stacks {get;private set;}
    public int ProjectedLow {get;private set;}
    public int Upper => UpperFor(Hit,previous.Hero);
    public int Lower => Hit*(previous.Hero?342:950);
    public string Message {get;private set;}="等待启动";
    public bool TestOnly {get;private set;}
    public static int UpperFor(int hit,bool hero)=>hit*(hero?378:1050);
    public static bool Allowed(uint zone)=>zone is 795 or 827;
    public static bool Tank(uint job)=>job is 19 or 21 or 32 or 37;
    public const double CheckAt=1.30;
    private Frame initial, previous;
    private double mark,now,stableSince,nextGear,nextAction,acceptedAt,roundStart,emergencyAt,nextExit,nextImmune,nextRemove,missingSince;
    private bool shieldTried,request,halt,immUsed,edgeStarted;
    private readonly RecoveryClock recovery=new();
    private int baseStacks,lastTick,finishAttempts,protectedHit;
    private double nextFinish,settleAt;
    private float priorTimer;
    private bool achieved;
    private int settleHp;
    public bool Renew => baseStacks==16 && !TestOnly;
    public static uint GuardStatus(uint job)=>job switch{19=>82,21=>409,37=>1836,32=>810,_=>0};
    private static Spell GuardSpell(uint job)=>job switch {19=>Spell.Hallowed,21=>Spell.Holmgang,37=>Spell.Superbolide,32=>Spell.Living,_=>throw new ArgumentOutOfRangeException()};
    private bool Covered(Frame f)=>f.Job!=32 && float.IsFinite(f.Immune) && f.Immune>Left+.30;
    private static string State(Frame f)=>$"HP={f.Hp}/{f.Max} MP={f.Mp} 档={f.Gear} 层={f.Stacks} 余时={f.StackTime:F2}s 双刃={f.Param}/{f.Remaining:F2}s 药={f.Hot} 无敌={f.Immune:F2}s";
    private void Settle(Frame f)
    {
        if(settleAt<=0)return;
        port.Note($"跳{lastTick} 复核 {State(f)} 净HP={f.Hp-settleHp:+#;-#;0}（含回血及换装）");
        settleAt=0;
    }
    private Set expected;
    private string reason="";
    private void Say(string text,bool announce=false) { Message=text; port.Note(text,announce); }
    private void PhaseTo(Stage stage,string why,bool announce=false)
    {
        // A single Step can enter Cancel, Guard and Exit. Keep the original decision
        // independently from the mutable status message (which Escape can overwrite).
        if(stage==Stage.Cancel)warningNotice=why;
        phaseNotice=why;
        Phase=stage; mark=now; nextAction=now;request=false; Say(why,announce);
    }
    public void Off(string why)
    {
        if(!Active)return;
        Settle(previous);
        port.Note($"结束 阶段={Phase} 起始层={baseStacks} 最后读数={previous.Stacks} 增加={previous.Stacks-baseStacks} 满层或续时已确认={achieved} 耗时={now-initial.Time:F2}s");
        Phase=Stage.Off; Hit=0;Left=0;edgeStarted=false;
        Say(why,true);
    }
    private const bool ManualEdge=false;
    public void Start(Frame f,StartPlan? plan=null)=>Start(f,false,plan);
    private void Start(Frame f,bool test,StartPlan? plan)
    {
        if(Active || f.Edge||f.Walking||f.Hp<=0||f.Busy||f.Combat||!Tank(f.Job)||(!test&&(!Allowed(f.Zone)||f.Job==32&&f.Immune>0))) return;
        if(!test && (f.Stacks is <0 or >16 || f.Stacks==16 && (!float.IsFinite(f.StackTime)||f.StackTime<=0)))return;
        if(!test && RequiredSupply(f) is {} stockError){Say(stockError,true);return;}
        if(!test && plan?.Path.Error is {} blocked){Say(blocked,true);return;}
        ObserveSeries(f);
        requestedRound=test?0:plan?.Next??0;
        previous=initial=f;now=f.Time; TestOnly=test;HiMax=LoMax=Round=Hit=0;
        baseStacks=Stacks=f.Stacks;halt=immUsed=edgeStarted=false; Left=0;
        warningNotice=phaseNotice=haltNotice=null;
        nextGear=0;expected=Set.Other;stableSince=now;
        achieved=false;finishAttempts=0;protectedHit=-1;settleAt=0;missingSince=-1;priorTimer=f.StackTime;
        recovery.Reset();shieldTried=false;ResetPreparation(f);
        if(!test && f.Echo){PhaseTo(Stage.Echo,"先取消超越之力，等待确认",true);return;}
        StartGear(f);
    }
    public void Stop()
    {
        if(!Active)return;
        if(Phase is Stage.Exit or Stage.Cancel or Stage.Guard){Say("正在急救，/hjm off 可立即解除全部控制",true);return;}
        halt=true;
        if(Phase==Stage.Run||Phase==Stage.Cast&&request)
        {
            endingEarly=true;nextFinish=now;
            Say("停止追层，尝试取消双刃剑并保留急救",true);
        }
        else PhaseTo(Stage.Finish,"正在回高装");
    }
    public void Hold(string why)
    {
        if(halt)return;
        halt=true;
        haltNotice=why+"，停止追层。";
        if(Phase==Stage.Run){endingEarly=true;nextFinish=now;}
        Say(why+"，停止追层并继续监护",true);
    }
    private void Gear(Frame f,Set goal)
    {
        if(f.Gear==goal||f.Combat||f.Busy||now<nextGear)return;
        nextGear=now+.46;
        port.Equip(goal);
    }
    private bool Stable(Frame f,Set target)
    {
        if(expected!=target || f.Gear!=target || previous.Max!=f.Max || previous.Gear!=f.Gear)
        {expected=target;stableSince=now;}
        Gear(f,target);
        return f.Gear==target && now-stableSince>=.40;
    }
    private bool Send(Spell skill,double interval=.32)
    {
        if(now<nextAction)return false;
        nextAction=now+interval;
        if(!port.Cast(skill))return false;
        acceptedAt=now;request=true;
        return true;
    }
    private void BeginEdge(Frame f)
    {
        lowMismatchAt=highMismatchAt=-1;
        plannedHit=plannedStacks=-1;NextWindow="";Target=default;
        CountEdge(f);roundStart=now;priorTimer=previous.StackTime;
        ResetHealing(f);endingEarly=halt;nextFinish=now;edgeStarted=true;missingSince=-1;
        Beats.Start(f); Hit=Beats.Next(f);Left=3;lastTick=0;
        PhaseTo(Stage.Run,(Renew?"续层":$"第 {Round} 轮")+"，校准自伤节拍",true);
    }
    private void TryEarlyShield(Frame f)
    {
        // Only use the idle gap before the last natural heal. Never gate Edge on a shield or MP event.
        if(ManualEdge||shieldTried||f.Job!=32||!recovery.Locked||f.BlackestNight||
           f.Max-f.Hp>f.Max/10||now-recovery.Last is <.55 or >1.05)return;
        shieldTried=true;
        try
        {
            if(f.Mp<3000||port.EdgeCooling()){port.Note("跳过黑盾，蓝量不足或双刃剑仍在冷却");return;}
            bool sent=port.Cast(Spell.Tbn);
            port.Note($"预计下跳回满，提前尝试黑盾，发出={sent}，不等待跳蓝");
        }
        catch(Exception ex){port.Note($"黑盾请求异常，继续按回血起手 {ex.Message}");}
    }
    private void StartExit(Frame f,string why)
    {
        if(TestOnly||!Allowed(f.Zone)||!edgeStarted){Off("未进入可退本的双刃剑流程");return;}
        nextExit=nextImmune=now;
        PhaseTo(Stage.Exit,why+"，请求紧急退本",true); Escape(f);
    }
    private void Escape(Frame f)
    {
        // Both requests are independent. Keep requesting a normal leave even in Walking Dead.
        if(!immUsed && f.Immune<=0 && !f.Walking && now>=nextImmune && now-mark<3)
        {
            nextImmune=now+.20;
            try{immUsed=port.Cast(GuardSpell(f.Job));}
            catch(Exception e){port.Note("无敌请求异常 "+e.Message);}
        }
        if(now<nextExit)return;
        nextExit=now+(now-mark<3?.24:.80);
        try{
            if(port.Leave()) {nextExit=now+.55;Message="已请求退本，等待切图";}
            else Message="客户端暂不允许退本，正在重试";
        }catch(Exception e){port.Note("退本请求异常 "+e.Message);}
    }
    private void Guard(Frame f,string why)
    {
        if(!f.Edge){Missing(f);return;}
        missingSince=-1;
        if(f.Job==32){StartExit(f,why+"，暗骑即使开无敌也撤离");return;}
        if(Covered(f))
        {
            halt=true;protectedHit=Hit;
            PhaseTo(Stage.Run,$"{why}，无敌余 {f.Immune:F2}s 可覆盖 {Left:F2}s 后一跳，继续监护",true);
            Gear(f,Set.High);
            return;
        }
        if(f.Immune>0){StartExit(f,"无敌覆盖不足");return;}
        if(Phase!=Stage.Guard)
        {
            PhaseTo(Stage.Guard,why+"，等待无敌实际生效",true);
            if(immUsed){StartExit(f,"无敌已失效");return;}
            try{immUsed=port.Cast(GuardSpell(f.Job));}
            catch(Exception e){port.Note("无敌请求异常 "+e.Message);}
            // Do not let an accepted request stand in for the actual status.
            if(!immUsed){nextImmune=now+.20;PhaseTo(Stage.Exit,"无敌未发出，立即退本",true);nextExit=now;Escape(f);return;}
        }
        if(now-mark>=.34 || Left<=.62)StartExit(f,"未及时确认无敌");
    }
    private void Missing(Frame f)
    {
        if(missingSince<0)missingSince=now;
        Gear(f,Set.High);
        if(now-missingSince<.16)return;
        Settle(f);
        edgeStarted=false;Hit=0;Left=0;
        PhaseTo(Stage.Finish,$"确认双刃剑消失，{State(f)}，回高装");
    }
    private void Rescue(Frame f,string why)
    {
        if(Phase!=Stage.Cancel)
        {
            reason=why; emergencyAt=now;nextRemove=now;
            PhaseTo(Stage.Cancel,why+"，尝试取消文理双刃剑",true);
        }
        if(f.Walking){StartExit(f,"已触发死而不僵");return;}
        if(!f.Edge){Missing(f);return;}
        missingSince=-1;
        if(now>=nextRemove)
        {
            nextRemove=now+.11;
            bool ok=false;
            try{ok=port.RemoveEdge();}catch(Exception e){port.Note("取消异常 "+e.Message);}
            if(!ok){Guard(f,"取消请求被拒绝");return;}
        }
        if(now-emergencyAt>=.22||Left<=.80)Guard(f,"未及时确认取消");
    }
    public void Step(Frame f)
    {
        if(!Active)return;
        now=f.Time;
        if(f.Player!=initial.Player||f.Zone!=initial.Zone||f.Job!=initial.Job||(!TestOnly&&!Allowed(f.Zone)))
        {Off("角色、职业或区域已变化，已停止");return;}
        if(f.Hp<=0||f.Max<=0){Off("当前无有效体力，已停止");return;}
        try{Update(f);}finally{previous=f;}
    }
    private void Update(Frame f)
    {
        if(Phase==Stage.Exit){Escape(f);return;}
        if(!TestOnly && edgeStarted && f.Job==32 && (f.Walking||f.Immune>0))
        {StartExit(f,f.Walking?"死而不僵已触发":"已观察到行尸走肉");return;}
        if(settleAt>0 && now>=settleAt)Settle(f);
        if(Phase==Stage.Guard){Left=Math.Max(0,Left-(now-previous.Time));Guard(f,"取消未确认");return;}
        if(Phase==Stage.Cancel){Left=Math.Max(0,Left-(now-previous.Time));Rescue(f,reason);return;}
        if(!TestOnly && f.Edge && Phase is Stage.Ready or Stage.Cast)
        {BeginEdge(f);}
        if(Phase==Stage.Run){Running(f);return;}
        if(Phase==Stage.Finish)
        {
            if(Stable(f,Set.High))
                Off(achieved&&f.Stacks==16&&!f.Edge?EchoGuide.Complete(f,Renew):
                    Renew?"未确认续层，请核对豪杰剩余时间":
                    "已回高装，本轮结束");
            else if(now-mark>4)Off("回高装未确认，请手动切换");
            return;
        }
        if(f.Combat||f.Busy||f.Edge){Off("进入战斗、角色忙碌或已有双刃剑，请检查装备");return;}
        if(!TestOnly && f.Stacks!=baseStacks && !(Phase==Stage.Cast&&request))
        {PhaseTo(Stage.Finish,"准备中层数变化，需重新开始");return;}
        if(Phase==Stage.Echo)
        {
            if(now-mark>3){Off("未确认超越之力消失，未使用双刃剑");return;}
            if(!f.Echo){
                if(missingSince<0)missingSince=now;
                if(now-missingSince>=.25){port.Note("已确认超越之力消失");StartGear(f);}
                return;
            }
            missingSince=-1;
            if(now>=nextAction){nextAction=now+.6;port.RemoveEcho();}
            return;
        }
        if(!TestOnly && f.Echo && !(Phase==Stage.Cast&&request))
        {PhaseTo(Stage.Finish,"超越之力重新出现，停止准备");return;}
        if(f.SetKey!=initial.SetKey){Forget();Off("登记装备已更改，请重新检查高低装");return;}
        if(!(Phase==Stage.Cast&&request) && (f.PartyBonus!=measuredParty || f.Meal!=measuredMeal ||
            (Phase is Stage.Ready or Stage.Cast && f.Gear==Set.High && f.Max!=HiMax)))
        {
            Forget();recovery.Reset();ResetPreparation(f);
            HiMax=LoMax=0;expected=Set.Other;
            PhaseTo(Stage.High,"队伍加成、食物或最大体力变化，重新实测装备");
            return;
        }
        if(Phase is Stage.High or Stage.Low or Stage.Return)
        {
            if(now-mark>5)
            {
                var reason=port.GearFailure(Phase==Stage.Low?probe:Set.High);
                Gear(f,Set.High);
                Off(reason??"换装未确认，请核对当前装备。未发动双刃剑。");
                return;
            }
            if(Phase==Stage.High && Stable(f,Set.High))
            {
                HiMax=f.Max;
                if(TryReuse(f))Ready(f);
                else {probe=Set.Low;PhaseTo(Stage.Low,"读取低装血量");}
            }
            else if(Phase==Stage.Low && Stable(f,probe))
            {
                if(probe==Set.Alt)AltMax=f.Max;else LoMax=f.Max;
                if(f.HasAlt&&(LoMax==0||AltMax==0))
                {
                    probe=LoMax==0?Set.Low:Set.Alt;
                    PhaseTo(Stage.Low,probe==Set.Low?"读取低装血量":"读取低装 B 血量");
                }
                else PhaseTo(Stage.Return,"返回高装");
            }
            else if(Phase==Stage.Return && Stable(f,Set.High))
            {
                HiMax=f.Max;Ready(f);
            }
            return;
        }
        if(f.Gear!=Set.High||f.Max!=HiMax||f.WornKey!=worn){Forget();Off("高装或血量上限发生变化，已停止");return;}
        Prepare(f);
    }
    private void CheckGoal(Frame f)
    {
        Stacks=f.Stacks;
        RecordStacks(f);
        bool timer=float.IsFinite(f.StackTime)&&f.StackTime>0;
        bool refreshed=timer && priorTimer>0 && f.StackTime is >=895 and <=902 &&
            f.StackTime>priorTimer+2 && now-roundStart>=3;
        if(!achieved && f.Stacks==16 && (!Renew||refreshed))
        {
            achieved=true;nextFinish=now;
            Say(Renew?$"确认续层 {priorTimer:F2}s → {f.StackTime:F2}s，立即取消双刃剑":"已叠满，立即取消双刃剑",true);
        }
        if(timer)priorTimer=f.StackTime;
    }
    // Gear flags and HP are delivered independently. Two frames may still show
    // the old high cap, especially at high frame rates. Only debounce this check.
    private double lowMismatchAt=-1;
    private void CheckLowCap(Frame f,bool tick)
    {
        if(tick || halt || achieved || !Beats.Locked || Hit==0 || f.Gear is not (Set.Low or Set.Alt) ||
           Left>1.48 || f.Stacks!=previous.Stacks)
        {
            lowMismatchAt=-1;
            return;
        }
        int cap=measured.Cap(f.Gear,f.Stacks);
        if(f.Gear==Target.Gear && Math.Abs(cap-f.Max)<=2)
        {
            if(lowMismatchAt>=0)
                port.Note($"低装上限已同步 实测={f.Max} 预计={ProjectedLow} 延迟={(now-lowMismatchAt)*1000:F0}ms");
            lowMismatchAt=-1;
            return;
        }
        if(lowMismatchAt<0){lowMismatchAt=now;return;}
        if(now-lowMismatchAt<.20)return;
        Forget();
        Hold($"低装上限持续不符 实测={f.Max} 预计={ProjectedLow} 持续={(now-lowMismatchAt)*1000:F0}ms");
    }
    private void Running(Frame f)
    {
        CheckGoal(f);
        if(!f.Edge){Missing(f);return;}
        missingSince=-1;
        double gap=now-previous.Time;
        bool tick=Beats.Update(f);
        Hit=Beats.Next(f); Left=Math.Max(0,Beats.Due-now);
        int done=Beats.Done;
        SelectWindow();
        if(tick&&done!=lastTick)
        {
            lastTick=done;settleAt=now+.25;settleHp=previous.Hp;
            port.Note($"{(Renew?"续层":"轮"+Round)} 跳{done} 前HP={previous.Hp}/{previous.Max} 前层={previous.Stacks} {State(f)} 连续推算={Beats.PredictedOnly} 下跳={Hit} 上限={UpperFor(Hit,f.Hero)} 余量={f.Hp-UpperFor(Hit,f.Hero)}");
        }
        if(gap>.55||Beats.PredictedOnly>1||now-roundStart>10&&!Beats.Locked)Hold("节拍不确定");
        if(f.Combat||f.Busy||!f.Hero||f.Echo||f.Stacks<baseStacks)Hold("战斗、忙碌或增益变化");
        if(f.Gear==Set.Other && previous.Gear==Set.Other && now-nextGear>.24)Hold("装备与登记不符");
        int limit=UpperFor(Hit,f.Hero);
        if(!Beats.Locked&&now-roundStart>8) limit=Math.Max(limit,UpperFor(16,f.Hero));
        // If the client stalled over a possible hit we do not assume we have another three seconds.
        bool uncertain=gap>.55 || !Beats.Locked || Beats.PredictedOnly>0;
        if(Hit>0 && f.Hp<=limit && (Left<=CheckAt || uncertain || !f.Hero))
        {
            if(!Covered(f) || protectedHit!=Hit)
            {Rescue(f,$"预警 HP {f.Hp} ≤ 第 {Hit} 跳上限 {limit}");return;}
        }
        if((f.PartyBonus!=measuredParty || f.Meal!=measuredMeal) && !halt && !achieved)
        {Forget();Hold("小队加成或食物发生变化，本轮结束后重新实测");}
        CheckHighCap(f);
        CheckLowCap(f,tick);
        bool possible=Target.Valid;
        if(!possible && Hit>0 && !tick && !halt && !achieved && Beats.Locked && now-Beats.Last>.35 && measured.Next(Hit,Stacks)==0)
            Hold("剩余跳数没有能安全叠层的低装");
        int usable=Math.Min(f.Hp,ProjectedLow-2);
        bool safe=usable>limit+Margin;
        if(!halt&&!achieved && Beats.Locked && possible && done>=4 && f.Hot &&
           f.Gear==Set.High && Left<=CheckAt && !safe)
        {
            endingEarly=halt=true;
            nextFinish=now;
            haltNotice=$"低装预计余量 {usable-limit} ≤ {Margin}，提前取消双刃剑";
            Say(haltNotice,true);
        }
        if((achieved||endingEarly) && finishAttempts<3 && now>=nextFinish)
        {
            nextFinish=now+.36;finishAttempts++;
            try{if(!port.RemoveEdge())port.Note("收尾取消未发出，保留后续预警");}
            catch(Exception e){port.Note("收尾取消异常 "+e.Message);}
        }
        if(Hit==0)
        {
            Gear(f,Set.High);
            if(!halt&&!achieved)Message="等待双刃剑结束";
            return;
        }
        if(!Beats.Locked){Gear(f,Set.High);return;}
        ConfirmItems(f);
        ObserveNatural(f);
        bool readyHigh=f.Gear==Set.High && Math.Abs(f.Max-measured.HighAt(Stacks))<=2 && previous.Gear==Set.High && previous.Max==f.Max;
        if(!halt && !achieved && readyHigh && done is >=4 and <6)Regen(f);
        if(!achieved && done>=6&&!f.Hot && done<15) Hold("未确认优雷卡恢复药"+(regenDelay==""?"":"，"+regenDelay));
        bool stayingHigh=halt||achieved;
        if(stayingHigh)
        {
            if(!halt && finishAttempts==3)Message="未确认取消，保持高装并继续监护";
            Gear(f,Set.High);return;
        }
        // Remain on high HP until after the natural regeneration window. Never budget a future heal.
        if(readyHigh && done>=4 && f.Hot && possible && !uncertain)PlanHeal(f,limit);
        bool keepLow=possible && f.Gear==Target.Gear && Left<1.48 && f.Hp>limit;
        bool toLow=Left is >.50 and <=1.16 && possible && safe && done>=4 && f.Hot && highMismatchAt<0;
        if(tick || Left>1.48)Gear(f,Set.High);
        else if(!keepLow&&toLow)Gear(f,Target.Gear);
        else if(!keepLow && !toLow && f.Gear is Set.Low or Set.Alt)Gear(f,Set.High);
        if(now-acceptedAt>.9)
            Message=keepLow?"低装等待自伤":!possible?"高装等待叠层窗口":safe?"等待高装回血和切装窗口":"保留高装，核对实血";
    }
}
