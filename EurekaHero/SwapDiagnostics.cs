using System.Text;
using Dalamud.Game.Chat;
using Dalamud.Game.Text.SeStringHandling;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.UI.Misc;

namespace EurekaHero;

public sealed unsafe partial class Plugin
{
    private readonly IToastGui toasts;
    private readonly SwapFeedback swap=new();
    private double nextDialogCheck;
    private bool PreparingGear=>engine.Phase is Stage.High or Stage.Low or Stage.Return;
    private static readonly (int Slot,InventoryType Store,string Label)[] GearStores=[
        (0,InventoryType.ArmoryMainHand,"主手"),(1,InventoryType.ArmoryOffHand,"副手"),
        (2,InventoryType.ArmoryHead,"头部"),(3,InventoryType.ArmoryBody,"身体"),
        (4,InventoryType.ArmoryHands,"手部"),(6,InventoryType.ArmoryLegs,"腿部"),
        (7,InventoryType.ArmoryFeets,"脚部"),(8,InventoryType.ArmoryEar,"耳部"),
        (9,InventoryType.ArmoryNeck,"颈部"),(10,InventoryType.ArmoryWrist,"腕部"),
        (11,InventoryType.ArmoryRings,"戒指"),(13,InventoryType.ArmorySoulCrystal,"职业水晶")];

