using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.UI.Misc;
using Dalamud.Game.ClientState.Conditions;
using Lumina.Excel.Sheets;
using Sets=FFXIVClientStructs.FFXIV.Client.UI.Misc.RaptureGearsetModule;

namespace EurekaHero;

public sealed unsafe partial class Plugin
{
    private KitOffer offer;
    private KitRequest? kitRequest;
    private double nextOffer;
    private string kitResult="";
    private bool kitJustChanged;
    private static readonly InventoryType[] BagTypes=[InventoryType.Inventory1,InventoryType.Inventory2,
        InventoryType.Inventory3,InventoryType.Inventory4];

    private void ResetKit()
    {
        CancelKit();offer=default;kitResult="";nextOffer=nextScan=0;browseJob=0;mapNote="";
    }
    private void CancelKit()
    {
        if(kitRequest==null)return;
        EndKit(kitRequest.Value.Transfer is {Submitted:true}?"已停止新建。已发出的兵装库移动请求无法撤回。":"已取消新建套装。");
    }
    private void EndKit(string msg,bool changed=false)
    {
        kitRequest=null;kitResult=msg;nextOffer=nextScan=nextRead=0;
        if(changed){engine.Forget();routeOnOpen=true;kitJustChanged=true;}
        Note(msg,true);
        if(journal.Active)CloseIdle();
    }
    private void QueueKit()
    {
        if(kitRequest!=null||!offer.Ready||pending||engine.Active||title.Active||
            waitingLeaveUntil>0||afterLogoutUntil>0||jobIndex<0||!visible||idleTab!=1)return;
        kitRequest=new(player.ContentId,frame.Player,frame.Job,frame.Zone,offer,clock.Elapsed.TotalSeconds+5);
        kitResult="正在核对武器和空位…";nextRead=0;
    }
    private static InventoryItem* ItemAt(InventoryManager* inv,InventoryType type,int slot)
    {
        if(inv==null)return null;
        var c=inv->GetInventoryContainer(type);
        return c==null||!c->IsLoaded||slot<0||slot>=c->Size?null:c->GetInventorySlot(slot);
    }
    private static uint RawItem(InventoryItem* item)=>item==null||item->IsSymbolic||item->ItemId==0
        ?0:Equipment.Raw(item->ItemId,(item->Flags&InventoryItem.ItemFlags.HighQuality)!=0);
    private static InventoryType ContainerOf(WeaponLocation loc)=>loc switch
    {
        WeaponLocation.Worn=>InventoryType.EquippedItems,
        WeaponLocation.Armory=>InventoryType.ArmoryMainHand,
        >=WeaponLocation.Bag1 and <=WeaponLocation.Bag4=>BagTypes[(int)loc-(int)WeaponLocation.Bag1],
        _=>throw new ArgumentOutOfRangeException(nameof(loc))
    };
    private static OwnedWeapon FindWeapon(InventoryManager* inv,uint id,out int free,out bool loaded)
    {
        OwnedWeapon best=default;
        free=-1;loaded=true;
        for(var place=WeaponLocation.Worn;place<=WeaponLocation.Bag4;place++)
        {
            var c=inv->GetInventoryContainer(ContainerOf(place));
            if(c==null||!c->IsLoaded||c->Size is <=0 or >512){loaded=false;continue;}
            int n=place==WeaponLocation.Worn?1:c->Size;
            for(int i=0;i<n;i++)
            {
                var item=c->GetInventorySlot(i);
                if(item==null||item->IsSymbolic)continue;
                if(place==WeaponLocation.Armory&&item->ItemId==0&&free<0)free=i;
                if(item->ItemId%1000000==id&&item->Quantity>0)
                    best=best.Consider(id,new(place,i,RawItem(item)));
            }
        }
        return best;
    }
    private static int SameKit(Sets* sets,Kit kit,uint weapon)
    {
        if(weapon==0)return 0;
        var desired=kit.Low(weapon);
        Span<uint> ids=stackalloc uint[14];
        for(int i=0;i<Math.Min(100,sets->Entries.Length);i++)
        {
            ref var g=ref sets->Entries[i];
            if((g.Flags&Sets.GearsetFlag.Exists)==0||g.ClassJob!=kit.Job||g.Items.Length<14)continue;
            for(int j=0;j<14;j++)ids[j]=g.Items[j].ItemId;
            if(Equipment.Read(ids)==desired)return g.Id+1;
        }
        return 0;
    }
    private static int FreeSet(Sets* gs,InventoryManager* inv)
    {
        int empty=gs->FirstEmptyGearsetSlot();
        if(empty is <0 or >=100||empty>=gs->Entries.Length||
            (gs->Entries[empty].Flags&Sets.GearsetFlag.Exists)!=0)return -1;
        int used=0;
        foreach(ref var x in gs->Entries)if((x.Flags&Sets.GearsetFlag.Exists)!=0)used++;
        int limit=inv->GetPermittedGearsetCount();
        return used<limit&&empty<limit?empty:-1;
    }
    private KitOffer InspectKit(Kit kit)
    {
        var inv=InventoryManager.Instance();var gs=Sets.Instance();
        if(inv==null||gs==null||player.ContentId==0||gs->CharacterContentId!=0&&gs->CharacterContentId!=player.ContentId)
            return KitOffer.Inspect(default,0,-1,-1,"正在读取装备套装和背包…");
        var weapon=FindWeapon(inv,kit.Weapon.Id,out var free,out var loaded);
        int existing=SameKit(gs,kit,weapon.Raw);
        string? problem=null;
        if(!loaded)problem="等待背包和兵装库载入。";
        else if(weapon.Found)
        {
            if(frame.Hp<=0||frame.Combat||frame.Busy||frame.Edge||frame.Walking||TitleBusy||afterLogoutUntil>0||
                condition[ConditionFlag.OccupiedInQuestEvent]||condition[ConditionFlag.OccupiedInCutSceneEvent])
                problem="请先脱战、下坐骑并关闭商店等操作窗口。";
            else if(RawItem(ItemAt(inv,InventoryType.EquippedItems,13))!=kit.Stone||player.ClassJob.RowId!=kit.Job)
                problem="请先装备当前职业的职业水晶。";
            else if(player.Level<data.GetExcelSheet<Item>().GetRow(kit.Weapon.Id).LevelEquip)
                problem="当前职业等级不足以装备这件武器。";
        }
        return KitOffer.Inspect(weapon,existing,weapon.Found&&existing==0?FreeSet(gs,inv):-1,free,problem);
    }
    private void UpdateKit(double now)
    {
        if(kitRequest==null&&now<nextOffer)return;
        nextOffer=now+.45;
        try
        {
            var kit=GearGuide.Kits.First(k=>k.Job==frame.Job);
            offer=InspectKit(kit);
            if(kitRequest is not {} request)return;
            if(!journal.Active)journal.Begin("新建推荐套装");
            if(pending||engine.Active||title.Active||idleTab!=1||
               GearReview.GuideJob(frame.Job,browseJob)!=frame.Job){CancelKit();return;}
            var action=request.Next(player.ContentId,frame,offer,out string why);
            if(action==CreateStep.Stop){EndKit(why);return;}
            var inv=InventoryManager.Instance();
            if(inv==null){EndKit("物品列表暂不可用。");return;}
            var w=offer.Weapon;
            if(action==CreateStep.Wait)
            {
                action=ObserveTransfer(request,inv,w,now,out why);
                if(action==CreateStep.Wait)return;
                if(action==CreateStep.Stop){EndKit(why);return;}
            }
            if(ConfirmWindow()){EndKit("请先处理游戏中的确认窗口，未新建套装。");return;}
            var src=ItemAt(inv,ContainerOf(w.Place),w.Slot);
            if(src==null||RawItem(src)!=w.Raw||w.Raw%1000000!=kit.Weapon.Id||src->Quantity!=1)
            {EndKit("武器位置已改变，请重新核对。");return;}
            journal.Write($"职业 {frame.Job} 物品 {w.Raw} 来源 {w.Place} 栏位 {w.Slot} 目标套装 {offer.EmptySet+1} 操作 {action}");
            if(action==CreateStep.Move)
            {
                var dst=ItemAt(inv,InventoryType.ArmoryMainHand,offer.EmptyArmory);
                if(dst==null||dst->IsSymbolic||dst->ItemId!=0||!w.InBag){EndKit("兵装库空位已变化，未移动。");return;}
                BeginTransfer(request,inv,src,now);
                return;
            }
            kitRequest=null; // A native create is never retried automatically.
            RegisterKit(kit,inv,src);
        }
        catch(Exception ex)
        {
            log.Warning(ex,"读取或新建推荐低装失败");
            offer=KitOffer.Inspect(default,0,-1,-1,"未能读取背包或套装，请重新打开面板。");
            if(kitRequest!=null||journal.Active)EndKit("新建中断，请先检查套装列表和武器位置，未自动重试。");
            nextOffer=now+3;
        }
    }
    private void RegisterKit(Kit kit,InventoryManager* inv,InventoryItem* weapon)
    {
        var gs=Sets.Instance();
        int slot=offer.EmptySet;
        if(gs==null||slot<0||FreeSet(gs,inv)!=slot||SameKit(gs,kit,offer.Weapon.Raw)>0||
            RawItem(ItemAt(inv,InventoryType.EquippedItems,13))!=kit.Stone)
        {EndKit("套装或职业水晶已变化，未新建。");return;}
        var main=new Sets.GearsetItem{ItemId=offer.Weapon.Raw,GlamourId=weapon->GlamourId,
            Stain0Id=weapon->Stains[0],Stain1Id=weapon->Stains[1]};
        weapon->Materia.CopyTo(main.Materia);
        weapon->MateriaGrades.CopyTo(main.MateriaGrades);
        uint ilvl=data.GetExcelSheet<Item>().GetRow(kit.Weapon.Id).LevelItem.RowId;
        int before=gs->CurrentGearsetIndex;
        int created=gs->CreateGearset();
        journal.Write($"创建返回 {created} 预计 {slot}");
        if(created!=slot||created is <0 or >=100||!gs->IsValidGearset(created))
        {EndKit("未确认新套装编号，请检查装备套装列表，未继续写入。");return;}
        var entry=gs->GetGearset(created);
        if(entry==null||entry->Id!=created||entry->ClassJob!=kit.Job||entry->Items.Length!=14||
            entry->Items[13].ItemId!=kit.Stone||(entry->Flags&Sets.GearsetFlag.Exists)==0)
        {EndKit($"新建的 {created+1} 号与预期不符，保留原始快照，请检查。");return;}
        // Prepare a value copy first. Replace only the new entry, never a user's existing slot.
        var next=*entry;
        FillLowSet(ref next,kit,main,ilvl);
        *entry=next;
        if(gs->CurrentGearsetIndex==created&&before!=created&&
           (before is -1 or 255||before is >=0 and <100&&gs->IsValidGearset(before)))
            gs->CurrentGearsetIndex=before;
        gs->HasChanges=true;
        gs->SaveFile(false);
        if(ReadSet(created+1,kit.Job,true,out _) is not {} result||result.Items!=kit.Low(main.ItemId))
        {EndKit($"未能核对 {created+1} 号低装，请检查套装列表。");return;}
        EndKit($"已新建 {created+1} 号{ Name(kit.Job) }低装，{kit.Weapon.Name}和职业水晶。当前穿着未变。",true);
    }
    internal static void FillLowSet(ref Sets.GearsetEntry entry,Kit kit,Sets.GearsetItem main,uint level)
    {
        if(entry.ClassJob!=kit.Job||kit.Stone==0||main.ItemId%1000000!=kit.Weapon.Id||entry.Items.Length!=14)
            throw new ArgumentException("套装职业或主手不符");
        entry.Items.Clear();entry.GlassesIds.Clear();
        entry.Items[0]=main;
        entry.Items[13].ItemId=kit.Stone;
        entry.ItemLevel=(short)(level*(kit.Job==19?1:2)/12);
        entry.Flags&=~Sets.GearsetFlag.MainHandMissing;
        entry.Name.Clear();
        entry.NameString="豪杰·"+Name(kit.Job);
    }
}
