namespace EurekaHero;

// Eureka duty uses are consumable. The recast timer is independent of the stock.
internal readonly record struct DutySlot(uint Id,int Left,int Max,float Cooldown=0)
{
    public bool Known=>Id!=0 && Max is >0 and <255 && Left>=0 && Left<=Max;
    public bool HasUses=>Known && Left>0;
    public string Count=>Id==0?"未装备":!Known?"次数读取中":$"剩余 {Left}/{Max} 次";
    public string Log=>$"{Id}[{Left}/{Max},CD={Cooldown:F1}s]";
    public string? Problem(string name)=>Id==0?$"请将{name}放入任务指令栏。":
        !Known?$"正在读取{name}的剩余次数。":
        Left==0?$"{name}剩余 0 次，请补充任务指令。":null;
}

internal readonly record struct DutyUses(bool Loaded,DutySlot First,DutySlot Second)
{
    public int Index(Spell skill)
    {
        uint id=(uint)skill;
        if(First.Id!=id)return Second.Id==id?1:-1;
        if(Second.Id!=id)return 0;
        if(First.HasUses!=Second.HasUses)return First.HasUses?0:1;
        if(!First.Known && Second.Known)return 1;
        return Second.HasUses && Second.Cooldown<First.Cooldown?1:0;
    }
    public DutySlot Get(Spell skill)=>Index(skill) switch{0=>First,1=>Second,_=>default};
    public string? StartProblem(bool heroActive)
    {
        if(!Loaded)return "正在读取任务指令，请稍候。";
        if(!heroActive && Get(Spell.Hero).Problem("豪杰的记忆") is {} hero)return hero;
        if(Get(Spell.Edge).Problem("文理双刃剑") is {} edge)return edge;
        return null;
    }
    public string Describe(Spell skill,bool active)
    {
        string name=skill==Spell.Hero?"豪杰的记忆":"文理双刃剑";
        string state=skill==Spell.Hero?(active?"已生效　":"未生效　"):"";
        var slot=Get(skill);
        string count=Loaded?slot.Count:"读取中";
        string cd=slot.HasUses && slot.Cooldown>0 && !(skill==Spell.Hero && active)
            ?$"　冷却 {Math.Ceiling(slot.Cooldown):0} 秒":"";
        return $"{name}　{state}{count}{cd}";
    }
    public bool SameStock(DutyUses other)=>Loaded==other.Loaded &&
        First with {Cooldown=0}==other.First with {Cooldown=0} &&
        Second with {Cooldown=0}==other.Second with {Cooldown=0};
    public string Log(bool hero)=>$"豪杰记忆={hero} 任务指令载入={Loaded} 栏1={First.Log} 栏2={Second.Log}";
}
