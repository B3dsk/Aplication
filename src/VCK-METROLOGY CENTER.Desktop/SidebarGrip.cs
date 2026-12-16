using System.Globalization;
namespace CckMc.Desktop;
internal sealed partial class MainWindow
{
    readonly Panel sidebarGrip=new(){Dock=DockStyle.Fill,Margin=Padding.Empty,BackColor=Color.FromArgb(218,228,235),Cursor=Cursors.VSplit,TabStop=false,AccessibleName="Potiahnutím zmeňte šírku menu"};
    readonly ToolTip sidebarTips=new();
    readonly Label[] quickValues=Enumerable.Range(0,5).Select(_=>new Label{AutoSize=true,Text="—",ForeColor=Navy}).ToArray();
    int? sidebarWidthDip;
    bool resizingSidebar,draggingSidebar;
    int dragOrigin,dragWidth;
    string SidebarWidthPath=>Path.Combine(root,"sidebar-width.txt");
    void LoadSidebarWidth()
    {
        try{if(File.Exists(SidebarWidthPath)&&int.TryParse(File.ReadAllText(SidebarWidthPath),out int saved))sidebarWidthDip=Math.Clamp(saved,80,1200);}
        catch(IOException){}catch(UnauthorizedAccessException){}
    }
    void SaveSidebarWidth()
    {
        if(testMode)return;
        try{
            if(sidebarWidthDip.HasValue)AtomicText(SidebarWidthPath,sidebarWidthDip.Value.ToString(CultureInfo.InvariantCulture));
            else if(File.Exists(SidebarWidthPath))File.Delete(SidebarWidthPath);
        }catch(Exception ex){state.Text="Šírku menu sa nepodarilo uložiť: "+ex.Message;}
    }
    void SetSidebarWidthPixels(int width)
    {
        sidebarWidthDip=Math.Clamp((int)Math.Round(width*96.0/Math.Max(96,DeviceDpi)),80,1200);
        ResizeSidebar(BodyFont,uiZoom/100f);
    }
    void ConfigureSidebarGrip()
    {
        sidebarTips.SetToolTip(sidebarGrip,UiLanguage.T("Potiahnite doľava alebo doprava. Dvojklik obnoví automatickú šírku."));
        sidebarGrip.Paint+=(s,e)=>{
            int x=sidebarGrip.ClientSize.Width/2,y=sidebarGrip.ClientSize.Height/2;
            using var brush=new SolidBrush(Color.FromArgb(111,139,157));
            for(int i=-1;i<=1;i++)e.Graphics.FillEllipse(brush,x-2,y+i*7-2,4,4);
        };
        sidebarGrip.MouseDown+=(s,e)=>{
            if(e.Button!=MouseButtons.Left)return;
            draggingSidebar=true;dragOrigin=sidebarGrip.PointToScreen(e.Location).X;dragWidth=(int)shell.ColumnStyles[0].Width;
            sidebarGrip.Capture=true;sidebarGrip.BackColor=Color.FromArgb(165,193,211);
        };
        sidebarGrip.MouseMove+=(s,e)=>{
            if(!draggingSidebar)return;
            int delta=sidebarGrip.PointToScreen(e.Location).X-dragOrigin;
            SetSidebarWidthPixels(dragWidth+delta);
        };
        void FinishDrag()
        {
            if(!draggingSidebar)return;
            draggingSidebar=false;sidebarGrip.Capture=false;
            sidebarGrip.BackColor=DesktopThemes.Back(Color.FromArgb(218,228,235));SaveSidebarWidth();
        }
        sidebarGrip.MouseUp+=(s,e)=>FinishDrag();
        sidebarGrip.MouseCaptureChanged+=(s,e)=>{if(!sidebarGrip.Capture)FinishDrag();};
        sidebarGrip.MouseDoubleClick+=(s,e)=>{if(e.Button==MouseButtons.Left){FinishDrag();sidebarWidthDip=null;ResizeSidebar(BodyFont,uiZoom/100f);SaveSidebarWidth();}};
        SizeChanged+=(s,e)=>ResizeSidebar(BodyFont,uiZoom/100f);
        DpiChanged+=(s,e)=>BeginInvoke(new Action(()=>{if(!IsDisposed)ResizeSidebar(BodyFont,uiZoom/100f);}));
    }
    void VerifySidebarSizing()
    {
        ClientSize=new Size(1160,760);
        ApplyZoom(100);
        SetSidebarWidthPixels(300);
        Application.DoEvents();
        int first=(int)shell.ColumnStyles[0].Width;
        SetSidebarWidthPixels(420);
        Application.DoEvents();
        int second=(int)shell.ColumnStyles[0].Width;
        if(second<=first||shell.ColumnStyles.Count!=3||sidebarGrip.Width<1)throw new InvalidOperationException("Sidebar resize regression.");
        SetSidebarCounts(15,2,1,3,7);
        if(quickPanel.ColumnCount!=2||quickValues[0].Text!="15"||quickValues[1].Text!="2"||quickValues[2].Text!="1"||quickValues[3].Text!="3"||quickValues[4].Text!="7"||quickPanel.GetControlFromPosition(0,4)!=quickCertificates||quickOverdue.Text!="Po termíne")throw new InvalidOperationException("Sidebar summary alignment data regression.");
        if(quickValues[1].ForeColor!=AlertRed||quickValues[2].ForeColor!=AlertRed)throw new InvalidOperationException("Sidebar warning color regression.");
        sidebarWidthDip=null;ResizeSidebar(BodyFont,uiZoom/100f);SetSidebarCounts(null,null,null,null,null);
        if(quickValues[4].Text!="—")throw new InvalidOperationException("Certificate count reset regression.");
    }
}
