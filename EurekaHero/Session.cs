using System.Diagnostics;
using Dalamud.Plugin.Services;
using Dalamud.Game.ClientState.Conditions;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Client.UI;

namespace EurekaHero;

public sealed unsafe partial class Plugin
{
    private readonly IGameGui gui;
    private readonly RunLog journal;
    private readonly TitleRequest title=new();
    private double waitingLeaveUntil,afterLogoutUntil;
    private uint leaveZone,recheckZone;
    private ulong recheckActor;
    private double returnSeen,clickedTitle;
    private bool TitleBusy=>condition[ConditionFlag.LoggingOut]||condition[ConditionFlag.TradeOpen]||
        condition[ConditionFlag.WaitingForDutyFinder]||condition[ConditionFlag.WaitingForDuty]||
        condition[ConditionFlag.WaitingToVisitOtherWorld]||condition[ConditionFlag.OccupiedInQuestEvent];
    private int? clickedStacks;
    private void OpenLogs()
    {
        try{
            Directory.CreateDirectory(journal.DirectoryPath);
            Process.Start(new ProcessStartInfo(journal.DirectoryPath){UseShellExecute=true});
        }catch(Exception ex){Note("打开失败 "+ex.Message,true);}
    }
    private static string Sample(Frame f)=>$"区域={f.Zone} {Name(f.Job)} HP={f.Hp}/{f.Max} MP={f.Mp} 档={f.Gear} 豪杰记忆={f.Hero} 层={f.Stacks} 时长={f.StackTime:F2}s 超越={f.Echo} 双刃={f.Edge}/{f.Param}/{f.Remaining:F2}s 药={f.Hot} 黑盾={f.BlackestNight} 无敌={f.Immune:F2}s 死而不僵={f.Walking} 极光={f.Aurora}";
    private void BeginLog(string kind)
    {
        journal.Begin(kind);
        journal.Write(Sample(frame));
        if(!title.Active)
            journal.Write($"套装 高={high} 低={low} 自动={Automatic} 小队估计={partyBonus}% {previewInfo} {duty.Log(frame.Hero)} 优雷卡恢复药={normalCount} 逸级HQ={instantCount} 额外治疗={frame.ExtraHealing} 等待恢复冷却={frame.WaitRecovery}");
    }
    private void Observe(Frame prev)
    {
        if(!journal.Active||prev.Player!=frame.Player||prev.Zone!=frame.Zone)return;
        if(prev.Hp!=frame.Hp||prev.Mp!=frame.Mp||prev.Max!=frame.Max||prev.Gear!=frame.Gear||prev.Stacks!=frame.Stacks||
            frame.StackTime>prev.StackTime+2||prev.Hero!=frame.Hero||prev.Echo!=frame.Echo||prev.Hot!=frame.Hot||
            prev.BlackestNight!=frame.BlackestNight||prev.Aurora!=frame.Aurora||prev.Edge!=frame.Edge||prev.Param!=frame.Param||
            prev.Walking!=frame.Walking||(prev.Immune>0)!=(frame.Immune>0))
            journal.Write($"实测 {Sample(frame)} ΔHP={frame.Hp-prev.Hp:+#;-#;0} ΔMP={frame.Mp-prev.Mp:+#;-#;0}");
    }
    private void CloseIdle()
    {
        if(journal.Active&&kitRequest==null&&!engine.Active&&!title.Active&&waitingLeaveUntil==0&&afterLogoutUntil==0)
        {journal.Write("最后采样 "+Sample(frame));journal.End();}
    }
    private void EndTitle(string status)
    {
        if(!title.Active)return;
        title.Stop(status);Note(status);CloseIdle();
    }
    private void OnLogout(int type,int code)
    {
        ResetKit();
        hints.Clear();pending=false;isReady=false;engine.ResetSeries();
        if(!title.Active)return;
        returnSeen=0;
        recheckZone=frame.Zone;
        afterLogoutUntil=clock.Elapsed.TotalSeconds+240;
        EndTitle($"观察到客户端登出 type={type} code={code}，点击后 {clock.Elapsed.TotalSeconds-clickedTitle:F2}s，等待重登");
    }
    private void CheckReturn(double now)
    {
        if(afterLogoutUntil<=0)return;
        if(now>=afterLogoutUntil)
        {
            afterLogoutUntil=0;
            journal.Write("未在 240 秒内观察到重新登录原区域");CloseIdle();
        }
    }
    private void ObserveReturn(double t)
    {
        if(afterLogoutUntil<=0||player.ContentId==0)return;
        if(player.ContentId!=recheckActor)
        {
            afterLogoutUntil=0;journal.Write("角色已变更，停止观察");CloseIdle();return;
        }
        if(returnSeen==0)
        {
            returnSeen=t;
            journal.Write($"重登后已进图，点击后 {t-clickedTitle:F2}s，区域={frame.Zone} 原区域={recheckZone}");
        }
        if(t-returnSeen<6 && !(frame.Echo && t-returnSeen>=.5) && !pending)return;
        afterLogoutUntil=0;
        Note($"重登复核 区域={frame.Zone} 原区域={recheckZone} 超越之力={frame.Echo} 层={frame.Stacks} 余时={frame.StackTime:F1}s");
        CloseIdle();
    }
    private void BeginTitle()
    {
        if(!engine.Active&&!pending&&waitingLeaveUntil==0&&!TitleBusy&&afterLogoutUntil==0&&
            title.Begin(frame,clock.Elapsed.TotalSeconds))
        {
            clickedTitle=clock.Elapsed.TotalSeconds;recheckActor=player.ContentId;
            BeginLog("快速返回标题");
        }
    }
    private void StepTitle()
    {
        if(title.Observing)
        {
            if(title.Expired(frame.Time))EndTitle("未观察到客户端登出，未重试");
            return;
        }
        if(TitleBusy||player.ContentId==0||player.ContentId!=recheckActor)
        {EndTitle("正在排队、交易、登出或角色已变更，未继续操作");return;}
        var popup=gui.GetAddonByName<AddonSelectYesno>("SelectYesno",1);
        var action=title.Step(frame,popup!=null);
        switch(action)
        {
            case TitleAction.Direct:
                var lobby=AgentLobby.Instance();
                if(lobby==null||!lobby->IsLoggedIn||!lobby->IsLoggedIntoZone||
                    lobby->FramesUntilLogout!=0||lobby->LogoutShouldCloseGame)
                {EndTitle("大厅未就绪或已有登出流程，未执行快速返回");return;}
                // Only a local lobby transition. Never infer the zone server has released this character.
                Note("手动快速返回标题，等待本地登出事件");
                lobby->HandleLogout(isExiting:false,framesUntilLogout:60);
                break;
            case TitleAction.Stop:Note(title.Result,true);break;
        }
    }
    private void ObserveLeave(uint zone,double now)
    {
        if(waitingLeaveUntil==0)return;
        bool changed=zone!=0&&zone!=leaveZone;
        if(!changed && now<waitingLeaveUntil)return;
        waitingLeaveUntil=0;
        Note(changed?$"已确认离开区域 {leaveZone} → {zone}":"退本请求后 12 秒未确认离开");
    }
}
