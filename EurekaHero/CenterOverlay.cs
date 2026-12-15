using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Textures;
using Dalamud.Interface.Textures.TextureWraps;
using Dalamud.Plugin.Services;
using Lumina.Data;
using Lumina.Data.Files;

namespace EurekaHero;

public sealed unsafe partial class Plugin
{
    private readonly CenterHints hints=new();
    private readonly HintFrame[] hintRows=new HintFrame[HintFeed.Capacity];
    private readonly CancellationTokenSource hintCancel=new();
    private ITextureProvider hintTextures=null!;
    private Task<HintAtlas>? hintLoad;
    private HintAtlas? atlas;
    private IDalamudTextureWrap? hintTexture;
    private bool overlayError,hintFallback;

    private void InitHintAssets(ITextureProvider textures)
    {
        hintTextures=textures;
        var source=data;
        var token=hintCancel.Token;
        hintLoad=Task.Run(()=>HintAtlas.Build(
            path=>source.GetFile<FileResource>(path)?.Data??throw new FileNotFoundException(path),
            path=>source.GetFile<TexFile>(path)??throw new FileNotFoundException(path),token),token);
    }
    private void UploadHintAssets()
    {
        if(hintLoad is not {IsCompleted:true} task)return;
        hintLoad=null;
        try
        {
            var built=task.GetAwaiter().GetResult();
            hintTexture=hintTextures.CreateFromRaw(RawImageSpecification.Rgba32(HintAtlas.Width,built.Height),
                built.Pixels,"EurekaHero / TextGimmickHint");
            built.Pixels=[];
            atlas=built;
        }
        catch(Exception e)
        {
            hintFallback=true;
            log.Warning(e,"无法载入游戏中央提示素材，改用卫月字体");
        }
    }
    private void DisposeHintAssets()
    {
        hintCancel.Cancel();
        hintCancel.Dispose();
        hintTexture?.Dispose();
        hintTexture=null;atlas=null;hintLoad=null;
    }
    private void PreviewHint(bool series=false,bool adjust=false)
    {
        if(engine.Active||title.Active||pending||kitRequest!=null||waitingLeaveUntil>0||
            !client.IsLoggedIn||Transition)return;
        var now=clock.Elapsed.TotalSeconds;
        if(series)hints.Feed.Series(now);
        else if(adjust)hints.Feed.Adjust(now);
        else hints.Preview(now);
    }
    private void DrawHintOptions()
    {
        Caption("屏幕中央提示");
        if(pluginIcon?.GetWrapOrDefault() is {} icon)
        {
            float side=2*ImGui.GetFrameHeight()+ImGui.GetStyle().ItemSpacing.Y;
            ImGui.Image(icon.Handle,new Vector2(side));
            if(ImGui.IsItemHovered())ImGui.SetTooltip("优雷卡 · 叠豪杰　0.5.14");
            ImGui.SameLine();
        }
        ImGui.BeginGroup();
        bool changed=ImGui.Checkbox("显示中央提示",ref config.CenterHints);
        if(changed&&!config.CenterHints)hints.Clear();
        ImGui.TextDisabled("预警、急救和收尾提示，最多 5 行。");
        ImGui.EndGroup();
        float width=ImGui.GetContentRegionAvail().X*.60f;
        ImGui.SetNextItemWidth(width);
        bool moved=ImGui.SliderInt("##hintHeight",ref config.HintHeight,8,90,"高度  %d%%",ImGuiSliderFlags.AlwaysClamp);
        bool saved=ImGui.IsItemDeactivatedAfterEdit();
        ImGui.SameLine();
        if(Bevel("hintTest","预览提示",ImGui.GetContentRegionAvail().X))PreviewHint();
        ImGui.SetNextItemWidth(width);
        moved|=ImGui.SliderInt("##hintSize",ref config.HintSize,60,220,"大小  %d%%",ImGuiSliderFlags.AlwaysClamp);
        saved|=ImGui.IsItemDeactivatedAfterEdit();
        ImGui.SameLine();
        if(Bevel("hintSeries","连续预览",ImGui.GetContentRegionAvail().X))PreviewHint(series:true);
        if(moved)PreviewHint(adjust:true);
        if(changed||saved)pi.SavePluginConfig(config);
        if(overlayError)Hint("中央提示绘制失败，详情见卫月日志。",Warm);
        else if(hintFallback)Hint("游戏提示素材不可用，当前使用卫月字体。",Warm);
    }

