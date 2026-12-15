using System.Numerics;
using Dalamud.Bindings.ImGui;

namespace EurekaHero;

public sealed unsafe partial class Plugin
{
    private int idleTab;
    private uint browseJob;
    private string mapNote="";
    private const int AboutTab=4;
    private static readonly string[] tabs=["叠层","装备套装","设置","运行记录","关于"];
    private static float Cell(int count)=>(ImGui.GetContentRegionAvail().X-(count-1)*ImGui.GetStyle().ItemSpacing.X)/count;
    private void DrawIdle()
    {
        if(scrollTop){ImGui.SetScrollY(0);scrollTop=false;}
        ImGui.BeginDisabled(kitRequest!=null);
        // Reserve the same bevel padding for short and long labels on narrow windows.
        Span<float> widths=stackalloc float[tabs.Length];
        float spare=Cell(tabs.Length)*tabs.Length;
        for(int i=0;i<tabs.Length;i++)
        {
            widths[i]=ImGui.CalcTextSize(tabs[i]).X;
            spare-=widths[i];
        }
        for(int i=0;i<tabs.Length;i++)
        {
            if(i>0)ImGui.SameLine();
            if(Bevel("tab"+i,tabs[i],widths[i]+spare/tabs.Length,idleTab==i,true))
            {
                if(i!=0)hints.Feed.HideReady();
                idleTab=i;mapNote="";browseJob=0;nextOffer=nextRead=0;scrollTop=true;
            }
        }
        ImGui.EndDisabled();
        ImGui.Spacing();
        switch(idleTab)
        {
            case 1:DrawGear();break;
            case 2:DrawOptions();break;
            case 3:DrawHistory();break;
            case AboutTab:DrawAbout();break;
            default:DrawHome();break;
        }
    }
    private void SaveChoice()
    {
        pi.SavePluginConfig(config);
        nextRead=nextScan=0;isReady=false;
    }
    private static readonly Vector4 Qualified=new(.58f,.86f,.43f,1);
    private void DrawReview()
    {
        if(review.Available is {} pair)
        {
            Hint($"当前有合格套装　高装 {pair.High}　低装 {pair.Low}",Qualified);
            if(review.Selected)return;
            Hint("当前指定套装不可用。"+review.Problem,Warm);
            ImGui.BeginDisabled(pending||kitRequest!=null);
            if(Bevel("adopt","使用这组合格套装",ImGui.GetContentRegionAvail().X))
            {
                config.High[jobIndex]=pair.High;config.Low[jobIndex]=pair.Low;
                routeOnOpen=true;engine.Forget();SaveChoice();
            }
            ImGui.EndDisabled();
        }
        else if(jobIndex<0)Hint(review.Problem,Warm);
        else Hint("尚无合格套装。"+review.Problem,Warm);
    }
    private void DrawHome()
    {
        bool ready=!pending&&review.Selected&&startReadiness.ShowReady(frame.Stacks);
        DrawStatus(ready?Qualified:Warm,pending?"核对中":ready?"就绪":"待机");
        ImGui.Spacing();
        DrawReview();
        if(!isReady)return;
        if(!review.Selected)
        {
            if(Bevel("gearGuide","查看装备和推荐低装",ImGui.GetContentRegionAvail().X))
            {idleTab=1;nextRead=nextOffer=0;browseJob=0;scrollTop=true;}
            if(jobIndex<0)return;
        }
        if(review.Selected)
        {
            ImGui.TextUnformatted($"{(Automatic?"自动选择":"手动指定")}    {(startPlan.Measured?"按实测":"按同步预估")}    超越之力  {(frame.Echo?"有":"无")}");
            if(startPlan.Path.Error==null)
            {
                if(frame.Stacks<16)ImGui.TextDisabled(startPlan.Progress);
                Hint(startPlan.Path.Summary(frame.Stacks),startPlan.Path.NeedsRoll?Warm:Good);
            }
        }
        Caption("准备情况");
        DrawDuty();
        ImGui.TextWrapped($"优雷卡恢复药  ×{normalCount}       逸级恢复药 HQ  ×{instantCount}");
        ImGui.Spacing();
        ImGui.BeginDisabled(pending);
        bool changed=ImGui.Checkbox("瞬回药和职业治疗",ref config.ExtraHealing);
        ImGui.SameLine();
        changed|=ImGui.Checkbox("等待恢复冷却",ref config.WaitRecovery);
        if(changed)SaveChoice();
        ImGui.Spacing();ImGui.Separator();ImGui.Spacing();
        string check=changed?"正在更新设置":startReadiness.Detail??"";
        if(ready&&!changed)DrawReady();
        else if(check!=""&&review.Selected)Hint(check,Warm);
        ImGui.Spacing();
        ImGui.BeginDisabled(changed||!startReadiness.CanQueue);
        if(Bevel("run",startPlan.Label,ImGui.GetContentRegionAvail().X,true))QueueRound();
        ImGui.EndDisabled();
        ImGui.EndDisabled();
        ImGui.Spacing();
        ImGui.TextWrapped(frame.Stacks==16?"先取消超越之力。确认续层后立即尝试取消双刃剑。":"每次只跑一轮。先取消超越之力，满层即尝试取消双刃剑。");
        ImGui.TextWrapped(frame.Job==32?"急救取消失败时会尝试开无敌并退本，仍可能掉经验。":"急救取消失败时，仅确认无敌覆盖才留本，仍可能掉经验。");
        if(note!="空闲" && note!=check && !note.EndsWith(EchoGuide.Prompt,StringComparison.Ordinal))Hint(note,Warm);
        if(frame.Stacks==16)DrawTitle();
    }
    private void DrawOptions()
    {
        DrawHintOptions();
        Caption("恢复");
        ImGui.BeginDisabled(pending);
        bool changed=ImGui.Checkbox("使用瞬回药和职业治疗",ref config.ExtraHealing);
        ImGui.TextWrapped("只在预计回到低装时不满血才使用。战士可用泰然自若，绝枪可用极光。优雷卡恢复药始终必备。");
        changed|=ImGui.Checkbox("等待恢复冷却",ref config.WaitRecovery);
        ImGui.TextWrapped(config.WaitRecovery
            ?config.ExtraHealing?"起手前额外等优雷卡恢复药、有库存的瞬回药、对应职业治疗。":"起手前额外等优雷卡恢复药。"
            :"自动起手仍等双刃剑。第 4 跳后尝试用优雷卡恢复药，第 6 跳仍无药效会停止追层。");
        if(changed)SaveChoice();
        ImGui.EndDisabled();
        DrawTitle();
    }
    private void DrawGear()
    {
        DrawReview();
        if(!isReady)return;
        if(jobIndex>=0)
        {
            Caption($"{Name(frame.Job)}    装备套装");
            bool auto=Automatic;
            ImGui.BeginDisabled(pending||kitRequest!=null);
            bool changed=ImGui.Checkbox("自动选择一套高装和一套低装",ref auto);
            if(changed)
            {
                if(auto)config.ManualMask&=~(1<<jobIndex);
                else
                {
                    config.ManualMask|=1<<jobIndex;
                    if(high>0)config.High[jobIndex]=high;
                    if(low>0)config.Low[jobIndex]=low;
                }
            }
            if(!auto)
            {
                ImGui.SetNextItemWidth(7*ImGui.GetFontSize());
                changed|=ImGui.InputInt("高装",ref config.High[jobIndex]);
                ImGui.SameLine();ImGui.SetNextItemWidth(7*ImGui.GetFontSize());
                changed|=ImGui.InputInt("低装",ref config.Low[jobIndex]);
                config.High[jobIndex]=Math.Clamp(config.High[jobIndex],0,100);
                config.Low[jobIndex]=Math.Clamp(config.Low[jobIndex],0,100);
            }
            else ImGui.TextUnformatted($"高装    {(high>0?high.ToString():"未找到")}               低装    {(low>0?low.ToString():"未找到")}");
            ImGui.EndDisabled();
            if(changed){engine.Forget();SaveChoice();return;}
            if(issue=="")
            {
                ImGui.TextWrapped(previewInfo);
                ImGui.TextDisabled($"同步 70 / 300    小队加成约 {partyBonus}%    无超越之力");
                var path=startPlan.Path;
                if(path.Error==null)
                {
                    if(LoadoutSelector.Recommended(preview.High,preview.A))Hint("零层预估符合两轮推荐区间。",Good);
                    Hint((startPlan.Measured?"按实测  ":"按预估  ")+path.Summary(frame.Stacks),path.NeedsRoll?Warm:Good);
                }
            }
        }
        DrawShopping();
        if(ImGui.CollapsingHeader("如何保存套装和判断体力"))
        {
            ImGui.TextWrapped("在角色的装备套装列表中，保存一套日常高装用于回血，再保存一套低装承受自伤。两套均要带职业水晶。点击「一键新建推荐套装」只会使用空位，保留已有套装。");
            ImGui.TextWrapped("推荐同步后高装达到 17,758 HP，零层低装 3,000～3,420 HP。超出区间时按当前装备逐层计算。");
            ImGui.TextWrapped(RoundBound.Assumptions);
        }
    }
    private void DrawShopping()
    {
        uint target=GearReview.GuideJob(frame.Job,browseJob);
        Caption(target==0?"推荐低装 · 请选择职业":target==frame.Job?$"推荐低装 · {Name(target)}（当前职业）":$"推荐低装 · {Name(target)}（仅查看）");
        float w=Cell(4);
        ImGui.BeginDisabled(kitRequest!=null);
        foreach(var k in GearGuide.Kits)
        {
            if(k.Job!=19)ImGui.SameLine();
            if(Bevel("job"+k.Job,Name(k.Job),w,k.Job==target,true))
            {target=browseJob=k.Job;mapNote="";}
        }
        ImGui.EndDisabled();
        if(target==0)return;
        var kit=GearGuide.Kits.First(x=>x.Job==target);
        int hp=kit.SoloHp(player.Tribe.Value.VIT);
        ImGui.Spacing();
        ImGui.TextWrapped($"仅装备武器和职业水晶，单人无食物时零层约 {hp:N0} HP。");
        var p=kit.Weapon;
        ImGui.Spacing();
        ImGui.TextUnformatted(p.Wolf?$"{p.Name}    {p.Cost:N0} 狼印战绩":$"{p.Name} NQ    {p.Cost:N0} 金币");
        if(target==frame.Job)DrawKitButton();
        var v=p.Vendor;
        float em=ImGui.GetFontSize(),room=ImGui.GetContentRegionAvail().X;
        float width=em*7.6f;
        ImGui.BeginGroup();
        ImGui.TextColored(Warm,v.Name);
        ImGui.TextDisabled(v.Place);
        ImGui.EndGroup();
        bool inline=ImGui.GetItemRectSize().X+width+ImGui.GetStyle().ItemSpacing.X<=room;
        if(inline)ImGui.SameLine(ImGui.GetCursorPosX()+room-width);
        if(Bevel("map"+v.Territory+"-"+p.Id,"在地图上显示",inline?width:room))
        {
            try
            {
                mapNote=gui.OpenMapWithMapLink(v.Territory,v.Map,v.Position)
                    ?$"已标记 {v.Name}":$"地图暂时无法打开。{v.Place}";
            }
            catch(Exception e){log.Debug($"地图定位失败 {e.Message}");mapNote="打开地图失败。"+v.Place;}
        }
        if(target==19)ImGui.TextWrapped("低装可留空盾牌栏。");
        if(target==37)
        {
            ImGui.TextDisabled("在「幻妖装备」中兑换。");
            ImGui.TextWrapped("单人可用耐力食物抬高低装 HP。小队加成已达 5% 时，推荐低装无需再吃耐力食物。");
        }
        if(mapNote!="")Hint(mapNote,Warm);
    }
    private void DrawKitButton()
    {
        var w=offer.Weapon;
        if(w.Found)Hint($"已持有推荐武器{(w.Hq?" HQ":"")}　{w.Where}",Qualified);
        if(kitRequest!=null){Hint(kitResult,Warm);return;}
        if(kitResult!="")Hint(kitResult,Warm);
        if(offer.Block is {} blocked)
            Hint(blocked,offer.Existing>0?Good:Warm);
        if(!w.Found||offer.Existing>0)return;
        if(offer.Ready)
        {
              string move=w.InBag?"先通过物品菜单放入兵装库，再":"";
            ImGui.TextWrapped($"{move}新建 {offer.EmptySet+1} 号套装，只保存武器和职业水晶，不换装。");
        }
        ImGui.BeginDisabled(!offer.Ready||pending||afterLogoutUntil>0);
        if(Bevel("createKit","一键新建推荐套装",ImGui.GetContentRegionAvail().X,true))QueueKit();
        ImGui.EndDisabled();
        ImGui.Spacing();
    }
}
