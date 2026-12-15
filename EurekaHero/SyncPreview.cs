using Lumina.Excel.Sheets;

namespace EurekaHero;

public sealed unsafe partial class Plugin
{
    private double nextPartyCheck;
    private int partyBonus;
    private (long Gear,uint Job,uint Tribe,int Party,int Meal) previewKey;
    private Loadout preview;
    private string previewInfo="";
    private StartPlan startPlan;
    private void UpdateBonus()
    {
        // This is a hint for the preview only. Combat decisions use measured caps.
        try
        {
            int mask=0;
            for(int i=0;i<party.Length && i<8;i++)
            {
                var m=party[i];if(m==null||m.ClassJob.RowId==0)continue;
                var j=m.ClassJob.Value;
                int role=j.Role==2?3:j.PartyBonus;
                if(role is >=1 and <=5)mask|=1<<role;
            }
            partyBonus=party.Length<2?0:System.Numerics.BitOperations.PopCount((uint)mask);
        }
        catch{ /* party data can be rebuilding during zoning */ }
    }
    private void UpdateEstimate(long key,uint job,int meal)
    {
        try
        {
            var stamp=(key,job,player.Tribe.RowId,partyBonus,meal);
            if(previewKey==stamp)return;
            previewKey=stamp;
            var hp=Estimator(job,meal,out string food);
            preview=new(hp(highSet.Items),hp(lowSet.Items),0,0);
            previewInfo=$"零层预估   高 {preview.High:N0}   低 {preview.A:N0}"+food;
        }
        catch(Exception ex)
        {
            preview=default;previewInfo="同步预估不可用，请核对职业、食物和套装后重新打开面板";
            log.Debug($"同步预览失败 {ex.Message}");
        }
    }
    private Func<Equipment,int> Estimator(uint job,int meal,out string food)
    {
            int bonus=0,cap=0;
            bool relative=true;
            if(meal!=0)
            {
                if(meal<0)throw new InvalidOperationException("进食状态缺少参数");
                bool hq=meal>=10000;
                var row=data.GetExcelSheet<ItemFood>().GetRow((uint)(meal%10000));
                foreach(var effect in row.Params)
                {
                    if(effect.BaseParam.RowId!=3)continue;
                    relative=effect.IsRelative;
                    bonus=hq?effect.ValueHQ:effect.Value;
                    cap=hq?effect.MaxHQ:effect.Max;
                    break;
                }
            }
            var items=data.GetExcelSheet<Item>();
            int Hp(Equipment s)
            {
                int vit=321+player.Tribe.Value.VIT;
                ReadOnlySpan<uint> ids=[s.Main,s.Off,s.Head,s.Body,s.Hands,s.Legs,s.Feet,s.Ear,s.Neck,s.Wrist,s.Ring1,s.Ring2];
                foreach(var raw in ids)
                {
                    if(raw==0)continue;
                    var item=items.GetRow(raw%1000000);
                    int value=0;
                    for(int k=0;k<item.BaseParam.Count;k++)
                        if(item.BaseParam[k].RowId==3)value+=item.BaseParamValue[k];
                    if(raw>=1000000 && item.CanBeHq)
                        for(int k=0;k<item.BaseParamSpecial.Count;k++)
                            if(item.BaseParamSpecial[k].RowId==3)value+=item.BaseParamValueSpecial[k];
                    vit+=Sync70.Vitality(item.EquipSlotCategory.RowId,item.LevelItem.RowId,value);
                }
                return Sync70.Hp(job,vit,partyBonus,bonus,cap,relative);
            }
            food=bonus==0?"":relative?$"   含食物 +{bonus}%":$"   含食物 +{bonus}";
            return Hp;
    }
}
