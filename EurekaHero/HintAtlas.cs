using Dalamud.Interface.GameFonts;
using Lumina.Data.Files;

namespace EurekaHero;

// Only the glyphs used by the overlay. All pixels come from the local client at runtime.
internal sealed class HintAtlas
{
    private static readonly string Alphabet=new((
        "豪杰已达到层！（预览）准备停止，请查看运行记录。双刃剑仍在生效注意体力本轮检当前装的持续时间刷新未确认剩余第结束正尝试紧急退无敌果下一跳可能致死取消继监护追开始叠 0123456789,.-+%:/" +
        StartReadiness.Prompt+"预警HP≤上限文理低高预计余量提前回消失完成快速返回标题画面重登取超越之力点「」" +
        "请求被拒绝等待满血和技能就绪AB实际发出立即覆盖不足及后秒s触而不僵观察行尸走肉暗骑使也撤离" +
        "节拍确定战斗忙碌或增益变化装备与登记符小队加食物发生重新实测持续预计ms还没有安全优雷卡恢复药冷却状态码操作异常").Distinct().ToArray());
    internal const int Width=1024,InnerX=220;
    private const int Cell=60,Columns=Width/Cell;
    internal readonly record struct Glyph(int X,int Y,int W,int H,int Advance,int Top);
    internal readonly Dictionary<char,Glyph> Normal=new(),Large=new();
    internal readonly int Height=72+Cell*((Alphabet.Length*2+Columns-1)/Columns);
    internal byte[] Pixels;
    private int next;
    private HintAtlas()=>Pixels=new byte[Width*Height*4];

    public static HintAtlas Build(Func<string,byte[]> file,Func<string,TexFile> image,CancellationToken cancel)
    {
        var a=new HintAtlas();
        a.Bands(image("ui/uld/screeninfo_hr1.tex"));
        foreach(int factor in new[]{1,2})
        {
            cancel.ThrowIfCancellationRequested();
            var f=new FdtReader(file($"common/font/chnaxis_{180*factor}.fdt"));
            var map=factor==1?a.Normal:a.Large;
            var letters=Alphabet.Select(c=>(c,i:f.FindGlyphIndex(c))).Where(p=>p.i>=0);
            foreach(var page in letters.GroupBy(p=>f.Glyphs[p.i].TextureFileIndex))
            {
                cancel.ThrowIfCancellationRequested();
                var tex=image($"common/font/font_chn_{page.Key+1}.tex");
                var src=tex.ImageData;
                foreach(var (c,i) in page)
                {
                    var g=f.Glyphs[i];
                    int pad=2*factor,w=g.BoundingWidth+2*pad,h=g.BoundingHeight+2*pad;
                    if(w>Cell-2 || h>Cell-2)continue;
                    int x=1+a.next%Columns*Cell,y=73+a.next/Columns*Cell;
                    a.next++;
                    map[c]=new(x,y,w,h,g.AdvanceWidth,g.CurrentOffsetY-pad-f.FontHeader.LineHeight/2);
                    int first=(g.TextureOffsetY*tex.Header.Width+g.TextureOffsetX)*4+g.TextureChannelByteIndex;
                    a.Letter(src,first,4*tex.Header.Width,x,y,w,h,pad);
                }
            }
            if(map.Count<30)throw new InvalidDataException("国服提示字形不完整");
        }
        return a;
    }
    private void Letter(byte[] src,int first,int stride,int x,int y,int w,int h,int pad)
    {
        // Composite white lettering with the blue UIColor 37 edge once, off the draw thread.
        for(int j=0;j<h;j++)
        for(int i=0;i<w;i++)
        {
            float face=0,edge=0;
            for(int b=Math.Max(pad,j-pad);b<=Math.Min(h-1-pad,j+pad);b++)
            for(int a=Math.Max(pad,i-pad);a<=Math.Min(w-1-pad,i+pad);a++)
            {
                float v=src[first+(b-pad)*stride+(a-pad)*4]/255f;
                if(a==i && b==j)face=v;
                float distance=MathF.Sqrt((i-a)*(i-a)+(j-b)*(j-b));
                edge=Math.Max(edge,v*Math.Clamp(.55f+pad*.54f-distance,0,1));
            }
            float alpha=face+(1-face)*edge*.9f;
            float f=alpha>0?face/alpha:0;
            int o=((y+j)*Width+x+i)*4;
            Pixels[o]=(byte)(255*f);
            Pixels[o+1]=(byte)(153+102*f);
            Pixels[o+2]=255;
            Pixels[o+3]=(byte)MathF.Round(255*alpha);
        }
    }
    private void Bands(TexFile tex)
    {
        // TextGimmickHint parts 4 and 3. Keep the two 16px borders of part 3.
        int stride=tex.Header.Width;
        if(stride<432 || tex.Header.Height<392)throw new InvalidDataException("ScreenInfo 纹理尺寸不符");
        var src=tex.ImageData;
        for(int y=0;y<64;y++)
        for(int x=0;x<216;x++)
        {
            int d=(y*Width+x)*4,s=((328+y)*stride+216+x)*4;
            Pixels[d]=Pixels[d+1]=Pixels[d+2]=255;
            Pixels[d+3]=src[s+3];
            d+=InnerX*4;
            s=((256+y+(y<32?0:8))*stride+216+x)*4;
            Pixels[d]=src[s+2];
            Pixels[d+1]=src[s+1];
            Pixels[d+2]=src[s];
            Pixels[d+3]=src[s+3];
        }
    }
}
