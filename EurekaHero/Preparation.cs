namespace EurekaHero;

internal readonly record struct Availability(double Seconds=0, uint Status=0, string? Problem=null)
{
    public bool Ready=>Problem==null && Seconds<=0 && Status==0;
}

// A queueable cooldown is different from a failed preflight. Neither is a green light.
internal readonly record struct StartReadiness(bool CanQueue,string? Detail=null)
{
    public const string Prompt="准备就绪，可以开始叠层";
    public bool ShowReady(int stacks)=>CanQueue&&Detail==null&&stacks is >=0 and <16;

    public static StartReadiness Evaluate(Frame f,DutyUses duty,string? blocker,Func<Spell,Availability> inspect)
    {
        if(!string.IsNullOrEmpty(blocker))return new(false,blocker);
        if(Engine.RequiredSupply(f) is {} missing)return new(false,missing);
        if(duty.StartProblem(f.Hero) is {} problem)return new(false,problem);
        foreach(var skill in Engine.PreparationSkills)
        {
            if(!Engine.NeedsPreparation(skill,f,f))continue;
            var stock=skill is Spell.Edge or Spell.Hero?duty.Get(skill):default;
            var action=stock.Cooldown>0?new Availability(stock.Cooldown):inspect(skill);
            if(action.Ready||Engine.SkipOptional(skill,action))continue;
            if(action.Problem!=null)return new(false,action.Problem);
            string label=Engine.SkillName(skill);
            return new(true,action.Seconds>0
                ?$"{label}冷却中，点击开始可自动等待。"
                :$"{label}暂未就绪，点击开始后会重新检查。");
        }
        return new(true);
    }
}

