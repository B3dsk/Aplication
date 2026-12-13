using System.Drawing.Drawing2D;

namespace CckMc.Desktop;
internal sealed partial class MainWindow
{
    static Color NavigationBase=>DesktopThemes.IsClassic?StartupBrand.Ink:DesktopThemes.Current.Side;
    static Color NavigationHover=>DesktopThemes.IsClassic?Color.FromArgb(29,57,102):DesktopThemes.Current.Selection;
    static Color NavigationCaption=>DesktopThemes.IsClassic?Color.FromArgb(153,201,245):DesktopThemes.Current.Muted;

    static void BrandBand(TableLayoutPanel band,Label main,Label detail)
    {
        main.BackColor=detail.BackColor=Color.Transparent;
        band.SizeChanged+=(_,_)=>band.Invalidate(true);
        band.Paint+=(_,e)=>{
            int w=band.ClientSize.Width,h=band.ClientSize.Height;
            if(w<2||h<2)return;
            var g=e.Graphics;
            var state=g.Save();
            var accent=DesktopThemes.IsClassic?StartupBrand.Blue:DesktopThemes.Current.Accent;
            using var brush=new LinearGradientBrush(band.ClientRectangle,StartupBrand.Ink,accent,0f);
            g.FillRectangle(brush,band.ClientRectangle);
            g.SmoothingMode=SmoothingMode.AntiAlias;
            int edge=Math.Max(main.Right,detail.Right);
            if(w-edge>h*1.6){
                g.TranslateTransform(w-h*.74f,h*.77f);
                g.ScaleTransform(h/100f,h/100f);
                using var tick=new Pen(Color.FromArgb(145,198,231,255),1.6f);
                for(int i=0;i<60;i++){
                    g.DrawLine(tick,51,0,i%5==0?66:58,0);
                    g.RotateTransform(6);
                }
                using var pointer=new Pen(Color.FromArgb(89,233,222),3);
                g.DrawLine(pointer,0,0,-34,-27);
                g.FillEllipse(Brushes.White,-4,-4,8,8);
            }
            g.Restore(state);
        };
        main.SizeChanged+=(_,_)=>band.Invalidate(true);
        detail.SizeChanged+=(_,_)=>band.Invalidate(true);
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
