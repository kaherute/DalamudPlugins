using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace EurekaHero;

public sealed unsafe partial class Plugin
{
    private static WeaponStamp Stamp(InventoryItem* item)
    {
        ulong materia=0,grades=0;
        for(int i=0;i<4;i++)materia|=(ulong)item->Materia[i]<<(16*i);
        for(int i=0;i<5;i++)grades|=(ulong)item->MateriaGrades[i]<<(8*i);
        return new(RawItem(item),item->GlamourId,item->Condition,item->SpiritbondOrCollectability,
            item->CrafterContentId,item->Stains[0],item->Stains[1],materia,item->Materia[4],grades);
    }
    private bool MenuVisible()
    {
        foreach(var name in new[]{"ContextMenu","ContextSub"})
        {
            var a=gui.GetAddonByName(name);
            if(!a.IsNull&&a.IsVisible)return true;
        }
        return false;
    }
    private void BeginTransfer(KitRequest request,InventoryManager* inv,InventoryItem* src,double now)
    {
        var chest=inv->GetInventoryContainer(InventoryType.ArmoryMainHand);
        if(chest==null||!chest->IsLoaded||chest->Size is <=0 or >512)
        {EndKit("兵装库尚未载入，未移动武器。");return;}
        if(MenuVisible()){EndKit("请先收起游戏中的右键菜单，再新建套装。");return;}
        var empty=new bool[chest->Size];
        for(int i=0;i<empty.Length;i++)
        {
            var item=chest->GetInventorySlot(i);
            empty[i]=item!=null&&!item->IsSymbolic&&item->ItemId==0;
        }
        var w=request.Initial.Weapon;
        var move=new KitTransfer(Stamp(src),empty);
        kitRequest=request with {Transfer=move,Expires=now+20};
        var inventory=AgentInventory.Instance();
        var ctx=AgentInventoryContext.Instance();
        if(inventory==null||ctx==null||ctx->BlockingAddonId!=0)
        {ManualTransfer(move,"当前无法打开物品菜单");return;}
        move.Owner=inventory->GetAddonId();
        move.MenuUntil=now+.65;
        kitResult="正在核对「放入兵装库」…";
        journal.Write($"请求打开背包物品菜单 来源={w.Place}/{w.Slot} 目标={w.Raw}");
        ctx->OpenForItemSlot(ContainerOf(w.Place),w.Slot,0,move.Owner);
        // Read the final displayed rows after other plugins have populated the menu.
        nextRead=0;
    }
    private void ManualTransfer(KitTransfer move,string detail)
    {
        move.MenuUntil=0;
        kitResult="请右键背包中的推荐武器，选择「放入兵装库」。确认入库后将自动新建。";
        journal.Write($"未自动选择菜单（{detail}），等待手动放入兵装库");
    }
    // The CN API 15 ContextMenu header occupies eight values. No fixed row number is used.
    private static string[] MenuLabels(ReadOnlySpan<AtkValue> values)
    {
        if(values.Length<9||values[0].Type is not (AtkValueType.Int or AtkValueType.UInt))return [];
        int count=values[0].Int;
        if(count is <1 or >32 || count>values.Length-8)return [];
        var labels=new string[count];
        for(int i=0;i<count;i++)
        {
            ref readonly var value=ref values[8+i];
            if(value.Type is not (AtkValueType.String or AtkValueType.ManagedString or AtkValueType.ConstString)||
                value.String.Value==null)return [];
            labels[i]=value.String.ToString();
        }
        return labels;
    }
    private void TryStore(KitTransfer move,OwnedWeapon w,InventoryItem* src,double now)
    {
        var ctx=AgentInventoryContext.Instance();
        if(now>move.MenuUntil||ctx==null||ctx->BlockingAddonId!=0||ctx->OwnerAddonId!=move.Owner||
           ctx->TargetInventoryId!=ContainerOf(w.Place)||ctx->TargetInventorySlotId!=w.Slot||
           ctx->TargetInventorySlot!=src||src->Quantity!=1||!move.Matches(Stamp(src)))
        {ManualTransfer(move,"菜单来源未确认或超时");return;}
        var sub=gui.GetAddonByName("ContextSub");
        if(!sub.IsNull&&sub.IsVisible){ManualTransfer(move,"有子菜单");return;}
        var menu=gui.GetAddonByName<AddonContextMenu>("ContextMenu",1);
        if(menu==null||!menu->IsVisible||!menu->IsReady){nextRead=0;return;}
        var native=MenuLabels(ctx->EventParams);
        var shown=MenuLabels(menu->AtkValuesSpan);
        int index=KitTransfer.MatchMenu(native,shown,ctx->ContextItemDisabledMask,ctx->ContextItemSubmenuMask);
        if(index<0||ctx->IsContextItemDisabled(index))
        {ManualTransfer(move,$"无法唯一确认可用的「放入兵装库」 原生={native.Length} 显示={shown.Length}");return;}
        // Consume this attempt before notifying the game. Never choose again on timeout.
        move.MenuUntil=0;move.Submitted=true;
        kitResult="正在确认武器已移入兵装库…";
        bool result=menu->OnMenuSelected(index,0);
        journal.Write($"选择「放入兵装库」 行={index} 返回={result}，等待物品位置变化");
    }
    private CreateStep ObserveTransfer(KitRequest request,InventoryManager* inv,OwnedWeapon w,double now,out string why)
    {
        why="";
        var move=request.Transfer!;
        var before=request.Initial.Weapon;
        var src=ItemAt(inv,ContainerOf(before.Place),before.Slot);
        if(ConfirmWindow()||src==null||src->IsSymbolic||src->ItemId!=0&&
            (src->Quantity!=1||!move.Matches(Stamp(src))))
        {why="背包栏位已变更或有确认窗口，已停止新建。";return CreateStep.Stop;}
        if(move.Rejection!=null){why=move.Rejection;return CreateStep.Stop;}
        if(move.MenuUntil>0)
        {
            if(w==before&&src->ItemId!=0){TryStore(move,before,src,now);return CreateStep.Wait;}
            move.MenuUntil=0;
        }
        var dst=w.Place==WeaponLocation.Armory?ItemAt(inv,InventoryType.ArmoryMainHand,w.Slot):null;
        WeaponStamp? stamp=dst!=null&&!dst->IsSymbolic&&dst->Quantity==1?Stamp(dst):null;
        bool first=move.SeenSlot<0;
        var result=move.Observe(now,w,src->ItemId==0,stamp,out why);
        if(first&&move.SeenSlot>=0)
        {
            kitResult="已读到主手，正在复核背包和兵装库…";
            journal.Write($"背包原位已空，兵装库主手栏 {move.SeenSlot} 读到匹配武器，等待稳定");
        }
        if(result==CreateStep.Register)
            journal.Write($"兵装库复核通过 栏位={move.SeenSlot} 稳定={(now-move.SeenAt)*1000:F0}ms 菜单请求={move.Submitted}");
        return result;
    }
}
