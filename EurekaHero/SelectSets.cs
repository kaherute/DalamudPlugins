using FFXIVClientStructs.FFXIV.Client.UI.Misc;

namespace EurekaHero;

public sealed unsafe partial class Plugin
{
    private double nextScan;
    private Frame scanned;
    private string scanIssue="";
    private GearPair suggested;
    private GearPair? alternative;
    private GearReview review;
    private bool routeOnOpen=true,scrollTop;
    private void RoutePanel(Frame prev)
    {
        review=GearReview.Check(jobIndex>=0,new(high,low),issue,startPlan.Path,Automatic?null:alternative);
        bool identityChanged=frame.Job!=prev.Job||frame.Player!=prev.Player;
        if(identityChanged){browseJob=0;mapNote="";kitResult="";offer=default;nextOffer=0;}
        if(!visible || !(routeOnOpen || identityChanged && idleTab<=1))return;
        if(jobIndex>=0&&RaptureGearsetModule.Instance()==null)return;
        routeOnOpen=false;idleTab=review.Tab;scrollTop=true;
        browseJob=0;mapNote="";nextOffer=0;
    }
    private (long Key,uint Player,uint Job,uint Zone)? clickedGear;
    private bool Automatic=>jobIndex>=0 && (config.ManualMask & (1<<jobIndex))==0;
    private void SelectSets(Frame state,double t)
    {
        alt=0;
        if(jobIndex<0)
        {
            high=low=0;nextScan=0;alternative=null;
            issue=ValidateSets(state.Job);
            return;
        }
        if(scanned!=state || pending || (visible && t>=nextScan))
        {
            nextScan=t+1.25;scanned=state;
            suggested=default;alternative=null;scanIssue="";
            try
            {
                var gs=RaptureGearsetModule.Instance();
                if(gs==null){high=low=0;nextScan=0;issue=scanIssue="等待套装列表载入";return;}
                var estimate=Estimator(state.Job,state.Meal,out _);
                var entries=new List<SavedGear>();
                int unreadable=0;
                string? incomplete=null;
                for(int number=1;number<=100;number++)
                {
                    if(ReadSet(number,state.Job,true,out var reason) is not {} suit)
                    {
                        if(number<=gs->Entries.Length && gs->Entries[number-1].ClassJob==state.Job &&
                           (gs->Entries[number-1].Flags&RaptureGearsetModule.GearsetFlag.Exists)!=0)incomplete??=reason;
                        continue;
                    }
                    try{entries.Add(new(number,estimate(suit.Items),suit.Items.Stone));}
                    catch(Exception ex){unreadable++;log.Verbose($"跳过 {number} 号套装 {ex.Message}");}
                }
                var choice=LoadoutSelector.Pick(entries,state,gs->CurrentGearsetIndex+1,
                    config.High[jobIndex],config.Low[jobIndex]);
                suggested=choice;
                if(choice.High==0)scanIssue="未找到本职业可用套装。请先保存带职业水晶的日常高装。";
                else if(choice.Low==0)
                {
                    int only=entries.Max(e=>e.Hp);
                    if(only<=RoundBound.PossibleTop)
                    {
                        suggested=new(0,choice.High);
                        scanIssue=$"仅找到低体力套装（零层约 {only:N0} HP），请再保存一套日常高装。";
                    }
                    else scanIssue=$"只有一种可用体力（零层约 {only:N0} HP），缺少低装。请另存低装，或使用下方推荐武器新建。";
                }
                if(scanIssue!=""&&incomplete!=null)scanIssue+=" "+incomplete;
                if(!Automatic && choice.Low>0)
                {
                    int h=entries.First(x=>x.Number==choice.High).Hp;
                    int l=entries.First(x=>x.Number==choice.Low).Hp;
                    if(new Loadout(h,l,0,0).WithSupplies(state).Preview(state.Stacks).Error==null)
                        alternative=choice;
                }
                if(scanIssue!=""&&unreadable>0)scanIssue+=$" 有 {unreadable} 套无法估算，可手动指定。";
            }
            catch(Exception ex)
            {
                scanIssue="无法自动估算。请在「装备套装」中手动指定高装和低装。";
                log.Debug($"自动选装失败 {ex.Message}");
            }
        }
        high=Automatic?suggested.High:config.High[jobIndex];
        low=Automatic?suggested.Low:config.Low[jobIndex];
        issue=Automatic&&scanIssue!=""?scanIssue:ValidateSets(state.Job);
    }
    private void QueueRound()
    {
        clickedGear=(frame.SetKey,frame.Player,frame.Job,frame.Zone);
        clickedStacks=frame.Stacks;
        pending=true;
        nextRead=0;
    }
}
