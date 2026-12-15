using System.Numerics;
using Dalamud.Bindings.ImGui;

namespace EurekaHero;

public sealed unsafe partial class Plugin
{
    private static int PushSkin()
    {
        int count=0;
        void Tint(ImGuiCol slot,float v){ImGui.PushStyleColor(slot,new Vector4(v,v,v,1));count++;}
        Tint(ImGuiCol.WindowBg,.185f);Tint(ImGuiCol.TitleBg,.17f);Tint(ImGuiCol.TitleBgActive,.22f);
        Tint(ImGuiCol.FrameBg,.125f);Tint(ImGuiCol.FrameBgHovered,.255f);Tint(ImGuiCol.FrameBgActive,.11f);
        Tint(ImGuiCol.Button,.285f);Tint(ImGuiCol.ButtonHovered,.375f);Tint(ImGuiCol.ButtonActive,.12f);
        Tint(ImGuiCol.Header,.235f);Tint(ImGuiCol.HeaderHovered,.33f);Tint(ImGuiCol.HeaderActive,.14f);
        Tint(ImGuiCol.Separator,.325f);
        ImGui.PushStyleColor(ImGuiCol.Text,new Vector4(.935f,.933f,.91f,1));
        ImGui.PushStyleColor(ImGuiCol.Border,new Vector4(.54f,.49f,.39f,.85f));
        ImGui.PushStyleColor(ImGuiCol.CheckMark,Warm);
        ImGui.PushStyleColor(ImGuiCol.PlotHistogram,new Vector4(.8f,.70f,.48f,1));
        return count+4;
    }
    private static uint Gray(float x)=>ImGui.GetColorU32(new Vector4(x,x,x,1));
    // Keep the ImGui hit rectangle and normal mouse-release / keyboard activation.
    // Only the drawn surface and type move, never the hit target.
    private static bool Bevel(string id,string label,float width,bool selected=false,bool tab=false)
    {
        float em=ImGui.GetFontSize(),h=MathF.Round(em*(tab?1.62f:1.92f));
        var size=new Vector2(Math.Max(1,MathF.Floor(width)),h);
        ImGui.PushStyleColor(ImGuiCol.Button,Vector4.Zero);
        ImGui.PushStyleColor(ImGuiCol.ButtonHovered,Vector4.Zero);
        ImGui.PushStyleColor(ImGuiCol.ButtonActive,Vector4.Zero);
        bool clicked=ImGui.Button("##"+id,size);
        ImGui.PopStyleColor(3);
        if(!ImGui.IsItemVisible())return clicked;
        var draw=ImGui.GetWindowDrawList();
        bool hover=ImGui.IsItemHovered(),down=ImGui.IsItemActive()&&hover;
        var a=ImGui.GetItemRectMin();var z=a+size;
        float x=a.X,y=a.Y,r=z.X,b=z.Y,mid=MathF.Round(y+h*.51f),cut=MathF.Round(h*(tab?.29f:.21f));
        uint lit=ImGui.GetColorU32(Warm);
        float shine=hover?.095f:0;
        uint top=Gray(down?.095f:.42f+shine),middle=Gray(down?.18f:.30f+shine),
             shade=Gray(down?.235f:.205f+shine),bottom=Gray(down?.31f:.25f+shine);
        uint edge=down?Gray(.08f):selected&&!tab||hover?lit:Gray(.55f);
        draw.AddRectFilledMultiColor(new(x+cut,y+1),new(r-cut,mid),top,top,middle,middle);
        draw.AddRectFilledMultiColor(new(x+cut,mid),new(r-cut,b-1),shade,shade,bottom,bottom);
        for(int side=0;side<2;side++)
        {
            bool left=side==0;
            float u=left?x+cut:r-cut,v=left?x:r;
            draw.AddTriangleFilled(new(u,y+1),new(v,mid),new(u,mid),middle);
            draw.AddTriangleFilled(new(u,mid),new(v,mid),new(u,b-1),shade);
            draw.AddLine(new(u,y+1),new(v,mid),edge);
            draw.AddLine(new(v,mid),new(u,b-1),down?Gray(.56f):Gray(.08f));
        }
        draw.AddLine(new(x+cut,y+1),new(r-cut,y+1),edge);
        draw.AddLine(new(x+cut,b-1),new(r-cut,b-1),down?Gray(.56f):Gray(.06f),1.5f);
        if(tab&&selected)
        {
            var p=new Vector2(x+cut+.5f,b-5);
            draw.AddLine(p-new Vector2(3,3),p+new Vector2(3,3),ImGui.GetColorU32(new Vector4(.83f,.55f,.10f,1)),4);
            draw.AddLine(p-new Vector2(2,2),p+new Vector2(2,2),ImGui.GetColorU32(new Vector4(1,.91f,.46f,1)),2);
        }
        var center=a+(size-ImGui.CalcTextSize(label))*.5f;
        var pos=new Vector2(MathF.Floor(center.X),MathF.Floor(center.Y)+(down?2:0));
        draw.AddText(pos+Vector2.One,Gray(.04f),label);
        draw.AddText(pos,selected&&tab?lit:Gray(.965f),label);
        return clicked;
    }
    private static void Caption(string label)
    {
        ImGui.Spacing();
        ImGui.TextColored(Warm,label);
        ImGui.Separator();
        ImGui.Spacing();
    }
    private static void DrawReady()
    {
        const string text=StartReadiness.Prompt;
        float em=ImGui.GetFontSize(),w=ImGui.GetContentRegionAvail().X;
        var a=ImGui.GetCursorScreenPos();
        var size=new Vector2(w,MathF.Ceiling(1.64f*em));
        ImGui.Dummy(size);
        if(!ImGui.IsItemVisible())return;
        var draw=ImGui.GetWindowDrawList();
        var c=Vector2.Round(a+size*.5f);
        var b=a+size;
        uint mid=ImGui.GetColorU32(new Vector4(.19f,.34f,.20f,.80f));
        uint end=ImGui.GetColorU32(new Vector4(.19f,.34f,.20f,0));
        draw.AddRectFilledMultiColor(a,new(c.X,b.Y),end,mid,mid,end);
        draw.AddRectFilledMultiColor(new(c.X,a.Y),b,mid,end,end,mid);
        var pos=Vector2.Round(c-(ImGui.CalcTextSize(text)-new Vector2(1.45f*em,0))*.5f);
        var mark=new Vector2(pos.X-em,c.Y);
        uint gold=ImGui.GetColorU32(new Vector4(1,.86f,.49f,1));
        float stroke=Math.Max(1.5f,em*.13f);
        var bend=mark+new Vector2(-.12f,.24f)*em;
        draw.AddLine(mark+new Vector2(-.38f,-.02f)*em,bend,gold,stroke);
        draw.AddLine(bend,mark+new Vector2(.38f,-.32f)*em,gold,stroke);
        draw.AddText(pos+Vector2.One,Gray(.04f),text);
        draw.AddText(pos,ImGui.GetColorU32(new Vector4(.78f,1,.62f,1)),text);
    }
    private static void Hint(string s,Vector4 color)
    {
        ImGui.PushStyleColor(ImGuiCol.Text,color);
        ImGui.TextWrapped(s);
        ImGui.PopStyleColor();
    }
    private void DrawStatus(Vector4 tint,string phase)
    {
        int seconds=(int)Math.Clamp(Math.Ceiling(frame.StackTime),0,9999);
        string zone=frame.Zone switch{795=>"涌火之地",827=>"丰水之地",_=>"优雷卡外"};
        string worn=frame.Gear==Set.High?"高装":frame.Gear==Set.Low?"低装":"其他装备";
        ImGui.TextUnformatted($"{Name(frame.Job)}    {zone}    {worn}");
        ImGui.SameLine();ImGui.TextColored(tint,phase);
        ImGui.TextUnformatted($"体力    {frame.Hp:N0} / {frame.Max:N0}         魔力    {frame.Mp:N0}");
        ImGui.Spacing();
        string time=seconds>0?$"{seconds/60:00}:{seconds%60:00}":"--:--";
        ImGui.TextUnformatted($"豪杰    {frame.Stacks} / 16                剩余时间    {time}");
        ImGui.ProgressBar(frame.Stacks/16f,new Vector2(-1,Math.Max(5,ImGui.GetFontSize()*.4f))," ");
        if(engine.Active)ImGui.TextUnformatted($"超越之力  {(frame.Echo?"有":"无")}       无敌  {frame.Immune:F1} 秒");
    }
}
