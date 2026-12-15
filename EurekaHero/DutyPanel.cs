using Dalamud.Bindings.ImGui;
using FFXIVClientStructs.FFXIV.Client.Game;

namespace EurekaHero;

public sealed unsafe partial class Plugin
{
    private DutyUses duty;
    private double nextDuty;
    private string? lastDutyWarning;

    private static DutySlot ReadSlot(DutyActionManager* manager,ushort slot)
    {
        uint id=DutyActionManager.GetDutyActionId(slot);
        if(id==0)return default;
        int left=slot<manager->CurCharges.Length?manager->CurCharges[slot]:-1;
        int max=slot<manager->MaxCharges.Length?manager->MaxCharges[slot]:-1;
        float cooldown=0;
        if(slot<manager->Recast.Length)
        {
            var r=manager->Recast[slot];
            if(r.IsActive && r.Total-r.Elapsed is >0 and <=180)cooldown=r.Total-r.Elapsed;
        }
        return new(id,left,max,cooldown);
    }
    private static DutyUses ReadDuty(uint zone)
    {
        if(!Engine.Allowed(zone))return default;
        var manager=DutyActionManager.GetInstanceIfReady();
        return manager==null?default:new(true,ReadSlot(manager,0),ReadSlot(manager,1));
    }
    private void RefreshDuty(uint zone,bool hero)
    {
        var live=ReadDuty(zone);
        if(journal.Active && engine.Active && (!duty.SameStock(live)||frame.Hero!=hero))
            journal.Write("任务指令变化 "+live.Log(hero));
        duty=live;
        if(lastDutyWarning!=null && lastDutyWarning!=live.StartProblem(hero))
        {
            if(note==lastDutyWarning)note="空闲";
            lastDutyWarning=null;
        }
    }
    private void DrawDuty()
    {
        if(!Engine.Allowed(frame.Zone))
        {
            ImGui.TextDisabled("进入涌火或丰水之地后读取任务指令。");
            return;
        }
        var hero=duty.Get(Spell.Hero);
        var edge=duty.Get(Spell.Edge);
        Hint(duty.Describe(Spell.Hero,frame.Hero),frame.Hero?Qualified:
            !duty.Loaded||hero.Id!=0&&!hero.Known?Warm:!hero.HasUses?Danger:hero.Cooldown>0?Warm:Good);
        Hint(duty.Describe(Spell.Edge,frame.Hero),!duty.Loaded||edge.Id!=0&&!edge.Known?Warm:
            !edge.HasUses?Danger:edge.Cooldown>0?Warm:Good);
        static bool Other(uint id)=>id!=0 && id!=(uint)Spell.Hero && id!=(uint)Spell.Edge;
        if(Other(duty.First.Id)||Other(duty.Second.Id))
            ImGui.TextDisabled($"当前指令　{Skill(duty.First.Id)} / {Skill(duty.Second.Id)}");
    }
}