    private void DrawCenterHint()
    {
        double now=clock.Elapsed.TotalSeconds;
        try
        {
            int count=hints.Feed.Snapshot(now,hintRows);
            if(count==0)return;
            if(!client.IsLoggedIn||Transition||title.Active||condition[Dalamud.Game.ClientState.Conditions.ConditionFlag.OccupiedInCutSceneEvent])
            {hints.Clear();return;}
            var vp=ImGui.GetMainViewport();
            var size=vp.Size;
            if(size.X<160||size.Y<90)return;
            UploadHintAssets();
            float scale=Math.Clamp(size.Y/1600f,.88f,1.45f)*Math.Clamp(config.HintSize,60,220)/100f;
            scale=Math.Min(scale,Math.Min((size.X-20)/512f,size.Y/190f));
            float y=Math.Clamp(size.Y*Math.Clamp(config.HintHeight,8,90)*.01f,
                (hintRows[0].Offset*38+17)*scale,size.Y-17*scale);
            var dl=ImGui.GetForegroundDrawList(vp);
            var icon=pluginIcon?.GetWrapOrDefault();
            for(int i=0;i<count;i++)
            {
                var row=hintRows[i];
                if(!config.CenterHints&&!row.Line.Preview)continue;
                var c=Vector2.Round(vp.Pos+new Vector2(size.X*.5f,y-row.Offset*38*scale));
                DrawHintRow(dl,c,row,now,scale,size.X,icon);
            }
            overlayError=false;
        }
        catch(Exception e)
        {
            hints.Clear();
            if(!overlayError)log.Warning(e,"中央提示绘制失败");
            overlayError=true;
        }
    }

    // TextGimmickHint Info (label 102), independent of the game's single addon slot.
    private void DrawHintRow(ImDrawListPtr dl,Vector2 c,HintFrame row,double now,float s,float screen,IDalamudTextureWrap? icon)
    {
        float t=(float)(now-row.Line.Since),tail=(float)row.Left(now);
        if(t<0||tail<=0)return;
        float enter=Math.Clamp(t*30/7,0,1),leave=Math.Clamp(1-tail/.30f,0,1);
        float opacity=enter*(1-leave);
        float fade=Math.Clamp(tail*6,0,1);
        string text=row.Line.Text;
        float natural=MeasureHint(text,s,out var total);
        var layout=HintLayout.Fit(s,natural,icon!=null,screen);
        float full=Math.Min(1280*s,screen),width=layout.Width;
        float pulse=MathF.Pow(Math.Clamp(1-t*30/19,0,1),2)*fade;
        if(pulse>0)Strip(dl,c,full,s,0x004986,.92f*pulse);
        Strip(dl,c,width,s,0x004986,fade);
        Strip(dl,c,width-128*s,s,0xFFFFFF,fade,true);
        float shrink=Math.Clamp((t*30-7)/4,0,1);
        float line=float.Lerp(.95f*full,width,1-(1-shrink)*(1-shrink));
        float progress=Math.Clamp((row.Progress-.18f)/.82f,0,1);
        line*=1-progress;
        if(line>=1)
        {
            var middle=c+new Vector2(0,12*s);
            var delta=new Vector2(line/2,Math.Max(.5f,s));
            dl.AddRectFilled(middle-delta,middle+delta,Ink(0x40C0FF,fade*.93f));
        }
        float horizontal=-512*s*MathF.Pow(1-enter,3)+1792*s*leave*leave;
        var center=c+new Vector2(horizontal,-2*s);
        DrawHintText(dl,text,center,s,opacity,icon,layout,total);
    }

