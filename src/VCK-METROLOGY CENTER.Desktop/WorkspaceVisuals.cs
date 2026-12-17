using System.Drawing.Drawing2D;

namespace CckMc.Desktop;
internal sealed partial class MainWindow
{
    static Color NavigationBase=>DesktopThemes.IsClassic?Color.FromArgb(16,29,49):DesktopThemes.Current.Side;
    static Color NavigationHover=>DesktopThemes.IsClassic?Color.FromArgb(34,53,79):DesktopThemes.Current.Selection;
    static Color NavigationCaption=>DesktopThemes.IsClassic?Color.FromArgb(160,182,211):DesktopThemes.Current.Muted;

    static void BrandBand(TableLayoutPanel band,Label main,Label detail)
    {
        band.BackColor=Color.White;
        main.ForeColor=Navy;
        detail.ForeColor=Muted;
        main.BackColor=detail.BackColor=Color.Transparent;
        band.SizeChanged+=(_,_)=>band.Invalidate();
        band.Paint+=(_,e)=>{
            var p=DesktopThemes.Current;
            var g=e.Graphics;
            using var rule=new Pen(p.Border);
            g.DrawLine(rule,0,band.Height-1,band.Width,band.Height-1);
            // Engraved scale in the gutter, independent of title length.
            int unit=Math.Max(1,band.Padding.Left/10);
            using var mark=new Pen(p.Heading,Math.Max(1,unit/2));
            for(int i=-4;i<=4;i++){
                int y=band.Height/2+i*unit;
                g.DrawLine(mark,3*unit,y,(i%4==0?8:6)*unit,y);
            }
        };
    }

    // Only mutually exclusive deadline states are shown on this scale.
    static Panel DeadlineScale(int valid,int late,int unknown,int retired)
    {
        int[] counts=[valid,late,unknown,retired];
        int total=counts.Sum();
        var scale=new Panel{Height=12,Margin=new Padding(0,0,10,16),TabStop=false};
        scale.AccessibleName=UiLanguage.T("Stav termínu");
        scale.SizeChanged+=(_,_)=>scale.Invalidate();
        scale.Paint+=(_,e)=>{
            var palette=DesktopThemes.Current;
            Color[] colors=[palette.Good,palette.Danger,palette.Muted,palette.Border];
            int x=0,sum=0;
            for(int i=0;i<counts.Length&&total>0;i++){
                sum+=counts[i];
                int end=(int)Math.Round((double)scale.Width*sum/total);
                if(end<=x)continue;
                using var brush=new SolidBrush(colors[i]);
                e.Graphics.FillRectangle(brush,x,0,end-x,scale.Height);
                x=end;
            }
        };
        return scale;
    }
}
