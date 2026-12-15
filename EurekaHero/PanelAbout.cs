using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Textures;

namespace EurekaHero;

public sealed unsafe partial class Plugin
{
    private int aboutChapter;
    private bool aboutTop=true;
    private static readonly string AboutVersion=typeof(Plugin).Assembly.GetName().Version?.ToString(3)??"";

    private void DrawAbout()
    {
        ImGui.Spacing();
        if(pluginIcon?.GetWrapOrDefault() is {} icon)
        {
            float side=2*ImGui.GetTextLineHeight()+ImGui.GetStyle().ItemSpacing.Y;
            ImGui.Image(icon.Handle,new Vector2(side));
            ImGui.SameLine();
        }
        ImGui.BeginGroup();
        ImGui.TextColored(Warm,"优雷卡 · 叠豪杰");
        ImGui.SameLine();
        ImGui.TextDisabled(AboutVersion);
        ImGui.TextUnformatted("kaherute");
        ImGui.EndGroup();
        ImGui.Spacing();
        ImGui.Separator();

        var chapters=AboutGuide.Chapters;
        float width=MathF.Floor(Cell(chapters.Length));
        float height=ImGui.GetFrameHeight();
        ImGui.PushStyleVar(ImGuiStyleVar.SelectableTextAlign,new Vector2(.5f,.5f));
        try
        {
            for(int i=0;i<chapters.Length;i++)
            {
                if(i>0)ImGui.SameLine();
                bool active=aboutChapter==i;
                if(active)ImGui.PushStyleColor(ImGuiCol.Text,Warm);
                bool clicked=ImGui.Selectable(chapters[i].Title,active,ImGuiSelectableFlags.None,new(width,height));
                if(active)ImGui.PopStyleColor();
                if(clicked){aboutChapter=i;aboutTop=true;}
                if(active)
                {
                    var a=ImGui.GetItemRectMin();
                    var b=ImGui.GetItemRectMax();
                    ImGui.GetWindowDrawList().AddLine(new(a.X+2,b.Y-1),new(b.X-2,b.Y-1),ImGui.GetColorU32(Warm),1.5f);
                }
            }
        }
        finally{ImGui.PopStyleVar();}
        ImGui.Spacing();

        // Long explanations scroll independently so the main tabs and chapter links stay visible.
        bool shown=ImGui.BeginChild("##aboutText",Vector2.Zero);
        try
        {
            if(!shown)return;
            if(aboutTop){ImGui.SetScrollY(0);aboutTop=false;}
            foreach(var part in chapters[aboutChapter].Parts)
            {
                ImGui.Spacing();
                if(part.Heading.Length>0)ImGui.TextColored(Warm,part.Heading);
                WrappedBody(part.Body);
                ImGui.Spacing();
            }
            if(aboutChapter==0 && ImGui.CollapsingHeader(AboutGuide.AsideTitle))
            {
                ImGui.Spacing();
                WrappedBody(AboutGuide.AsideText);
            }
        }
        finally{ImGui.EndChild();}

        static void WrappedBody(string text)
        {
            ImGui.PushTextWrapPos(0);
            try{ImGui.TextUnformatted(text);}
            finally{ImGui.PopTextWrapPos();}
        }
    }
}
