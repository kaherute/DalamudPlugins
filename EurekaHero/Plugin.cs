using System.Diagnostics;
using Dalamud.Configuration;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.Command;
using Dalamud.Interface.Textures;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Event;
using FFXIVClientStructs.FFXIV.Client.UI.Misc;

namespace EurekaHero;

[Serializable]
public sealed class Preferences : IPluginConfiguration
{
    public int Version { get; set; } = 1;
    public int[] High = new int[4];
    public int[] Low = new int[4];
    // Retain the old value across downgrades, but never pass a second low set to the engine.
    public int[] Alt = [0,0,0,0];
    public int ManualMask;
    public bool ExtraHealing=true;
    public bool WaitRecovery=false;
    public bool CenterHints=true;
    public int HintHeight=38,HintSize=100;
}

public sealed unsafe partial class Plugin : IDalamudPlugin, IPort
{
    private readonly IDalamudPluginInterface pi;
    private readonly IFramework framework;
    private readonly ICommandManager commands;
    private readonly IObjectTable objects;
    private readonly IClientState client;
    private readonly IPlayerState player;
    private readonly ICondition condition;
    private readonly IPluginLog log;
    private readonly IChatGui chat;
    private readonly Preferences config;
    private readonly ISharedImmediateTexture? pluginIcon;
    private readonly Engine engine;
    private readonly Stopwatch clock=Stopwatch.StartNew();
    private readonly Queue<string> history=new();
    private const string Cmd="/hjm";
    private bool visible, disposed, isReady;
    private Frame frame;
    private int jobIndex=-1, high, low, normalCount, instantCount;
    private int alt;
    private readonly IPartyList party;
    private readonly IDataManager data;
    private double nextRead, nextSupply, lastError=-100;
    private string issue="等待读取角色", note="空闲";
    private readonly record struct Suit(int Slot,Equipment Items);
    private Suit highSet,lowSet,altSet;
    private uint activePlayer,activeZone,activeJob;
    private bool pending;
    private static int Index(uint job)=> job switch{32=>0,19=>1,21=>2,37=>3,_=>-1};
    internal static string Name(uint job)=>job switch{32=>"暗黑骑士",19=>"骑士",21=>"战士",37=>"绝枪战士",_=>"请切换坦克职业"};

