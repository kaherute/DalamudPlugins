using System.Numerics;

namespace EurekaHero;

internal readonly record struct SavedGear(int Number,int Hp,uint Stone);
internal readonly record struct GearPair(int High,int Low);

internal static class LoadoutSelector
{
    public static bool Recommended(int h,int l)=>h>=RoundBound.RecommendedHigh &&
        l is >=RoundBound.RecommendedLow and <=RoundBound.RecommendedTop;

    // Only compare saved sets of the current job. Never change the player's saved sets.
    public static GearPair Pick(IEnumerable<SavedGear> sets,Frame f,int worn,int preferredHigh,int preferredLow)
    {
        var valid=sets.Where(x=>x is {Number:>=1 and <=100,Hp:>0,Stone:>0}).ToArray();
        var h=valid.OrderByDescending(x=>x.Hp).ThenByDescending(x=>x.Number==worn)
            .ThenByDescending(x=>x.Number==preferredHigh).ThenBy(x=>x.Number).FirstOrDefault();
        if(h==default)return default;
        // Keep the nearest failing candidate visible for the normal, detailed start check.
        // An invalid set is never reclassified as usable by the selector.
        var candidates=valid.Where(x=>x.Stone==h.Stone && x.Hp<h.Hp && x.Number!=h.Number)
            .GroupBy(x=>x.Hp).Select(g=>g.OrderByDescending(x=>x.Number==preferredLow)
                .ThenBy(x=>x.Number).First());
        var l=candidates.Select(x=>(Gear:x,Path:new Loadout(h.Hp,x.Hp,0,0).WithSupplies(f).Preview(f.Stacks)))
            .OrderBy(x=>x.Path.Error!=null?4:x.Path.NeedsRoll?3:x.Path.Limit==0?2:Recommended(h.Hp,x.Gear.Hp)?0:1)
            .ThenBy(x=>x.Path.Limit>0?x.Path.Limit:int.MaxValue)
            .ThenByDescending(x=>x.Path.Error==null && x.Gear.Number==preferredLow)
            .ThenBy(x=>Math.Abs(x.Gear.Hp-3200)).ThenBy(x=>x.Gear.Number).FirstOrDefault();
        return new(h.Number,l.Gear.Number);
    }
}

internal readonly record struct Merchant(string Name,string Place,uint Territory,uint Map,Vector3 Position);
internal readonly record struct Purchase(uint Id,string Name,int Cost,Merchant Vendor,bool Wolf=false);
internal readonly record struct Kit(uint Job,int Vitality,Purchase Weapon)
{
    public uint Stone=>Job switch{19=>4542,21=>4544,32=>8839,37=>25216,_=>0};
    public Equipment Low(uint raw)=>default(Equipment) with { Main=raw, Stone=Stone };
    public int SoloHp(int tribeVitality)=>Sync70.Hp(Job,321+tribeVitality+Vitality,0);
}

internal static class GearGuide
{
    private static readonly Merchant Arms=new("捷勒斯·加格诺特","乌尔达哈来生回廊  X14.0  Y11.1",131,14,new(135.057f,3.983f,-9.598f));
    private static readonly Merchant Marks=new("狼印战绩交易员","狼狱停船场  X4.5  Y6.0",250,51,new(-4.896f,2.057f,-5.539f));
    public static readonly Kit[] Kits=[
        new(19,6,new(1643,"秘银宽刃剑",4159,Arms)),
        new(21,2,new(1754,"黑铁战斧",744,Arms)),
        new(32,7,new(10401,"白钢双手剑",5813,Arms)),
        new(37,0,new(27345,"赤鬼火绳金棒",3000,Marks,true))
    ];
}