    private bool ConfirmWindow()
    {
        for(int i=1;i<=2;i++)
        {
            var w=gui.GetAddonByName("SelectYesno",i);
            if(!w.IsNull&&w.IsVisible)return true;
        }
        return false;
    }
    private void OnGearLog(ILogMessage message)
    {
        if(disposed)return;
        uint id=message.LogMessageId;
        if(kitRequest?.Transfer is {} transfer && id is >=785 and <=788)
        {
            // 788 can be emitted for a different item. Only use it for diagnostics.
            if(id!=788)transfer.Rejection=id==785?"兵装库已满，未新建。":"游戏拒绝将装备放入兵装库，未新建。";
            journal.Write($"兵装库反馈 游戏消息 {id}，{transfer.Rejection??"仍需复核物品位置"}");
        }
        if(!swap.Waiting||!PreparingGear)return;
        if(id==755 && swap.Ack())journal.Write($"换装反馈 游戏消息 755，等待实际装备确认，目标={swap.Number}");
        if(swap.Error(SwapFeedback.Explain(id)))journal.Write($"换装反馈 游戏消息 {id} {swap.GameReason}");
    }
    private void OnGearToast(ref SeString message,ref bool handled)
    {
        if(disposed||!swap.Waiting||!PreparingGear)return;
        if(swap.Error(SwapFeedback.ExplainToast(message.TextValue)))journal.Write($"换装反馈 游戏红字 {swap.GameReason}");
    }
    private void ObserveSwap()
    {
        if(!swap.Waiting)return;
        if(frame.Gear==swap.Goal)
        {
            journal.Write($"实装已确认 套装={swap.Number} 次数={swap.Tries} 等待={(frame.Time-swap.Started)*1000:F0}ms");
            swap.Clear();return;
        }
        if(!PreparingGear||frame.Edge){swap.Clear();return;}
        if(frame.Time>=nextDialogCheck)
        {
            nextDialogCheck=frame.Time+.08;
            if(ConfirmWindow()&&swap.SawDialog())journal.Write("出现确认窗口，停止重复请求。未读取或操作确认内容。");
        }
    }
    private static uint[] Ids(Equipment e)=>[e.Main,e.Off,e.Head,e.Body,e.Hands,0,e.Legs,e.Feet,e.Ear,
        e.Neck,e.Wrist,e.Ring1,e.Ring2,e.Stone];
    // Idle snapshots are read-only. Log only the fresh check taken on start, before cancelling Echo.
    private string? CheckArmoury(bool record=true)
    {
        if(ConfirmWindow())return "请先处理游戏中的确认窗口，再开始叠层。";
        var inv=InventoryManager.Instance();
        if(inv==null)return "等待兵装库载入。";
        var worn=inv->GetInventoryContainer(InventoryType.EquippedItems);
        if(worn==null||!worn->IsLoaded||worn->Size<14)return "等待身上装备载入。";
        var hi=Ids(highSet.Items);var lo=Ids(lowSet.Items);
        var info=record?new StringBuilder($"换装预检 背包空格={inv->GetEmptySlotsInBag()} 兵装库空格"):null;
        Span<uint> held=stackalloc uint[514];
        string? problem=null;
        foreach(var (slot,store,label) in GearStores)
        {
            int width=slot==11?2:1;
            if(hi[slot]==0&&lo[slot]==0&&width==1&&RawItem(worn->GetInventorySlot(slot))==0)continue;
            var c=inv->GetInventoryContainer(store);
            if(c==null||!c->IsLoaded||c->Size is <=0 or >512)return $"等待兵装库的{label}栏载入。";
            int free=0,n=0;
            for(int i=0;i<width;i++)
            {
                var item=worn->GetInventorySlot(slot+i);
                if(item==null||item->IsSymbolic)return $"等待身上的{label}装备载入。";
                uint value=RawItem(item);
                if(value!=0)held[n++]=value;
            }
            int wornCount=n;
            for(int i=0;i<c->Size;i++)
            {
                var item=c->GetInventorySlot(i);
                if(item==null||item->IsSymbolic)return $"等待兵装库的{label}栏载入。";
                uint value=RawItem(item);
                if(value==0)free++;else held[n++]=value;
            }
            info?.Append($" {label}={free}/{c->Size}");
            if(slot==0)info?.Append($" 当前={(wornCount>0?held[0]:0)} 高={hi[0]} 低={lo[0]}");
            if(slot==0)
            {
                foreach(var (number,weapon) in new[]{(high,hi[0]),(low,lo[0])})
                {
                    if(weapon==0||held[..n].Contains(weapon))continue;
                    if(InBag(inv,weapon))
                    {
                        problem=$"{number} 号主手在背包里，请右键武器选择「放入兵装库」后再开始";
                        break;
                    }
                }
            }
            problem??=SwapFeedback.Verify(high,label,free,wornCount,held[..n],hi[slot],width==2?hi[slot+1]:0)
                ??SwapFeedback.Verify(low,label,free,wornCount,held[..n],lo[slot],width==2?lo[slot+1]:0);
        }
        if(info!=null)journal.Write(info.ToString());
        return problem;
    }
    private static bool InBag(InventoryManager* inv,uint raw)
    {
        if(inv==null||raw==0)return false;
        foreach(var type in BagTypes)
        {
            var bag=inv->GetInventoryContainer(type);
            if(bag==null||!bag->IsLoaded||bag->Size is <=0 or >512)continue;
            for(int i=0;i<bag->Size;i++)
                if(RawItem(bag->GetInventorySlot(i))==raw)return true;
        }
        return false;
    }
    string? IPort.GearFailure(Set target)
    {
        if(!swap.Waiting||target!=swap.Goal)return null;
        var inv=InventoryManager.Instance();
        var expected=Ids(target==Set.High?highSet.Items:lowSet.Items);
        Span<uint> worn=stackalloc uint[14];
        for(int i=0;i<14;i++)worn[i]=RawItem(ItemAt(inv,InventoryType.EquippedItems,i));
        var actual=Ids(Equipment.Read(worn));
        string? first=null;
        var report=new StringBuilder($"换装未确认 目标={swap.Number} 尝试={swap.Tries} 客户端成功消息={swap.Acknowledged} 确认框={swap.Dialog}");
        foreach(var (slot,_,label) in GearStores)
        {
            for(int j=slot;j<slot+(slot==11?2:1);j++)
            {
                if(expected[j]==actual[j])continue;
                first??=$"{label}不符";
                report.Append($" {label}实装={actual[j]}/目标={expected[j]}");
            }
        }
        bool mainDifferent=expected[0]!=0&&expected[0]!=actual[0];
        bool inBag=mainDifferent&&InBag(inv,expected[0]);
        if(mainDifferent)report.Append($" 目标主手在背包={inBag}");
        journal.Write(report.ToString());
        return swap.Describe(frame.Gear,first,inBag);
    }
}