    public Plugin(IDalamudPluginInterface pi,IFramework framework,ICommandManager commands,IObjectTable objects,
        IClientState client,IPlayerState player,ICondition condition,IPluginLog log,IChatGui chat,IGameGui gui,IPartyList party,IDataManager data,ITextureProvider textures,IToastGui toasts)
    {
        this.party=party;this.data=data;this.pi=pi;this.framework=framework;this.commands=commands;this.objects=objects;
        this.client=client;this.player=player;this.condition=condition;this.log=log;this.chat=chat;
        config=pi.GetPluginConfig() as Preferences??new Preferences();
        try{pluginIcon=textures.GetFromManifestResource(typeof(Plugin).Assembly,"EurekaHero.icon.png");}
        catch(Exception e){log.Warning(e,"无法加载豪杰图标");}
        var defaults=new Preferences();
        static int[] Expand(int[]? values,int[] fallback)
        {
            if(values!=null)Array.Copy(values,fallback,Math.Min(values.Length,fallback.Length));
            return fallback;
        }
        config.High=Expand(config.High,defaults.High);config.Low=Expand(config.Low,defaults.Low);config.Alt=Expand(config.Alt,defaults.Alt);
        this.gui=gui;journal=new RunLog(Path.Combine(pi.GetPluginConfigDirectory(),"Logs"));
        engine=new Engine(this);
        if(!commands.AddHandler(Cmd,new CommandInfo(OnCommand){HelpMessage="豪杰助手  /hjm 面板  about 关于与配装阈值  start 启动一轮或续层  stop 停止追层  hint 预览提示  hints 连续预览  off 彻底关闭"}))
            throw new InvalidOperationException("指令 /hjm 已被占用");
        InitHintAssets(textures);
        this.toasts=toasts;
        chat.LogMessage+=OnGearLog;
        toasts.ErrorToast+=OnGearToast;
        framework.Update+=OnUpdate;
        pi.UiBuilder.Draw+=Draw;
        pi.UiBuilder.OpenMainUi+=Open;
        pi.UiBuilder.OpenConfigUi+=Open;
        client.TerritoryChanged+=Changed;client.Logout+=OnLogout;
        log.Information("EurekaHero 0.5.14 已加载，输入 /hjm 打开");
    }
    public void Dispose()
    {
        disposed=true;hints.Clear();
        chat.LogMessage-=OnGearLog;
        toasts.ErrorToast-=OnGearToast;
        framework.Update-=OnUpdate;
        client.TerritoryChanged-=Changed;client.Logout-=OnLogout;
        journal.Write("插件卸载，已停止观察");journal.Dispose();
        pi.UiBuilder.Draw-=Draw;
        DisposeHintAssets();
        pi.UiBuilder.OpenMainUi-=Open;
        pi.UiBuilder.OpenConfigUi-=Open;
        commands.RemoveHandler(Cmd);
    }
    private void Open()
    {
        visible=true;
        if(engine.Active||title.Active||waitingLeaveUntil>0||pending||kitRequest!=null)return;
        isReady=false;routeOnOpen=true;previewKey=default;nextRead=nextScan=nextOffer=nextPartyCheck=nextDuty=nextSupply=0;
        browseJob=0;mapNote=kitResult="";offer=default;
    }
    private void Changed(uint zone)
    {
        ResetKit();
        hints.Clear();pending=false;isReady=false;nextRead=0;engine.ResetSeries();
        if(!title.Observing)EndTitle("区域变更，已停止登出观察");
        ObserveLeave(zone,clock.Elapsed.TotalSeconds);
        if(engine.Active)engine.Off("区域已变化，结束本次运行");CloseIdle();
    }
    private void OnCommand(string _,string args)
    {
        var command=args.Trim().ToLowerInvariant();
        if(command is "stop" or "off"){CancelKit();EndTitle("已停止观察，已发出的快速返回请求无法撤回");}
        else if((title.Active||waitingLeaveUntil>0)&&command=="start"){Note("请等登出或退本结果",true);return;}
        if(kitRequest!=null&&command=="start"){Note("请先等套装新建完成",true);return;}
        switch(command){
            case "about":
                if(engine.Active||title.Active||waitingLeaveUntil>0||pending||kitRequest!=null)
                {visible=true;return;}
                Open();
                hints.Feed.HideReady();
                routeOnOpen=false;idleTab=AboutTab;aboutChapter=0;aboutTop=scrollTop=true;
                return;
            case "hint":PreviewHint();return;
            case "hints":PreviewHint(series:true);return;
            case "off": hints.Clear();pending=false;engine.Off("已完全停用，残余自伤需自行处理");return;
            case "stop":pending=false;engine.Stop();visible=true;return;
            case "start":
                if(engine.Active||pending){Note("已有流程进行中",true);return;}
                clickedStacks=null;clickedGear=null;pending=true;visible=true;nextRead=0;return;
            case "":if(!visible)Open();else{visible=false;CancelKit();}return;
            default:Note("无法识别该指令。输入 /hjm 打开面板。",true);return;
        }
    }
    private bool Transition=>condition[ConditionFlag.BetweenAreas]||condition[ConditionFlag.BetweenAreas51];
    private bool CanAct()=>!disposed && engine.Active && client.IsLoggedIn && client.TerritoryType==activeZone &&
        !Transition && objects.LocalPlayer is { } p && p.EntityId==activePlayer && p.ClassJob.RowId==activeJob && p.CurrentHp>0;
    private bool CanRun()=>CanAct() && Engine.Allowed(activeZone);

