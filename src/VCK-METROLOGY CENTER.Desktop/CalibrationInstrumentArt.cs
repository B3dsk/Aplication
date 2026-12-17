using System.Drawing.Drawing2D;
namespace CckMc.Desktop;

// Original schematic illustrations; embedded code, no external image requests.
internal static class CalibrationInstrumentArt
{
    internal static void Draw(Graphics g,Rectangle bounds,bool micrometer,string caption,Font font)
    {
        if(bounds.Width<20||bounds.Height<20)return;
        var state=g.Save();
        try{
            g.SmoothingMode=SmoothingMode.AntiAlias;
            using var back=new SolidBrush(Color.FromArgb(245,248,251));g.FillRectangle(back,bounds);
            float scale=Math.Min((bounds.Width-12)/340f,(bounds.Height-8)/100f);
            g.TranslateTransform(bounds.Left+(bounds.Width-340*scale)/2,bounds.Top+4);g.ScaleTransform(scale,scale);
            using var steel=new SolidBrush(Color.FromArgb(181,192,204));
            using var light=new SolidBrush(Color.FromArgb(226,233,239));
            using var dark=new SolidBrush(Color.FromArgb(24,56,86));
            using var edge=new Pen(Color.FromArgb(66,86,105),1.2f);
            using var ticks=new Pen(Color.FromArgb(80,96,109),0.8f);
            void Rect(Brush b,float x,float y,float w,float h){g.FillRectangle(b,x,y,w,h);g.DrawRectangle(edge,x,y,w,h);}
            void Poly(Brush b,PointF[] p){g.FillPolygon(b,p);g.DrawPolygon(edge,p);}
            if(micrometer){
                using var frame=new GraphicsPath();
                frame.AddBezier(62,24,7,18,8,90,66,79);
                frame.AddBezier(66,79,103,79,116,53,114,42);
                frame.AddLine(114,42,99,42);
                frame.AddBezier(99,42,93,64,69,67,61,63);
                frame.AddBezier(61,63,29,60,29,34,62,38);frame.CloseFigure();
                g.FillPath(dark,frame);g.DrawPath(edge,frame);
                Rect(steel,62,25,26,12);Rect(steel,103,25,37,12);
                Rect(light,135,19,49,24);Rect(steel,183,15,54,32);Rect(dark,237,20,19,22);
                for(int i=0;i<8;i++)g.DrawLine(ticks,140+i*5,19,140+i*5,25+(i%2)*4);
                for(int i=0;i<9;i++)g.DrawLine(ticks,189+i*5,17,189+i*5,45);
            }else{
                Rect(steel,55,34,242,14);
                Poly(light,[new(55,34),new(55,10),new(66,10),new(66,34),new(55,48),new(55,75),new(69,75),new(69,48)]);
                Poly(steel,[new(112,33),new(112,15),new(122,15),new(122,33),new(124,48),new(124,75),new(112,75),new(112,48)]);
                Rect(dark,110,27,73,28);Rect(light,120,33,49,15);
                using var lcd=new SolidBrush(Color.FromArgb(45,76,71));g.FillRectangle(lcd,124,36,41,9);
                for(int i=0;i<18;i++)g.DrawLine(ticks,185+i*6,34,185+i*6,39+(i%5==0?4:0));
                Rect(light,297,38,19,5);
            }
            using var label=new Font("Segoe UI",10,FontStyle.Regular,GraphicsUnit.Pixel);
            using var text=new SolidBrush(Color.FromArgb(34,58,77));
            using var format=new StringFormat{Alignment=StringAlignment.Center,Trimming=StringTrimming.EllipsisCharacter,FormatFlags=StringFormatFlags.NoWrap};
            g.DrawString(caption+" • schematický náhľad",label,text,new RectangleF(0,83,340,16),format);
        }finally{g.Restore(state);}
    }
}