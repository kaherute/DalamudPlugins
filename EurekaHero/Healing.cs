namespace EurekaHero;

internal sealed partial class Engine
{
    public bool ExtraHealing=>initial.ExtraHealing;
    public bool WaitRecovery=>initial.WaitRecovery;
    internal static string? RequiredSupply(Frame f)=>f.RegenStock==0?"缺少必备品，请在背包准备优雷卡恢复药 ×1":null;
    internal static bool IsExtra(Spell s)=>s is Spell.Potion or Spell.Aurora or Spell.Equilibrium;
    private static Spell? JobHeal(uint job)=>job switch{37=>Spell.Aurora,21=>Spell.Equilibrium,_=>null};
    private string regenDelay="";
    private bool usedHoT,spent,usedJobHeal,endingEarly;
    private int regenBefore,potionBefore,planHit,healHit;
    private double tryRegen,tryHeal;
    internal const int Margin=75;
    public int ExpectedHp {get;private set;}
    public int Deficit {get;private set;}
    private void ResetHealing(Frame f)
    {
        waiting=null;endingEarly=spent=usedJobHeal=false;usedHoT=f.Hot;
        regenBefore=potionBefore=-1;regenDelay="";
        tryRegen=tryHeal=planHit=healHit=ExpectedHp=Deficit=0;
    }
    private void ConfirmItems(Frame f)
    {
        if(regenBefore>=0 && f.RegenStock>=0 && f.RegenStock<regenBefore)
        {
            usedHoT=true;regenBefore=-1;
            port.Note("优雷卡恢复药已扣库存，仍以实际持续恢复状态为准");
        }
        if(potionBefore>=0 && f.PotionStock>=0 && f.PotionStock<potionBefore)
        {
            spent=true;potionBefore=-1;
            port.Note("逸级恢复药 HQ 已扣库存，本轮不再请求");
        }
        if(f.Hot)usedHoT=true;
        if(f.Aurora)usedJobHeal=true;
    }
    private void Regen(Frame f)
    {
        if(usedHoT || now<tryRegen || now-Beats.Last<=.10)return;
        tryRegen=now+.90;
        var a=port.Inspect(Spell.Regen);
        if(!a.Ready)
        {
            if(regenBefore>=0 && a.Seconds>0)usedHoT=true;
            regenDelay=a.Problem??(a.Seconds>0?$"检查时还在冷却 {a.Seconds:F1} 秒":$"状态码 {a.Status}");
            port.Note($"第 {Beats.Done} 跳后优雷卡恢复药未就绪，{regenDelay}");
            return;
        }
        regenDelay="";
        regenBefore=f.RegenStock;
        if(port.Cast(Spell.Regen)){usedHoT=true;Say("已请求优雷卡恢复药");}
    }

    // Forecast only a single natural recovery before the planned low swap. The damage
    // check and equipment decision never use this HP, even after a successful request.
    internal static int Forecast(int hp,int cap,double now,double beat,double swap)
    {
        if(beat<0||beat>now)return hp;
        double due=beat+3*(Math.Floor((now-beat)/3)+1);
        return due<=swap ? Math.Min(cap,hp+cap/10) : hp;
    }
    private void ObserveNatural(Frame f)
    {
        if(!recovery.Locked || f.Gear!=Set.High || previous.Gear!=Set.High ||
           f.Max!=previous.Max || f.Hp>=f.Max || f.Time-previous.Time>.25 ||
           Math.Abs(f.Hp-previous.Hp-f.Max/10)>2 || f.Aurora)return;
        double error=Math.Abs(Math.IEEERemainder(now-recovery.Last,3));
        if(error>.30)
        {
            Forget();recovery.Reset();
            port.Note("高装回血节拍偏移，停止沿用上轮时间");
            return;
        }
        recovery.Restore(now);
        if(saved is {} s)saved=s with{Beat=now};
    }
    private void PlanHeal(Frame f,int limit)
    {
        if(Left>2.45 || Left<1.36 || healHit==Hit || now<tryHeal)return;
        if(!recovery.Locked && Left>1.85)return;
        double anchor=recovery.Locked?recovery.Last:-1;
        ExpectedHp=Forecast(f.Hp,f.Max,now,anchor,Beats.Due-1.16);
        Deficit=Math.Max(0,ProjectedLow-ExpectedHp);
        if(planHit!=Hit)
        {
            planHit=Hit;
            port.Note($"第 {Hit} 跳切装预测 高装现血={f.Hp} 自然恢复预计={ExpectedHp-f.Hp} 低装上限={ProjectedLow} 缺口={Deficit}"+(!ExtraHealing?"，额外治疗已关闭":Deficit==0?"，省下瞬回和职业治疗":""));
        }
        if(Deficit==0 || !ExtraHealing){healHit=Hit;return;}
        bool urgent=ExpectedHp<=limit+Margin;
        Spell? jobSkill=JobHeal(f.Job);
        if(!usedJobHeal && jobSkill is {} skill && (skill!=Spell.Aurora || !urgent || spent)
            && port.Inspect(skill).Ready)
        {
            usedJobHeal=true;
            if(port.Cast(skill))
            {
                healHit=Hit;
                Say($"预计低装差 {Deficit}，已请求{SkillName(skill)}，等实际回血");
                return;
            }
            port.Note($"{SkillName(skill)}未发出，继续按实血判断");
        }
        // Save the one instant item for a tight margin or a late deficit. An early
        // small shortfall is cleared by the next cap change and would waste the item.
        if(spent||!urgent && Hit<14){healHit=Hit;return;}
        if(f.PotionStock==0)
        {
            port.Note($"第 {Hit} 跳缺口 {Deficit}，未携带逸级恢复药 HQ，按实血判断");
            healHit=Hit;return;
        }
        var item=port.Inspect(Spell.Potion);
        if(!item.Ready)
        {
            if(potionBefore>=0 && item.Seconds>0)spent=true;
            if(tryHeal<=Beats.Last)
                port.Note($"第 {Hit} 跳缺口 {Deficit}，逸级恢复药 HQ 未就绪，冷却 {item.Seconds:F1} 秒，状态码 {item.Status}，按实血判断");
            tryHeal=now+.35;
            return;
        }
        potionBefore=f.PotionStock;
        tryHeal=now+1.2;
        healHit=Hit;
        if(port.Cast(Spell.Potion)){spent=true;Say($"预计低装差 {Deficit}，已请求逸级恢复药 HQ");}
        else port.Note($"预计低装差 {Deficit}，逸级恢复药 HQ 等库存、冷却或实血确认");
    }
}