    private static Suit? ReadSet(int number,uint job,bool isLow,out string why)
    {
        string label=isLow?"低装":"高装";
        why=$"请填写{label}套装号";
        if(number is <1 or >100)return null;
        var gs=RaptureGearsetModule.Instance();int slot=number-1;
        why=$"{number} 号套装不存在或职业不符";
        if(gs==null||!gs->IsValidGearset(slot))return null;
        var g=gs->GetGearset(slot);
        if(g==null||g->ClassJob!=job||g->Items.Length<14)return null;
        if((g->Flags&RaptureGearsetModule.GearsetFlag.MainHandMissing)!=0||
            (g->Items[0].Flags&RaptureGearsetModule.GearsetItemFlag.ItemMissing)!=0)
        {why=$"{number} 号套装缺少主手。若武器在背包，请右键选择「放入兵装库」。";return null;}
        var items=g->Items;
        Span<uint> ids=stackalloc uint[14];
        for(int i=0;i<14;i++)
        {
            ids[i]=items[i].ItemId;
            if(i!=5&&ids[i]!=0&&(items[i].Flags&RaptureGearsetModule.GearsetItemFlag.ItemMissing)!=0)
            {why=$"{number} 号套装有缺失的装备，请检查兵装库或重新保存";return null;}
        }
        var equipment=Equipment.Read(ids);
        if(equipment.Problem is {} problem){why=$"{number} 号{problem}";return null;}
        why="";
        return new(slot,equipment);
    }
    private string ValidateSets(uint job)
    {
        if(jobIndex<0)return "请切换暗骑、骑士、战士或绝枪战士";
        var h=ReadSet(high,job,false,out string problem);
        if(h==null)return problem;
        var l=ReadSet(low,job,true,out problem);
        if(l==null)return problem;
        if(Equipment.Compare(h.Value.Items,l.Value.Items) is {} msg)return "高装与低装"+msg;
        altSet=default;
        highSet=h.Value;lowSet=l.Value;return "";
    }
    private Set Equipped(out int signature)
    {
        signature=0;
        var inv=InventoryManager.Instance();
        if(inv==null)return Set.Other;
        var c=inv->GetInventoryContainer(InventoryType.EquippedItems);
        if(c==null)return Set.Other;
        Span<uint> ids=stackalloc uint[14];
        for(int k=0;k<14;k++)
        {
            var item=c->GetInventorySlot(k);
            ids[k]=item==null?0:Equipment.Raw(item->ItemId,(item->Flags&InventoryItem.ItemFlags.HighQuality)!=0);
        }
        var current=Equipment.Read(ids);
        signature=current.GetHashCode();
        return current==highSet.Items?Set.High:current==lowSet.Items?Set.Low:
            alt!=0&&current==altSet.Items?Set.Alt:Set.Other;
    }
    private void ReadSupply(double t)
    {
        nextSupply=t+.65;
        int oldNormal=normalCount,oldInstant=instantCount;
        var inv=InventoryManager.Instance();
        normalCount=inv==null?0:inv->GetInventoryItemCount(22306,false,false,false);
        instantCount=inv==null?0:inv->GetInventoryItemCount(47701,true,false,false);
        if(engine.Active && inv!=null && (oldNormal!=normalCount||oldInstant!=instantCount))
            journal.Write($"背包实测 优雷卡恢复药 {oldNormal} → {normalCount}，逸级 HQ {oldInstant} → {instantCount}");
    }
    private void OnUpdate(IFramework _)
    {
        if(disposed)return;
        double t=clock.Elapsed.TotalSeconds;
        CheckReturn(t);if(waitingLeaveUntil>0)ObserveLeave(client.TerritoryType,t);CloseIdle();
        if(!visible&&kitRequest!=null)CancelKit();
        if(!engine.Active&&!title.Active&&!pending&&t<nextRead)return;
        if(!engine.Active&&!title.Active&&!visible&&!pending&&afterLogoutUntil==0&&!engine.HasCalibration)return;
        nextRead=t+.25;
        startReadiness=default;
        try{
            var p=objects.LocalPlayer;
            if(!client.IsLoggedIn || Transition || p==null || !player.IsLoaded)
            {
                ResetKit();isReady=false;pending=false;hints.Clear();engine.Forget();
                if(title.Observing&&!client.IsLoggedIn)OnLogout(-1,0);
                else if(title.Active&&(!title.Observing||title.Expired(t)))EndTitle("切换区域或登出观察超时，未继续操作");
                if(engine.Active)engine.Off(Transition?"正在切图，已解除控制":"角色不可用，已停止");
                return;
            }
            uint job=p.ClassJob.RowId, zone=client.TerritoryType;
            if(engine.Active && (p.EntityId!=activePlayer || zone!=activeZone || job!=activeJob))
            {hints.Clear();engine.Forget();engine.Off("本次角色或区域已改变");return;}
            if(!engine.Active)
            {
                jobIndex=Index(job);
            }
            bool memo=false,edge=false,hot=false,walking=false,echo=false,blackest=false,aurora=false;
            float stackTime=0,immune=0;
            int level=0,step=0,meal=0;float duration=0;
            foreach(var st in p.StatusList)
            {
                if(st.StatusId!=0 && st.StatusId==Engine.GuardStatus(job))immune=st.RemainingTime;
                switch(st.StatusId){
                    case 42:echo=true;break;
                    case 48:meal=st.Param==0?-1:st.Param;break;
                    case 1178:blackest=true;break;
                    case 1742:memo=true;break;
                    case 1763:stackTime=st.RemainingTime;level=Math.Clamp((int)(st.Param&255),0,16);break;
                    case 1653:edge=true;step=Math.Clamp((int)(st.Param&255),0,16);duration=st.RemainingTime;break;
                    case 648:hot=true;break;
                    case 1835:aurora=true;break;
                    case 811:walking=true;break;
                }
            }
            bool busy=condition[ConditionFlag.Mounted]||condition[ConditionFlag.OccupiedInCutSceneEvent]||
                condition[ConditionFlag.OccupiedInEvent]||condition[ConditionFlag.OccupiedSummoningBell]||
                condition[ConditionFlag.DutyRecorderPlayback]||condition[ConditionFlag.Mounting]||p.IsCasting;
            if(pending||t>=nextSupply)ReadSupply(t);
            if(pending||t>=nextDuty||zone!=frame.Zone||frame.Player!=p.EntityId||memo!=frame.Hero)
            {
                RefreshDuty(zone,memo);
                nextDuty=t+.20;
            }
            if(t>=nextPartyCheck || pending)
            {
                nextPartyCheck=t+.35;
                UpdateBonus();
            }
            if(!engine.Active)
            {
                var state=default(Frame) with {Job=job,Zone=zone,Player=p.EntityId,Stacks=level,Meal=meal,PartyBonus=partyBonus,
                    ExtraHealing=config.ExtraHealing,WaitRecovery=config.WaitRecovery,PotionStock=instantCount};
                SelectSets(state,t);
            }
            int worn=0;
            var set=issue.Length==0?Equipped(out worn):Set.Other;
            long key=issue==""?((long)highSet.GetHashCode()<<32)|(uint)HashCode.Combine(lowSet,altSet):0;
            if(!engine.Active && issue.Length==0)UpdateEstimate(key,job,meal);
            var prev=frame;
            frame=new Frame(t,p.EntityId,zone,job,(int)p.CurrentHp,(int)p.MaxHp,(int)p.CurrentMp,
                memo,edge,step,duration,level,hot,walking,set,busy,condition[ConditionFlag.InCombat],echo,stackTime,immune,blackest,
                key,worn,normalCount,instantCount,aurora,alt!=0,partyBonus,meal,config.ExtraHealing,config.WaitRecovery);
            if(!engine.Active)engine.CheckIdentity(frame);
            if(!engine.Active)
            {
                startPlan=engine.Plan(frame,issue==""?preview:default);
                RoutePanel(prev);
                if(visible&&!title.Active&&waitingLeaveUntil<=0&&(idleTab==1||kitRequest!=null)&&jobIndex>=0)
                    UpdateKit(t);
                else if(kitRequest!=null)CancelKit();
                if(kitJustChanged){kitJustChanged=false;isReady=false;nextRead=0;return;}
            }
            isReady=true;ObserveReturn(t);Observe(prev);
            if(title.Active){StepTitle();return;}
            if(!engine.Active&&!pending&&visible&&idleTab==0&&waitingLeaveUntil<=0&&kitRequest==null)
            {
                string block=Check();
                if(block.Length==0)block=CheckArmoury(record:false)??"";
                startReadiness=StartReadiness.Evaluate(frame,duty,block,InspectIdle);
                hints.Ready(t,config.CenterHints&&review.Selected&&startReadiness.ShowReady(frame.Stacks));
            }
            if(engine.Active)
            {
                ObserveSwap();
                engine.Step(frame);
                if(config.CenterHints)hints.Observe(frame,engine.HintState);
                if(!engine.Active && issue==""){UpdateEstimate(key,job,meal);startPlan=engine.Plan(frame,preview);nextRead=0;}
            }
            if(pending)
            {
                pending=false;
                if(engine.Active){Note("已有运行中的流程",true);return;}
                BeginLog(startPlan.Label);
                if(issue=="")
                    journal.Write($"启动检查 {startPlan.Label} {startPlan.Progress} {startPlan.Path.Summary(level)}");
                string error=clickedGear!=null&&clickedGear!=(key,frame.Player,job,zone)?"套装或角色已变化，请核对后重新点击":
                    clickedStacks!=null&&clickedStacks!=level?"层数已变化，请重新点击":Check();
                clickedStacks=null;clickedGear=null;
                swap.Clear();
                if(error=="")error=CheckArmoury()??"";
                if(error.Length!=0)
                {
                    if(error==duty.StartProblem(frame.Hero))lastDutyWarning=error;
                    Note(error,true);return;
                }
                activePlayer=p.EntityId;activeJob=job;activeZone=zone;
                engine.Start(frame,plan:startPlan);
                if(engine.Active)hints.Begin(frame,engine.HintState);
            }
        }catch(Exception ex){
            pending=false;CancelKit();
            startReadiness=default;
            hints.Clear();
            journal.Write($"操作异常 {ex.GetType().Name} {ex.Message}");
            EndTitle("登出请求异常，未重试");
            if(t-lastError>2){log.Error(ex,"EurekaHero 状态读取或操作失败");lastError=t;Note("操作异常，请立即检查双刃剑和血量",true);}
            if(engine.Phase==Stage.Run)engine.Hold("操作异常");
            else if(engine.Active && engine.Phase is not (Stage.Cancel or Stage.Guard or Stage.Exit))engine.Off("已终止准备");
        }finally{CloseIdle();}
    }
    private string Check()
    {
        if(kitRequest!=null)return "正在新建套装，请稍候";
        if(!isReady)return "等待角色载入";
        if(issue!="")return issue;
        if(frame.Busy||frame.Combat||frame.Hp<1)return "请先脱战、下坐骑，等待角色可操作";
        if(frame.Edge||frame.Walking)return "请等本轮双刃剑或死而不僵结束";
        if(startPlan.Path.Error is {} why)return why;
        if(frame.Job==32&&frame.Immune>0)return "请等待暗骑无敌结束再开始";
        if(!Engine.Allowed(frame.Zone))return "自动模式限优雷卡涌火或丰水之地";
        if(player.EffectiveLevel!=70)return $"等待同步至 70 级，当前 {player.EffectiveLevel} 级";
        if(frame.Stacks==16 && (!float.IsFinite(frame.StackTime)||frame.StackTime<=0))return "等待豪杰剩余时间";
        if(Engine.RequiredSupply(frame) is {} missing)return missing;
        return duty.StartProblem(frame.Hero)??"";
    }
    void IPort.Equip(Set gear)
    {
        if(!CanAct())return;
        var s=gear==Set.High?highSet:gear==Set.Alt?altSet:lowSet;
        if(ReadSet(s.Slot+1,activeJob,gear!=Set.High,out _)!=s){engine.Hold("已登记的套装发生变化");return;}
        var gs=RaptureGearsetModule.Instance();
        if(gs==null)return;
        if(PreparingGear&&!frame.Edge)
        {
            swap.Target(gear,s.Slot+1,frame.Time);
            if(ConfirmWindow()&&swap.SawDialog())journal.Write("存在确认窗口，暂停换装请求");
            if(!swap.Send(frame.Time))return;
        }
        int prior=gs->CurrentGearsetIndex;
        int res=gs->EquipGearset(s.Slot);
        journal.Write($"换装请求 {gear} 套装={s.Slot+1} 返回={res} 当前编号={prior+1}→{gs->CurrentGearsetIndex+1} 实装={frame.Gear} 主手目标={s.Items.Main}");
    }
    bool IPort.EdgeCooling()
    {
        if(!CanRun())return true;
        var am=ActionManager.Instance();
        return am==null||am->IsRecastTimerActive(ActionType.Action,(uint)Spell.Edge);
    }
    private StartReadiness startReadiness;
    private Availability InspectIdle(Spell skill)=>InspectAction(skill,true);
    Availability IPort.Inspect(Spell skill)=>InspectAction(skill,false);
    private Availability InspectAction(Spell skill,bool idle)
    {
        if((idle?engine.Active||!client.IsLoggedIn||Transition:!CanRun())||objects.LocalPlayer is not {} p)
            return new(Problem:"角色不可操作，已停止准备");
        var am=ActionManager.Instance();
        if(am==null)return new(Status:1);
        uint id=(uint)skill;
        var type=skill is Spell.Regen or Spell.Potion?ActionType.Item:ActionType.Action;
        if(type==ActionType.Item && (skill==Spell.Potion?instantCount:normalCount)<1)
            return new(Problem:"恢复药库存不足，请检查背包");
        uint status=am->GetActionStatus(type,id,p.GameObjectId);
        if(skill is Spell.Hero or Spell.Edge)
        {
            if(!idle)RefreshDuty(frame.Zone,frame.Hero);
            if(!duty.Loaded)return new(Status:1);
            var action=duty.Get(skill);
            if(action.Id!=0&&!action.Known)return new(Status:1);
            if(duty.StartProblem(frame.Hero) is {} problem)
            {
                if(!idle)lastDutyWarning=problem;
                return new(Problem:problem);
            }
            if(status==0)return default;
            if(action.Cooldown>0)return new(action.Cooldown,status);
        }
        if(status==0)return default;
        if(am->IsRecastTimerActive(type,id))
        {
            float left=am->GetRecastTime(type,id)-am->GetRecastTimeElapsed(type,id);
            if(left is >0 and <=300)return new(left,status);
        }
        return new(Status:status);
    }
    bool IPort.Cast(Spell skill)
    {
        if(!CanRun() || Engine.IsExtra(skill) && !engine.ExtraHealing)return false;
        var am=ActionManager.Instance();var p=objects.LocalPlayer;
        if(am==null||p==null)return false;
        uint id=(uint)skill;ulong target=p.GameObjectId;
        bool ok=false;
        uint status=am->GetActionStatus(skill is Spell.Regen or Spell.Potion?ActionType.Item:ActionType.Action,id,target);
        if(skill is Spell.Edge or Spell.Hero)
        {
            if(engine.Phase is Stage.Ready or Stage.Cast &&
               (ReadSet(high,activeJob,false,out _)!=highSet||ReadSet(low,activeJob,true,out _)!=lowSet||
                alt!=0&&ReadSet(alt,activeJob,true,out _)!=altSet))
            {engine.Forget();engine.Off("准备期间登记套装已变更，请重新启动");return false;}
            RefreshDuty(frame.Zone,frame.Hero);
            int slot=duty.Index(skill);
            if(slot<0||!duty.Get(skill).HasUses||duty.StartProblem(frame.Hero)!=null)
            {journal.Write($"{skill} 任务指令未满足，未发出。"+duty.Log(frame.Hero));return false;}
            if(status==0)
                ok=am->UseAction(ActionType.Action,id,target,mode:ActionManager.UseActionMode.Macro);
            if(!ok && !am->IsRecastTimerActive(ActionType.Action,id))
                ok=am->UseAction(ActionType.GeneralAction,(uint)(26+slot),target,mode:ActionManager.UseActionMode.Macro);
        }
        else if(skill is Spell.Regen or Spell.Potion)
        {
            if(status==0)
                ok=am->UseAction(ActionType.Item,id,target,65535,ActionManager.UseActionMode.Macro);
        }
        else if(status==0)
            ok=am->UseAction(ActionType.Action,id,target,mode:ActionManager.UseActionMode.Macro);
        journal.Write($"技能请求 {skill} id={id} 状态码={status} 发出={ok}");
        if(ok||skill is Spell.Living or Spell.Hallowed or Spell.Holmgang or Spell.Superbolide) Note($"{skill} {(ok?"已发出":"未发出")}");
        return ok;
    }
    bool IPort.RemoveEcho()
    {
        if(!CanRun()||!frame.Echo||engine.Phase!=Stage.Echo)return false;
        bool result=StatusManager.ExecuteStatusOff(42);
        Note($"请求取消超越之力 42，返回 {result}");
        return result;
    }
    bool IPort.RemoveEdge()
    {
        if(!CanRun()||!frame.Edge||engine.Phase is not (Stage.Cancel or Stage.Run))return false;
        return RequestEdgeOff();
    }
    private bool RequestEdgeOff()
    {
        bool result=StatusManager.ExecuteStatusOff(1653,frame.Player);
        Note($"请求取消 1653，返回 {result}");return result;
    }
    bool IPort.Leave()
    {
        if(!CanRun() || engine.Phase!=Stage.Exit)return false;
        return RequestLeave();
    }
    private bool RequestLeave()
    {
        if(!EventFramework.CanLeaveCurrentContent()){journal.Write("当前不可退本，未发出请求");return false;}
        EventFramework.LeaveCurrentContent(false);
        journal.Write("已请求退出当前副本，等待区域变化");
        if(engine.Active){leaveZone=frame.Zone;waitingLeaveUntil=clock.Elapsed.TotalSeconds+12;}
        log.Warning("[豪杰] 已请求正常退出当前优雷卡实例");return true;
    }
    private void Note(string message,bool announce=false)
    {
        note=message;journal.Write($"{engine.Phase} · {message}");
        log.Information($"[豪杰] {message}");
        if(history.Count>=160)history.Dequeue();
        history.Enqueue($"{DateTime.Now:HH:mm:ss.fff}  {message}");
        if(announce)chat.Print("[豪杰] "+message);
    }
    void IPort.Note(string message,bool announce)=>Note(message,announce);
}