    private void Strip(ImDrawListPtr dl,Vector2 c,float width,float s,uint color,float opacity,bool inner=false)
    {
        if(atlas==null||hintTexture==null)
        {
            if(inner)color=0x004984;
            float half=width/2,b=16*s;
            uint ink=Ink(color,opacity*(inner?.46f:.57f)),clear=Ink(color,0);
            dl.AddRectFilledMultiColor(c-new Vector2(half,b),c+new Vector2(0,b),clear,ink,ink,clear);
            dl.AddRectFilledMultiColor(c-new Vector2(0,b),c+new Vector2(half,b),ink,clear,clear,ink);
            return;
        }
        float cap=40*s,left=c.X-width*.5f,top=c.Y-16*s;
        ReadOnlySpan<float> dx=[0,cap,width-cap,width];
        ReadOnlySpan<float> u=[.5f,80,136,215.5f];
        float start=inner?HintAtlas.InnerX:0;
        for(int i=0;i<3;i++)
            dl.AddImage(hintTexture.Handle,new(left+dx[i],top),new(left+dx[i+1],top+32*s),
                new((start+u[i])/HintAtlas.Width,.5f/atlas.Height),
                new((start+u[i+1])/HintAtlas.Width,63.5f/atlas.Height),Ink(color,opacity));
    }
    private float MeasureHint(string text,float s,out int total)
    {
        bool large=s>1.05f;
        var map=large?atlas?.Large:atlas?.Normal;
        float step=large?s*.5f:s;
        total=0;
        if(map!=null&&hintTexture!=null)
        {
            foreach(char ch in text)
            {
                if(!map.TryGetValue(ch,out var glyph)){total=0;break;}
                total+=glyph.Advance;
            }
        }
        return total>0?total*step:ImGui.CalcTextSize(text).X*18*s/ImGui.GetFontSize();
    }
    private void DrawHintText(ImDrawListPtr dl,string text,Vector2 center,float s,float opacity,
        IDalamudTextureWrap? icon,HintLayout layout,int total)
    {
        uint tint=Ink(0xffffff,opacity);
        if(icon!=null)
        {
            var p=Vector2.Round(new Vector2(center.X+layout.IconLeft,center.Y+s-layout.IconSize*.5f));
            dl.AddImage(icon.Handle,p,p+new Vector2(layout.IconSize),Vector2.Zero,Vector2.One,tint);
        }
        center.X+=layout.TextOffset;
        if(total==0||atlas==null||hintTexture==null)
        {FallbackText(dl,text,center,s*layout.Factor,opacity);return;}
        bool large=s>1.05f;
        var map=large?atlas.Large:atlas.Normal;
        float step=(large?s*.5f:s)*layout.Factor;
        float x=center.X-total*step/2;
        foreach(char ch in text)
        {
            var g=map[ch];
            var p=Vector2.Round(new Vector2(x+(g.Advance-g.W)*step*.5f,center.Y+g.Top*step));
            dl.AddImage(hintTexture.Handle,p,p+new Vector2(g.W*step,g.H*step),
                new(g.X/(float)HintAtlas.Width,g.Y/(float)atlas.Height),
                new((g.X+g.W)/(float)HintAtlas.Width,(g.Y+g.H)/(float)atlas.Height),tint);
            x+=g.Advance*step;
        }
    }
    private static void FallbackText(ImDrawListPtr dl,string text,Vector2 center,float s,float opacity)
    {
        float px=18*s;
        var face=ImGui.GetFont();
        var pos=Vector2.Round(center-ImGui.CalcTextSize(text)*(.5f*px/ImGui.GetFontSize()));
        ReadOnlySpan<Vector2> offsets=[new(1,0),new(-1,0),new(0,1),new(0,-1)];
        foreach(var d in offsets)dl.AddText(face,px,pos+d*s,Ink(0x0099ff,opacity*.83f),text);
        dl.AddText(face,px,pos,Ink(0xffffff,opacity),text);
    }
    private static uint Ink(uint rgb,float a)=>
        (rgb>>16)|((rgb&0xff)<<16)|(rgb&0xff00)|((uint)MathF.Round(255*Math.Clamp(a,0,1))<<24);
}