internal sealed partial class Engine
{
    private sealed record Calibration(uint Player,uint Zone,uint Job,long Key,int Worn,
        int High,int Low,int Alt,int Stacks,double Beat,int Party,int Meal);
    private int measuredMeal;
    private Calibration? saved;
    private int worn;
    private bool reused;
    private double nextCheck,blockedSince,remainingUntil,nextWaitLog,failedSince,lastRealCooldown;
    private Spell? waiting;
    public bool HasCalibration=>saved!=null;
    public bool Waiting=>waiting!=null;
    public bool Reused=>reused;
    public bool Matches(Frame f)=>initial.Player==f.Player && initial.Job==f.Job &&
        initial.Zone==f.Zone && initial.SetKey==f.SetKey && f.PartyBonus==measuredParty && f.Meal==measuredMeal;
    public void Forget()=>saved=null;
    public void CheckIdentity(Frame f)
    {
        if(saved is {} s && (f.Player!=s.Player||f.Zone!=s.Zone||f.Job!=s.Job||f.SetKey!=s.Key||
            s.Party!=f.PartyBonus||s.Meal!=f.Meal||f.HasAlt!=(s.Alt>0)||f.Time-s.Beat>900||f.Time<s.Beat||f.Hp<=0||f.Edge || f.Stacks==0)) Forget();
    }
    private void ResetPreparation(Frame f)
    {
        CheckIdentity(f);
        if(TestOnly)Forget();
        waiting=null;nextCheck=remainingUntil=nextWaitLog=lastRealCooldown=0;
        failedSince=blockedSince=-1;reused=false;
        measuredParty=f.PartyBonus;measuredMeal=f.Meal;measured=default;AltMax=ProjectedLow=0;
        Route=default;NextWindow="";probe=Set.Low;
    }
    private void StartGear(Frame f)
    {
        bool lowFirst=(f.Gear==Set.Low || f.HasAlt&&f.Gear==Set.Alt) && saved==null;
        if(lowFirst)probe=f.Gear;
        PhaseTo(lowFirst?Stage.Low:Stage.High,
            lowFirst?"已穿低装，直接读取血量":saved!=null?"核对高装和上轮自然回血节拍":"校准登记装备，危险时允许退本",true);
    }
    private bool TryReuse(Frame f)
    {
        CheckIdentity(f);
        if(saved is not {} s)return false;
        int target=new Loadout(s.High,s.Low,s.Alt,s.Stacks).HighAt(f.Stacks);
        if(s.Worn!=f.WornKey||Math.Abs(f.Max-target)>2)
        {
            port.Note($"上轮记录失效，高装预计 {target} 实测 {f.Max}，重新实测两档");
            Forget();return false;
        }
        reused=true;
        measured=new(s.High,s.Low,s.Alt,s.Stacks);
        LoMax=measured.Cap(Set.Low,f.Stacks);
        AltMax=measured.Cap(Set.Alt,f.Stacks);
        recovery.Restore(s.Beat);
        port.Note($"复用自然回血节拍，间隔 {now-s.Beat:F2}s，跳过低装试切");
        return true;
    }
    private void Ready(Frame f)
    {
        worn=f.WornKey;
        if(!reused)measured=new(HiMax,LoMax,AltMax,baseStacks);
        ProjectedLow=LoMax;
        string caps=$"高 {HiMax} / {(reused?"预计 ":"")}{(AltMax>0?"低装 A":"低装")} {LoMax}"+(AltMax>0?$" / B {AltMax}":"");
        measured=measured.WithSupplies(f);
        verified=(f,measured);
        Route=measured.Preview(baseStacks);
        port.Note($"装备方案 {caps} 起始层={baseStacks} 队伍估计={measuredParty}% 食物={f.Meal} {RouteText}");
        if(Route.Error is {} error){Forget();Off(error+"，未发动双刃剑");return;}
        if(!Renew&&requestedRound==0)requestedRound=Plan(f,measured).Next;
        PhaseTo(Stage.Ready,$"{caps}，等待满血和技能就绪",true);
    }
    private void TrackRecovery(Frame f)
    {
        // An immediate second click can arrive with HoTs from round one. Do not
        // sample mixed healing, and do not throw away an independent clean anchor.
        if(f.Hot||f.Aurora||previous.Hot||previous.Aurora)return;
        bool locked=recovery.Locked;
        double last=recovery.Last;
        recovery.Observe(previous,f);
        if(locked&&!recovery.Locked)
        {
            Forget();
            port.Note("自然回血节拍发生变化，重新观察");
        }
        if(!recovery.Locked||last==recovery.Last)return;
        if(!locked)Say("已确认自然回血节拍，等高装满血");
        saved=saved is {} s?s with{Beat=recovery.Last}:
            new(f.Player,f.Zone,f.Job,f.SetKey,worn,measured.High,measured.A,measured.B,measured.Source,recovery.Last,measuredParty,measuredMeal);
    }
    internal static string SkillName(Spell s)=>s switch {
        Spell.Edge=>"文理双刃剑",Spell.Hero=>"豪杰的记忆",Spell.Regen=>"优雷卡恢复药",
        Spell.Potion=>"逸级恢复药 HQ",Spell.Equilibrium=>"泰然自若",Spell.Aurora=>"极光",_=>s.ToString()
    };
    internal static ReadOnlySpan<Spell> PreparationSkills=>
        [Spell.Hero,Spell.Edge,Spell.Regen,Spell.Potion,Spell.Equilibrium,Spell.Aurora];
    internal static bool NeedsPreparation(Spell skill,Frame f,Frame options)=>skill switch
    {
        Spell.Hero=>!f.Hero,
        Spell.Edge=>true,
        Spell.Regen=>options.WaitRecovery,
        _=>options.WaitRecovery&&options.ExtraHealing&&
            (skill==Spell.Potion?f.PotionStock!=0:JobHeal(f.Job)==skill)
    };
    internal static bool SkipOptional(Spell skill,Availability ready)=>
        IsExtra(skill)&&ready.Seconds<=0&&ready.Status!=582;
    private string WaitText(Spell skill)=>remainingUntil>now?
        $"{SkillName(skill)} 冷却 {remainingUntil-now:F1} 秒，就绪后自动继续":
        $"等待{SkillName(skill)}就绪，已等 {now-blockedSince:F0} 秒";
    private bool CanPrepare(Frame f)
    {
        if(RequiredSupply(f) is {} missing){Off(missing+"，未发动双刃剑");return false;}
        if(now<nextCheck && waiting is {} pending)
        {Message=WaitText(pending);return false;}
        if(f.Hero && f.Hp<f.Max && now<nextCheck)return true;
        nextCheck=now+.20;
        // Hero is attempted as soon as it becomes available. Its slot can disappear on use.
        foreach(Spell skill in PreparationSkills)
        {
            if(!NeedsPreparation(skill,f,initial)||skill==Spell.Edge&&ManualEdge)continue;
            var ready=port.Inspect(skill);
            // A missing or unusable optional action is not a CD. A usable charge is sufficient.
            if(SkipOptional(skill,ready))continue;
            if(ready.Problem!=null){Off(ready.Problem);return false;}
            if(ready.Ready)
            {
                if(skill==Spell.Hero)break;
                continue;
            }
            if(waiting!=skill)
            {
                waiting=skill;blockedSince=nextWaitLog=now;
                failedSince=-1;
            }
            // A positive recast is authoritative. 582 alone is ambiguous and has a bounded fallback.
            if(ready.Seconds<=0 && now-Math.Max(blockedSince,lastRealCooldown)>(ready.Status==582?96:8))
            {Off($"{SkillName(skill)}未就绪，状态码 {ready.Status}，请检查次数和任务指令");return false;}
            if(ready.Seconds>0)lastRealCooldown=now;
            remainingUntil=now+ready.Seconds;
            nextCheck=now+(ready.Seconds>1?.20:.05);
            Message=WaitText(skill);
            if(now>=nextWaitLog){port.Note($"{Message}，状态码 {ready.Status}");nextWaitLog=now+10;}
            return false;
        }
        if(waiting is {} finished)
        {
            Say($"{SkillName(finished)}{(IsExtra(finished)?"结束等待":"已就绪")}，继续准备");
            waiting=null;
        }
        return true;
    }
    private void Prepare(Frame f)
    {
        if(Phase==Stage.Ready)
        {
            TrackRecovery(f);
            if(f.Hp<f.Max && now-mark>48){Off("高装回血超时，请检查体力");return;}
            if(request)
            {
                if(!f.Hero)
                {
                    if(now-acceptedAt>4)Off("已发出豪杰的记忆，4 秒内未确认状态");
                    return;
                }
                request=false;failedSince=-1;
            }
        }
        else
        {
            if(!f.Hero){Off("缺少豪杰的记忆，未继续发动");return;}
            if(request)
            {
                if(now-acceptedAt>4)Off("已发出双刃剑，4 秒内未确认状态");
                return;
            }
            if(f.Hp!=f.Max){PhaseTo(Stage.Ready,"等待高装重新回满");return;}
        }
        if(!CanPrepare(f))return;
        if(!f.Hero)
        {
            if(Send(Spell.Hero,1))Say("已请求豪杰的记忆，等状态生效");
            else CheckRefusal(Spell.Hero);
            return;
        }
        if(Phase==Stage.Ready)
        {
            if(f.Hp!=f.Max){TryEarlyShield(f);return;}
            PhaseTo(Stage.Cast,recovery.Locked?"高装满血，按回血节拍发动双刃剑":"高装满血，按实际自伤校时");
        }
        if(!halt && recovery.InWindow(now) && now>=nextAction)
        {
            if(Send(Spell.Edge,.55))Say("已请求文理双刃剑，等状态生效");
            else CheckRefusal(Spell.Edge);
        }
    }
    private void CheckRefusal(Spell spell)
    {
        if(failedSince<0)failedSince=now;
        if(now-failedSince>12)Off($"{SkillName(spell)}就绪后仍无法发动，请核对任务指令和次数");
    }
}
