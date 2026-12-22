using System.Text.Json;
namespace CckMc.Desktop;
internal sealed partial class MainWindow
{
    sealed record DashboardLayoutOptions(int Scale=80,bool TechnicalDetails=false,bool StatusCollapsed=false,bool UpcomingCollapsed=false,bool DepartmentsCollapsed=false);
    DashboardLayoutOptions? dashboardLayout;
    string DashboardLayoutPath=>Path.Combine(root,"dashboard-layout-"+HashBytes(System.Text.Encoding.UTF8.GetBytes(currentUser.Name.Trim().ToUpperInvariant()))+".json");
    DashboardLayoutOptions DashboardLayout
    {
        get{
            if(dashboardLayout!=null)return dashboardLayout;
            try{
                var saved=File.Exists(DashboardLayoutPath)?JsonSerializer.Deserialize<DashboardLayoutOptions>(File.ReadAllText(DashboardLayoutPath)):null;
                dashboardLayout=saved is {Scale:>=60 and <=120}?saved:new();
            }catch{dashboardLayout=new();}
            return dashboardLayout;
        }
    }
    void SaveDashboardLayout(DashboardLayoutOptions value)
    {
        if(!testMode){Directory.CreateDirectory(root);AtomicText(DashboardLayoutPath,JsonSerializer.Serialize(value));}
        dashboardLayout=value;
    }
    void AddDashboardLayoutControls(TableLayoutPanel stack)
    {
        var row=new FlowLayoutPanel{AutoSize=true,WrapContents=true,Margin=new Padding(0,0,0,6)};
        row.Controls.Add(new Label{Text="Veľkosť dashboardu",AutoSize=true,Margin=new Padding(0,6,8,0)});
        var size=new ComboBox{DropDownStyle=ComboBoxStyle.DropDownList,Width=90};
        size.Items.AddRange(new object[]{60,70,80,90,100,110,120});
        size.SelectedItem=DashboardLayout.Scale;
        size.Format+=(_,e)=>e.Value=e.ListItem+" %";
        size.SelectedIndexChanged+=(_,_)=>{
            if(size.SelectedItem is int scale){
                SaveDashboardLayout(DashboardLayout with{Scale=scale});
                Navigate("Dashboard");
            }
        };
        row.Controls.Add(size);
        Put(stack,row);
    }

    // Keep this wrapper's header visible even when the content is hidden. Zero-height
    // body row ensures that a collapsed section releases its dashboard space.
    Action<string,Color> AddDashboardSection(TableLayoutPanel stack,string key,string titleText,Control body,bool expanded,Action<bool> save)
    {
        var section=WorkspaceCard();
        section.Name=key+"Section";
        section.Padding=new Padding(8,4,8,4);
        section.Margin=new Padding(0,0,0,6);
        var header=new TableLayoutPanel{ColumnCount=2,RowCount=1,AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,Margin=Padding.Empty,Padding=Padding.Empty};
        header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        var arrow=new Button{Name=key+"Toggle",AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,Padding=Padding.Empty,Margin=new Padding(0,0,6,0),MinimumSize=new Size(24,22),Anchor=AnchorStyles.Left};
        StyleAction(arrow);arrow.FlatAppearance.BorderSize=0;
        var caption=Heading(titleText);
        caption.Name=key+"Header";
        caption.Margin=new Padding(0,2,0,2);
        caption.Anchor=AnchorStyles.Left;caption.Cursor=Cursors.Hand;
        header.Controls.Add(arrow,0,0);header.Controls.Add(caption,1,0);
        header.SizeChanged+=(_,_)=>{
            int width=Math.Max(1,header.ClientSize.Width-arrow.Width-arrow.Margin.Horizontal-2);
            if(header.ClientSize.Width>arrow.Width+12&&caption.MaximumSize.Width!=width)caption.MaximumSize=new Size(width,0);
        };
        Put(section,header);
        body.Name=key+"Body";
        body.Margin=Padding.Empty;
        Put(section,body);
        var collapsedText=UiLanguage.T(titleText);
        var collapsedColor=DesktopThemes.Current.Heading;
        void RenderHeader()
        {
            arrow.Text=expanded?"▾":"▸";
            arrow.AccessibleName=UiLanguage.T(expanded?"Zbaliť":"Rozbaliť")+": "+UiLanguage.T(titleText);
            sidebarTips.SetToolTip(arrow,arrow.AccessibleName);
            sidebarTips.SetToolTip(caption,arrow.AccessibleName);
            caption.Text=expanded?UiLanguage.T(titleText):collapsedText;
            caption.ForeColor=expanded?DesktopThemes.Current.Heading:collapsedColor;
        }
        void Render()
        {
            section.SuspendLayout();stack.SuspendLayout();
            try{
                section.RowStyles[1].SizeType=expanded?SizeType.AutoSize:SizeType.Absolute;
                section.RowStyles[1].Height=0;
                body.Visible=expanded;
                RenderHeader();
            }finally{section.ResumeLayout(true);stack.ResumeLayout(true);}
        }
        void Toggle()
        {
            expanded=!expanded;Render();
            try{save(expanded);}
            catch(Exception ex){state.Text=UiLanguage.T("Nastavenie zbalenia sa nepodarilo uložiť.")+" "+ex.Message;}
        }
        arrow.Click+=(_,_)=>Toggle();
        caption.Click+=(_,_)=>Toggle();
        Put(stack,section);
        Render();
        return (summary,color)=>{
            collapsedText=summary;collapsedColor=color;
            if(!expanded&&!caption.IsDisposed)RenderHeader();
        };
    }

    TableLayoutPanel DashboardSectionBody()
    {
        var body=new TableLayoutPanel{ColumnCount=1,AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,Margin=Padding.Empty,Padding=new Padding(4,4,4,0)};
        body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        return body;
    }
}
