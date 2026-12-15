namespace EurekaHero;

// The bound applies only to uninterrupted rounds. Check each damage branch;
// maximum damage drains HP fastest but a slightly smaller hit can also miss
// the threshold. Using just one constant damage sequence misses that case.
internal static class RoundBound
{
    public const int RegenFloor=1170;
    public const int RecommendedHigh=17758,RecommendedLow=3000,RecommendedTop=3420;
    public const int ReliableTop=(684*16*10+9)/25,PossibleTop=(756*16*10+9)/25;
    public const string Assumptions="按每跳伤害 342～378 × 跳数计算。假设满血起手、换装及时、每跳间有一次高装自然回血，第 5 跳起优雷卡恢复药每跳至少回复 1,170，均在下次检查前到账。未计瞬回药、职业治疗和护盾。延迟、漏回、增益变化或提前停止时可能要多补。";

    // At a fixed stack count, more HP cannot make a switch less safe. Track
    // the least HP reaching each count. If a branch can stop early, include
    // that count AND still allow a better-healed branch to continue.
    private static int MinimumEnd(Loadout gear,int start,int goal)
    {
        Span<int> before=stackalloc int[17],after=stackalloc int[17];
        before.Fill(int.MaxValue);
        before[start]=gear.HighAt(start);
        int least=goal;
        for(int n=1;n<=16;n++)
        {
            after.Fill(int.MaxValue);
            int upper=Engine.UpperFor(n,true);
            bool continuing=false;
            for(int k=start;k<goal;k++)
            {
                if(before[k]==int.MaxValue)continue;
                var w=gear.Pick(n,k);
                int high=gear.HighAt(k);
                if(!w.Valid && n>=5 && gear.Next(n,k)==0)
                {least=Math.Min(least,k);continue;}
                int cap=w.Valid?w.Cap:high;
                int hp=Math.Min(before[k],cap);
                int need=upper+(w.Valid?Engine.Margin:0)+1;
                if(hp<need)
                {
                    least=Math.Min(least,k);
                    if(cap<need)continue;
                    hp=need;
                }
                // Use the smaller pre-gain high cap for natural regeneration.
                int heal=high/10+(n>=5?RegenFloor:0);
                if(2*upper>=cap && k+1<goal)
                {
                    int recovered=Math.Min(gear.HighAt(k+1),hp-upper+heal);
                    after[k+1]=Math.Min(after[k+1],recovered);
                    continuing=true;
                }
                if(2*342*n<cap || n<=4)
                {
                    // Retain the no-gain path on the opener even if shielded.
                    int miss=Math.Min(upper,(cap-1)/2);
                    after[k]=Math.Min(after[k],Math.Min(high,hp-miss+heal));
                    continuing=true;
                }
            }
            if(!continuing || least==start)return least;
            var temp=before;before=after;after=temp;
        }
        for(int k=start;k<least;k++)if(before[k]!=int.MaxValue)return k;
        return least;
    }

    // Counts strictly increase between successful rounds. A new round starts
    // at full high HP. Include every later starting count, even when gaining
    // more stacks changes which gear gets picked on the next round.
    public static int Remaining(Loadout gear,int start)
    {
        if(start is <0 or >16)return 0;
        int goal=start==16?17:16;
        Span<int> longest=stackalloc int[18];
        longest[goal]=0;
        for(int k=goal-1;k>=start;k--)
        {
            int least=MinimumEnd(gear,k,goal);
            if(least==k)return 0;
            longest[k]=Math.Max(longest[k+1],1+longest[least]);
        }
        return longest[start];
    }
}
