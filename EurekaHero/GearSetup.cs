namespace EurekaHero;

// Eligibility is intentionally independent of location, duty actions and mandatory supplies.
internal readonly record struct GearReview(GearPair? Available,string Problem)
{
    public bool Selected=>Problem.Length==0 && Available!=null;
    public int Tab=>Available.HasValue?0:1;
    public static GearReview Check(bool tank,GearPair configured,string issue,Route path,GearPair? other)
    {
        if(!tank)return new(null,"当前不是坦克职业。请切换坦克自动匹配，或先选择职业查看推荐。");
        string why=issue.Length!=0?issue:path.Error??"";
        if(why.Length==0&&configured is {High:>0,Low:>0} && configured.High!=configured.Low)
            return new(configured,"");
        return new(other==configured?null:other,why.Length>0?why:"尚未找到完整的高装和低装。");
    }
    public static uint GuideJob(uint current,uint custom)=>
        GearGuide.Kits.Any(x=>x.Job==custom)?custom:GearGuide.Kits.Any(x=>x.Job==current)?current:0;
}

internal enum WeaponLocation { Missing, Worn, Armory, Bag1, Bag2, Bag3, Bag4 }
internal readonly record struct OwnedWeapon(WeaponLocation Place,int Slot,uint Raw)
{
    public bool InBag=>Place is >=WeaponLocation.Bag1 and <=WeaponLocation.Bag4;
    public bool Found=>Place!=WeaponLocation.Missing;
    public bool Hq=>Raw>=1000000;
    public string Where=>Place switch
    {
        WeaponLocation.Worn=>"当前已装备",
        WeaponLocation.Armory=>"兵装库主手栏",
        WeaponLocation.Missing=>"背包和兵装库中未找到",
        _=>$"背包第 {(int)Place-(int)WeaponLocation.Bag1+1} 页"
    };
    public OwnedWeapon Consider(uint wanted,OwnedWeapon candidate)
    {
        if(!candidate.Found||candidate.Raw%1000000!=wanted)return this;
        return !Found || Hq&&!candidate.Hq || Hq==candidate.Hq&&(int)candidate.Place<(int)Place?candidate:this;
    }
}

internal readonly record struct KitOffer(OwnedWeapon Weapon,int Existing,int EmptySet,int EmptyArmory,string? Block)
{
    public bool Ready=>Weapon.Found && Existing==0 && EmptySet is >=0 and <100 &&
        (!Weapon.InBag||EmptyArmory>=0) && Block==null;
    public static KitOffer Inspect(OwnedWeapon weapon,int existing,int empty,int armory,string? error)
    {
        if(existing>0)error=$"已有相同的推荐低装（{existing} 号），无需重复新建。";
        else if(!weapon.Found)error??="背包和兵装库中未找到推荐武器。";
        else if(empty is <0 or >=100)error??="没有可用的套装栏位，请先腾出一个空位。";
        else if(weapon.InBag && armory<0)error??="兵装库主手栏已满，请先腾出一个空位。";
        return new(weapon,existing,empty,armory,error);
    }
}

internal enum CreateStep { Stop, Move, Wait, Register }
internal readonly record struct KitRequest(ulong Character,uint Actor,uint Job,uint Zone,KitOffer Initial,double Expires,KitTransfer? Transfer=null)
{
    public bool Moved=>Transfer!=null;
    public CreateStep Next(ulong character,Frame f,KitOffer live,out string message)
    {
        message="";
        if(Character==0||Character!=character||Actor!=f.Player||Job!=f.Job||Zone!=f.Zone)
            message="角色、职业或区域已变更，已取消新建。";
        else if(f.Time>=Expires)
            message=Moved?"未确认武器入库，未新建。请在背包中右键武器，选择「放入兵装库」后重试。":"新建请求已过期，请重试。";
        else if(!Initial.Ready||f.Hp<=0||f.Edge||f.Walking||f.Combat||f.Busy)
            message="当前无法新建，请先脱战并关闭商店或其他操作窗口。";
        else if(live.Existing>0)message=live.Block??"已存在相同的低装。";
        else if(Moved && !live.Weapon.Found && Transfer!.SeenSlot<0)return CreateStep.Wait;
        else if(Moved && Transfer!.SeenSlot>=0 && live.Weapon.Place!=WeaponLocation.Armory)
            message="武器入库后位置再次改变，未新建。请核对背包和兵装库。";
        else if(!live.Ready)message=live.Block??"当前无法新建套装。";
        else if(Initial.EmptySet!=live.EmptySet || live.Weapon.Raw!=Initial.Weapon.Raw ||
            live.Weapon!=Initial.Weapon && !(Moved && live.Weapon.Place==WeaponLocation.Armory) ||
            !Moved && live.Weapon.InBag && live.EmptyArmory!=Initial.EmptyArmory)
            message="武器位置或空位发生变化，请核对后重试。";
        else if(Moved)return CreateStep.Wait;
        else return live.Weapon.InBag?CreateStep.Move:CreateStep.Register;
        return CreateStep.Stop;
    }
}

// Location is deliberately excluded. Compare the same weapon before and after the game's move.
internal readonly record struct WeaponStamp(uint Raw,uint Glamour,ushort Condition,ushort Bond,
    ulong Crafter,byte Dye0,byte Dye1,ulong Materia,ushort LastMateria,ulong Grades);

internal sealed class KitTransfer(WeaponStamp original,bool[] previouslyEmpty)
{
    public int SeenSlot {get;private set;}=-1;
    public double SeenAt {get;private set;}
    public bool Submitted {get;set;}
    public double MenuUntil {get;set;}
    public uint Owner {get;set;}
    public string? Rejection {get;set;}
    public bool Matches(WeaponStamp stamp)=>original==stamp;
    private int samples;
    public CreateStep Observe(double now,OwnedWeapon weapon,bool sourceEmpty,WeaponStamp? destination,out string reason)
    {
        reason="";
        if(Rejection!=null)reason=Rejection;
        else if(weapon.Place!=WeaponLocation.Armory||!sourceEmpty)
        {
            if(SeenSlot<0)return CreateStep.Wait;
            reason="武器位置发生回退，未新建。请手动放入兵装库后重试。";
        }
        else if(weapon.Slot<0||weapon.Slot>=previouslyEmpty.Length||!previouslyEmpty[weapon.Slot]||
            destination!=original||weapon.Raw!=original.Raw||SeenSlot>=0&&weapon.Slot!=SeenSlot)
            reason="入库的武器或栏位与预期不符，未新建。请核对后重试。";
        else
        {
            if(SeenSlot<0){SeenSlot=weapon.Slot;SeenAt=now;}
            return ++samples>=3 && now-SeenAt>=.8 ? CreateStep.Register:CreateStep.Wait;
        }
        return CreateStep.Stop;
    }

    // Use only the stock Chinese entry. Menu extensions may add, duplicate or reorder rows.
    public const string ActionLabel="放入兵装库";
    public static int MatchMenu(ReadOnlySpan<string> native,ReadOnlySpan<string> displayed,uint disabled,uint submenu)
    {
        if(native.Length is <1 or >32||displayed.Length<native.Length||displayed.Length>32)return -1;
        int i=native.IndexOf(ActionLabel);
        if(i<0||native.LastIndexOf(ActionLabel)!=i||displayed.IndexOf(ActionLabel)!=i||
            displayed.LastIndexOf(ActionLabel)!=i||((disabled|submenu)&(1u<<i))!=0)return -1;
        return native[..(i+1)].SequenceEqual(displayed[..(i+1)])?i:-1;
    }
}
