namespace EurekaHero;

// Inventory uses a separate quality flag. Compare actual item IDs (including HQ),
// not glamour or dyes. The defunct waist slot is ignored, rings are interchangeable.
internal readonly record struct Equipment(uint Main,uint Off,uint Head,uint Body,uint Hands,
    uint Legs,uint Feet,uint Ear,uint Neck,uint Wrist,uint Ring1,uint Ring2,uint Stone)
{
    internal static Equipment Read(ReadOnlySpan<uint> id)=>new(id[0],id[1],id[2],id[3],id[4],
        id[6],id[7],id[8],id[9],id[10],Math.Min(id[11],id[12]),Math.Max(id[11],id[12]),id[13]);
    internal string? Problem=> Main==0?"缺少主手":Stone==0?"缺少职业水晶":null;
    internal static uint Raw(uint id,bool hq)=>id==0?0:id%1_000_000+(hq||id>=1_000_000?1_000_000u:0);
    internal static string? Compare(Equipment a,Equipment b)=>
        a.Stone!=b.Stone?"职业水晶不同":a==b?"实际装备相同，请换一套":null;
}

// CN ilvl 300 tank VIT caps, taken from ItemLevel[300] and BaseParam[3].
internal static class Sync70
{
    public static int Vitality(uint slot,uint level,int vit)=>level<=300?vit:Math.Min(vit,slot switch
    {
        1=>79,2=>32,3 or 5 or 8=>67,4 or 7=>107,9 or 10 or 11 or 12=>53,13=>111,
        _=>throw new ArgumentOutOfRangeException(nameof(slot))
    });
    public static int Hp(uint job,int vit,int party,int food=0,int cap=0,bool relative=true)
    {
        int buffed=vit*(100+party)/100;
        buffed+=relative?Math.Min(cap,buffed*food/100):food;
        return (job==21?2465:2380)+(buffed-292)*94/5;
    }
}
