using System.Numerics;
using Dalamud.Bindings.ImGui;

namespace EurekaHero;

public sealed unsafe partial class Plugin
{
    private static readonly Vector4 Good=new(.77f,.86f,.72f,1), Warm=new(.9f,.80f,.61f,1), Danger=new(1,.58f,.52f,1);
    private static string Skill(uint i)=>i switch{14480=>"豪杰的记忆",13006=>"文理双刃剑",0=>"无",_=>"#"+i};
    private static string Label(Stage s)=>s switch {
        Stage.Off=>"待机", Stage.High=>"检查高装", Stage.Low=>"检查低装", Stage.Return=>"回高装",
        Stage.Ready=>"回血校时", Stage.Cast=>"等双刃剑", Stage.Run=>"监护",
        Stage.Echo=>"取消超越之力", Stage.Guard=>"确认无敌", Stage.Cancel=>"取消自伤", Stage.Exit=>"紧急撤离", _=>"收尾"
    };
    private void Draw()
    {
        if(disposed)return;
        DrawCenterHint();
        if(!visible)return;
        float em=ImGui.GetFontSize();
        ImGui.SetNextWindowSizeConstraints(new Vector2(26*em,19*em),new Vector2(60*em,80*em));
        ImGui.SetNextWindowSize(new Vector2(28*em,29*em),ImGuiCond.FirstUseEver);
        var skin=PushSkin();
        bool drawing=ImGui.Begin("优雷卡 · 叠豪杰###EurekaHeroCN",ref visible);
        try
        {
            if(!drawing)return;
            if(!isReady){ImGui.TextWrapped("等待读取角色");return;}
            bool armed=engine.Active;
            bool alert=engine.Phase is Stage.Cancel or Stage.Guard or Stage.Exit;
            if(armed || title.Active || waitingLeaveUntil>0)
                DrawStatus(alert?Danger:Warm,armed&&engine.Waiting?"等待就绪":Label(engine.Phase));
            if(title.Active)
            {
                ImGui.TextColored(Warm,title.Result);
                ImGui.TextWrapped("快速返回请求发出后无法撤回，服务器可能暂时仍显示在线。");
                if(ImGui.Button("停止插件观察"))EndTitle("已停止观察，已发出的快速返回请求无法撤回");
            }
            else if(!armed && waitingLeaveUntil>0)ImGui.TextColored(Warm,"等待确认退本结果");
            else if(armed)
            {
                if(engine.Phase is Stage.Run or Stage.Cancel or Stage.Guard or Stage.Exit)
                {
                    ImGui.Separator();
                    bool locked=engine.Beats.Locked;
                    string when=engine.Hit==0?"等状态结束":locked?$"第 {engine.Hit} 跳 · 约 {engine.Left:F2} 秒":"正在校时";
                    ImGui.TextUnformatted($"{(engine.Renew?"续层":"第 "+engine.Round+" 轮")}    {when}    余 {Math.Max(0,frame.Remaining):F1} 秒");
                    ImGui.ProgressBar(locked?(float)Math.Clamp(1-engine.Left/3,0,1):0,new Vector2(-1,9)," ");
                    int margin=frame.Hp-engine.Upper;
                    ImGui.TextColored(margin<=0?Danger:margin<300?Warm:Good,
                        $"预计自伤 {engine.Lower:N0}～{engine.Upper:N0}   最低余血 {margin:+#,0;-#,0;0}");
                    if(!alert)ImGui.TextWrapped(engine.NextWindow);
                    ImGui.TextUnformatted($"持续恢复 {(frame.Hot?"有":"无")}   参数 {frame.Param}   小队加成估计 {partyBonus}%");
                }
                else
                {
                    if(engine.RouteText!="")ImGui.TextWrapped(engine.RouteText);
                    if(engine.Phase!=Stage.Finish)DrawDuty();
                }
                ImGui.Separator();
                ImGui.PushStyleColor(ImGuiCol.Text,alert?Danger:Warm);
                ImGui.TextUnformatted($"优雷卡恢复药必用  ·  额外治疗{(engine.ExtraHealing?"开":"关")}  ·  {(engine.WaitRecovery?"等待恢复冷却":"不等恢复冷却")}");
                ImGui.TextWrapped(engine.Message);ImGui.PopStyleColor();
                ImGui.TextWrapped(frame.Job==32?"致死且取消失败时，暗骑开无敌并退本。关闭面板仍继续。":"致死且取消失败时，确认无敌覆盖才留本。关闭面板仍继续。");
                if(!alert&&ImGui.Button(engine.Phase==Stage.Run?"点掉双刃剑，保留急救":"停止准备，回高装"))engine.Stop();
                if(!alert)ImGui.SameLine();
                if(ImGui.Button("彻底停止 /hjm off")){hints.Clear();pending=false;engine.Off("已停用，注意残余自伤");}
            }
            else DrawIdle();
            if(armed && ImGui.CollapsingHeader("运行记录"))DrawHistory();
        }
        finally{ImGui.End();ImGui.PopStyleColor(skin);if(!visible){CancelKit();}}
    }
    private void DrawTitle()
    {
        ImGui.Separator();
        if(!pending&&afterLogoutUntil<=0&&!TitleBusy&&EchoGuide.Needed(frame))
            Hint("重登可取回超越之力，请使用下方按钮。",Good);
        ImGui.TextColored(Warm,"仅登出角色，保留客户端。点击后无法撤回。");
        ImGui.BeginDisabled(!TitleRequest.Eligible(frame)||pending||afterLogoutUntil>0||TitleBusy);
        if(Bevel("logout","快速返回标题画面",ImGui.GetContentRegionAvail().X))BeginTitle();
        ImGui.EndDisabled();
    }
    private void DrawHistory()
    {
        ImGui.Separator();
        if(journal.Error!="")ImGui.TextColored(Danger,"写入失败 "+journal.Error);
        if(ImGui.Button("打开日志目录"))OpenLogs();
        ImGui.TextWrapped(journal.LastName);
        if(history.Count==0)ImGui.TextDisabled("本次登录尚无记录");
        foreach(var m in history.Reverse())ImGui.TextWrapped(m);
    }
}
