using System.Data;
namespace CckMc.Desktop;
internal sealed partial class MainWindow
{
    static readonly Color Workspace=Color.FromArgb(244,247,250);
    static readonly Color LineColor=Color.FromArgb(218,228,235);
    static void StyleAction(Button b)
    {
        bool primary=b.Text=="Načítať testovací Excel"||b.Text.StartsWith("+")||b.Text.StartsWith("Vydať meradlo")||b.Text.StartsWith("Uložiť");
        b.Cursor=Cursors.Hand;
        b.FlatStyle=FlatStyle.Flat;b.FlatAppearance.BorderSize=1;b.FlatAppearance.BorderColor=primary?Navy:LineColor;
        b.BackColor=primary?Navy:Color.White;b.ForeColor=primary?Color.White:Ink;
        b.UseVisualStyleBackColor=false;
        b.FlatAppearance.MouseOverBackColor=primary?Color.FromArgb(43,83,111):Color.FromArgb(234,241,247);
        b.TextAlign=ContentAlignment.MiddleCenter;
    }
    void StyleGrid(DataGridView view,Font body)
    {
        view.EnableHeadersVisualStyles=false;view.BackgroundColor=Color.White;
        view.BorderStyle=BorderStyle.None;view.GridColor=LineColor;
        view.CellBorderStyle=DataGridViewCellBorderStyle.SingleHorizontal;
        view.ColumnHeadersBorderStyle=DataGridViewHeaderBorderStyle.None;
        view.ColumnHeadersDefaultCellStyle.BackColor=Navy;view.ColumnHeadersDefaultCellStyle.ForeColor=Color.White;
        view.ColumnHeadersDefaultCellStyle.Padding=new Padding(12,10,12,10);
        view.ColumnHeadersDefaultCellStyle.SelectionBackColor=Navy;
        view.ColumnHeadersDefaultCellStyle.SelectionForeColor=Color.White;
        view.ColumnHeadersDefaultCellStyle.WrapMode=DataGridViewTriState.True;
        view.DefaultCellStyle.Font=body;view.ColumnHeadersDefaultCellStyle.Font=MakeFont(BodyPoints(uiZoom),FontStyle.Bold);view.RowHeadersDefaultCellStyle.Font=body;
        view.DefaultCellStyle.ForeColor=Ink;view.DefaultCellStyle.BackColor=Color.White;
        view.DefaultCellStyle.SelectionBackColor=Color.FromArgb(215,232,244);view.DefaultCellStyle.SelectionForeColor=Ink;
        view.DefaultCellStyle.Padding=new Padding(12,7,12,7);
        view.AlternatingRowsDefaultCellStyle.BackColor=Color.FromArgb(247,249,251);
        view.RowHeadersVisible=false;view.SelectionMode=DataGridViewSelectionMode.FullRowSelect;
        view.CellFormatting-=RegisterCell;
        view.CellFormatting+=RegisterCell;
        DesktopThemes.Grid(view);
    }
    TableLayoutPanel WorkspaceCard()
    {
        var card=new TableLayoutPanel{ColumnCount=1,AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,BackColor=Color.White,Padding=new Padding(20,16,20,16),Margin=new Padding(0,0,0,16),BorderStyle=BorderStyle.None};
        card.SizeChanged+=(_,_)=>card.Invalidate();
        card.Paint+=(_,e)=>{
            int w=card.ClientSize.Width,h=card.ClientSize.Height;
            if(w<24||h<24)return;
            e.Graphics.SmoothingMode=System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            int radius=Math.Min(card.LogicalToDeviceUnits(10),Math.Min(w,h)/2);
            using var outline=new Pen(DesktopThemes.Current.Border);
            e.Graphics.DrawRoundedRectangle(outline,new Rectangle(0,0,w-1,h-1),new Size(radius,radius));
        };
        card.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));return card;
    }
    TableLayoutPanel SettingsTile(string name,string hint,params (string Label,string Page)[] entries)
    {
        var card=WorkspaceCard();Put(card,Heading(name));Put(card,Note(hint));
        var row=new FlowLayoutPanel{AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,WrapContents=true,Margin=Padding.Empty};
        foreach(var entry in entries)row.Controls.Add(ActionButton(entry.Label,()=>{Navigate(entry.Page);return Task.CompletedTask;}));
        Put(card,row);return card;
    }
    TableLayoutPanel MetricGrid()
    {
        var grid=new TableLayoutPanel{ColumnCount=2,RowCount=0,AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,Margin=new Padding(0,0,0,12)};
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,50));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,50));return grid;
    }
    void AddMetric(TableLayoutPanel container,string label,int count,Color color,Action? open=null)
    {
        int index=container.Controls.Count,row=index/2;
        if(container.RowCount<=row){container.RowCount=row+1;container.RowStyles.Add(new RowStyle(SizeType.AutoSize));}
        var card=WorkspaceCard();card.Margin=new Padding(0,0,10,10);card.Dock=DockStyle.Fill;
        Put(card,new Label{Text=label,AutoSize=true,ForeColor=Ink});
        var value=new Label{Text=count.ToString(),Tag="metric",AutoSize=true,ForeColor=color,Margin=new Padding(0,5,0,5)};
        Put(card,value);
        card.Paint+=(_,e)=>{
            int inset=card.LogicalToDeviceUnits(16);
            using var accent=new SolidBrush(value.ForeColor);
            e.Graphics.FillRectangle(accent,0,inset,card.LogicalToDeviceUnits(4),Math.Max(0,card.Height-2*inset));
        };
        if(open!=null)Put(card,ActionButton("Zobraziť",()=>{open();return Task.CompletedTask;}));
        container.Controls.Add(card,index%2,row);
    }
    static void FitDashboardMetrics(TableLayoutPanel grid,int minWidth=190,bool threeAcross=false)
    {
        void Reflow()
        {
            int width=grid.ClientSize.Width;
            if(width<=0)return;
            int minimum=Math.Max(grid.LogicalToDeviceUnits(minWidth),grid.Font.Height*(minWidth/19));
            int columns=grid.Controls.Count>=4 && width>=4*minimum ? 4 : threeAcross && grid.Controls.Count==3 && width>=3*minimum ? 3 : width>=2*minimum ? 2 : 1;
            if(columns==grid.ColumnCount)return;
            grid.SuspendLayout();
            try
            {
                grid.ColumnStyles.Clear();
                grid.RowStyles.Clear();
                grid.ColumnCount=columns;
                grid.RowCount=(grid.Controls.Count+columns-1)/columns;
                for(int i=0;i<columns;i++)grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100f/columns));
                for(int i=0;i<grid.RowCount;i++)grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                for(int i=0;i<grid.Controls.Count;i++)
                    grid.SetCellPosition(grid.Controls[i],new TableLayoutPanelCellPosition(i%columns,i/columns));
            }
            finally{grid.ResumeLayout();}
        }
        grid.SizeChanged+=(_,_)=>Reflow();
        grid.FontChanged+=(_,_)=>Reflow();
        grid.DpiChangedAfterParent+=(_,_)=>Reflow();
        Reflow();
    }
    void VerifyWorkspaceDesign()
    {
        using var sample=DeadlineScale(7,2,1,0);
        sample.Size=new Size(100,12);
        using var pixels=new Bitmap(100,12);
        sample.DrawToBitmap(pixels,sample.ClientRectangle);
        var palette=DesktopThemes.Current;
        if(pixels.GetPixel(69,6).ToArgb()!=palette.Good.ToArgb()||
           pixels.GetPixel(70,6).ToArgb()!=palette.Danger.ToArgb()||
           pixels.GetPixel(90,6).ToArgb()!=palette.Muted.ToArgb())
            throw new InvalidOperationException("Deadline scale regression.");
        Navigate("Nastavenia");Application.DoEvents();
        if(zoomSlider==null||zoomSlider.IsDisposed)throw new InvalidOperationException("Settings zoom missing.");
        Navigate("Nastavenia upozornení");Application.DoEvents();
        Navigate("Admin zóna");Application.DoEvents();
        if(surface.BackColor!=Workspace)throw new InvalidOperationException("Workspace theme not applied.");
        using var metrics=MetricGrid();AddMetric(metrics,"A",1,Navy);AddMetric(metrics,"B",2,AlertRed);AddMetric(metrics,"C",3,Navy);
        if(metrics.RowCount!=2||metrics.ColumnCount!=2||metrics.Controls.Count!=3)throw new InvalidOperationException("Metric card layout regression.");
        AddMetric(metrics,"D",4,Navy);
        metrics.AutoSize=false;
        FitDashboardMetrics(metrics);
        foreach(int columns in new[]{4,1,2,4})
        {
            metrics.Width=columns*Math.Max(metrics.LogicalToDeviceUnits(190),metrics.Font.Height*10);
            if(metrics.ColumnCount!=columns||metrics.RowCount!=4/columns||
                metrics.GetControlFromPosition(columns-1,4/columns-1)!=metrics.Controls[3])
                throw new InvalidOperationException("Dashboard reflow regression.");
        }
        using var button=ActionButton("+ Test",()=>Task.CompletedTask);
        if(button.BackColor!=Navy||button.ForeColor!=Color.White)throw new InvalidOperationException("Primary action style regression.");
    }
}
