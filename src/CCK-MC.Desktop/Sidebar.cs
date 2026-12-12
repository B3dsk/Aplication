using System.Data;
using System.Text.Json;
namespace CckMc.Desktop;
internal sealed partial class MainWindow
{
    // These profiles customize navigation, not authorization. Only local DEV admin is active.
    sealed record MenuProfile(string[] Modules,bool QuickSummary);
    static readonly string[] OptionalModules=["Upozornenia","Meradlá","Kalibrácie","Certifikáty","Príjem / výdaj","Oddelenia","Nastavenia"];
    static readonly Color SideBackground=Color.FromArgb(234,241,247);
    readonly Dictionary<string,MenuProfile> menuProfiles=new(StringComparer.Ordinal);
    readonly System.Windows.Forms.Timer sidebarTimer=new(){Interval=60000};
    readonly Label workGroup=new(){Text="MODULY",AutoSize=true,ForeColor=Muted};
    readonly Label adminGroup=new(){Text="SPRÁVA",AutoSize=true,ForeColor=Muted};
    readonly Label quickTitle=new(){Text="PREHĽAD",AutoSize=true,ForeColor=Muted};
    readonly TableLayoutPanel quickPanel=new(){ColumnCount=2,RowCount=4,AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,BackColor=Color.White,Margin=new Padding(0,6,0,6)};
    readonly Label quickTotal=new(){AutoSize=true,ForeColor=Ink,Text="Nevyradené"};
    readonly Label quickOverdue=new(){AutoSize=true,ForeColor=AlertRed,Text="Po termíne"};
    readonly Label quickSoon=new(){AutoSize=true,ForeColor=AlertRed,Text="Končí do 3 týž."};
    readonly Label quickUnknown=new(){AutoSize=true,ForeColor=Muted,Text="Bez termínu"};
    string MenuPath=>Path.Combine(root,"menu-profiles.json");
    static string[] AllowedMenu(string role)=>role switch{
        "admin"=>OptionalModules,
        "workshop"=>OptionalModules.Where(x=>x!="Nastavenia").ToArray(),
        "department"=>["Upozornenia","Meradlá","Kalibrácie","Certifikáty"],
        _=>[]};
    static MenuProfile DefaultMenu(string role)=>role switch{
        "admin"=>new(OptionalModules.ToArray(),true),
        "workshop"=>new(AllowedMenu(role),true),
        "department"=>new(["Upozornenia","Meradlá"],true),
        _=>new([],false)};
    static MenuProfile RestrictMenu(string role,MenuProfile profile)
    {
        var allowed=AllowedMenu(role);
        var modules=allowed.Where(x=>profile.Modules?.Contains(x,StringComparer.Ordinal)==true).ToArray();
        return new(modules,role!="quality"&&DashboardRoles.Contains(role)&&profile.QuickSummary);
    }
    MenuProfile MenuFor(string role)=>RestrictMenu(role,menuProfiles.TryGetValue(role,out var p)?p:DefaultMenu(role));
    void LoadMenuProfiles()
    {
        try{
            if(!File.Exists(MenuPath))return;
            var saved=JsonSerializer.Deserialize<Dictionary<string,MenuProfile>>(File.ReadAllText(MenuPath));
            if(saved==null)return;
            foreach(var role in DashboardRoles)if(saved.TryGetValue(role,out var p)&&p!=null)menuProfiles[role]=RestrictMenu(role,p);
        }catch{state.Text="Nastavenia menu sa nedajú načítať; používajú sa predvolené hodnoty.";}
    }
    void SaveMenuProfile(string role,MenuProfile profile)
    {
        RequireAdmin();if(!DashboardRoles.Contains(role))throw new InvalidDataException("Neznáma rola.");
        var copy=DashboardRoles.ToDictionary(r=>r,r=>MenuFor(r));
        copy[role]=RestrictMenu(role,profile);
        if(!testMode)AtomicText(MenuPath,JsonSerializer.Serialize(copy));
        foreach(var (r,p) in copy)menuProfiles[r]=p;
        RefreshSidebar();
    }
    void BuildSidebar()
    {
        Button Nav(string name)
        {
            var b=new Button{Text=name,AutoSize=false,TextAlign=ContentAlignment.MiddleLeft,FlatStyle=FlatStyle.Flat,ForeColor=Ink,BackColor=SideBackground,UseVisualStyleBackColor=false,TabStop=true};
            b.FlatAppearance.BorderSize=0;b.FlatAppearance.MouseOverBackColor=Color.FromArgb(211,226,239);
            b.Click+=(s,e)=>{if(!busy)Navigate(name);};
            navButtons[name]=b;navigation.Controls.Add(b);return b;
        }
        Nav("Dashboard");Nav("Upozornenia");
        navigation.Controls.Add(workGroup);
        foreach(var name in pages.Where(x=>x is not ("Dashboard" or "Upozornenia" or "Nastavenia")))Nav(name);
        navigation.Controls.Add(adminGroup);Nav("Nastavenia");Nav("Admin zóna");Nav("Používatelia");Nav("Môj účet");
        navigation.Controls.Add(quickTitle);
        quickPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        quickPanel.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        for(int i=0;i<4;i++)quickPanel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        var captions=new[]{quickTotal,quickOverdue,quickSoon,quickUnknown};
        for(int row=0;row<captions.Length;row++)
        {
            var label=captions[row];label.Dock=DockStyle.Fill;label.TextAlign=ContentAlignment.MiddleLeft;
            var value=quickValues[row];value.Dock=DockStyle.Fill;value.TextAlign=ContentAlignment.MiddleRight;
            quickPanel.Controls.Add(label,0,row);quickPanel.Controls.Add(value,1,row);
        }
        navigation.Controls.Add(quickPanel);
    }
    void ResizeSidebar(Font font,float factor)
    {
        if(resizingSidebar||shell.ColumnStyles.Count<3)return;
        resizingSidebar=true;
        try{
            var profile=MenuFor(CurrentRole);
            var shown=profile.Modules.Append("Dashboard").Append("Admin zóna").Append("Používatelia").Append("Môj účet").Select(UiLanguage.T);
            int measured=shown.Select(x=>TextRenderer.MeasureText(x,font).Width+38).DefaultIfEmpty(130).Max();
            int dpi=Math.Max(96,DeviceDpi);
            int autoWidth=Math.Max((int)(220*factor*dpi/96f),measured+22);
            int available=Math.Max(320,ClientSize.Width);
            int maximum=Math.Max(120,Math.Min(available-240,(int)(available*0.55)));
            int minimum=Math.Min(maximum,Math.Max(110,(int)(140*dpi/96f)));
            int requested=sidebarWidthDip.HasValue?(int)Math.Round(sidebarWidthDip.Value*dpi/96f):autoWidth;
            int navWidth=Math.Clamp(requested,minimum,maximum);
            shell.ColumnStyles[0].Width=navWidth;
            shell.ColumnStyles[1].Width=Math.Max(8,(int)(9*dpi/96f));
            int inset=Math.Max(4,(int)(8*factor));
            navigation.Padding=new Padding(inset);
            int inner=Math.Max(60,navWidth-2*inset-SystemInformation.VerticalScrollBarWidth-3);
            navigation.SuspendLayout();
            foreach(var b in navButtons.Values)
            {
                b.Font=font;b.MinimumSize=Size.Empty;
                b.Padding=new Padding(Math.Max(4,(int)(8*factor)),0,2,0);
                b.Margin=new Padding(0,0,0,Math.Max(2,(int)(3*factor)));
                b.Width=inner;b.AutoEllipsis=true;
                b.Height=Math.Max(font.Height+Math.Max(12,(int)(16*factor)),(int)(36*factor));
                sidebarTips.SetToolTip(b,b.Text);
            }
            var small=MakeFont(BodyPoints(uiZoom)*0.85f,FontStyle.Bold);
            foreach(var label in new[]{workGroup,adminGroup,quickTitle})
            {label.Font=small;label.MaximumSize=new Size(inner,0);label.Margin=new Padding(2,Math.Max(5,(int)(10*factor)),0,Math.Max(3,(int)(4*factor)));}
            quickPanel.Font=font;quickPanel.Padding=new Padding(Math.Max(4,(int)(7*factor)));
            quickPanel.MinimumSize=new Size(inner,0);quickPanel.MaximumSize=new Size(inner,0);quickPanel.Width=inner;
            var captionFont=MakeFont(BodyPoints(uiZoom)*0.9f);
            var countFont=MakeFont(BodyPoints(uiZoom)*1.12f,FontStyle.Bold);
            var valueWidth=Math.Min(Math.Max(TextRenderer.MeasureText("99999",countFont).Width+4,30),Math.Max(30,inner/2));
            foreach(var label in new[]{quickTotal,quickOverdue,quickSoon,quickUnknown})
            {
                label.Font=captionFont;label.MaximumSize=new Size(Math.Max(20,inner-quickPanel.Padding.Horizontal-valueWidth-8),0);
                label.Margin=new Padding(0,5,4,5);
            }
            foreach(var value in quickValues)
            {
                value.Font=countFont;value.MinimumSize=Size.Empty;value.MaximumSize=Size.Empty;
                value.Margin=new Padding(0,4,0,4);
            }
            navigation.ResumeLayout(true);
        }finally{resizingSidebar=false;}
    }
    void RefreshSidebar()
    {
        var profile=MenuFor(CurrentRole);
        foreach(var (key,b) in navButtons)
        {
            b.Visible=CanOpen(key)&&(key is "Dashboard" or "Admin zóna" or "Používatelia" or "Môj účet"||profile.Modules.Contains(key));
            bool selected=key==page||(key=="Admin zóna"&&page is "Editor menu" or "Editor dashboardu" or "Databáza" or "Audit trail" or "Import / Export");
            selected=selected||(key=="Nastavenia"&&page=="Nastavenia upozornení");
            b.BackColor=selected?DesktopThemes.Current.Accent:DesktopThemes.Back(SideBackground);b.ForeColor=selected?Color.White:DesktopThemes.Fore(Ink);
            b.FlatAppearance.MouseOverBackColor=DesktopThemes.IsClassic?Color.FromArgb(211,226,239):DesktopThemes.Current.Selection;
            b.Font=selected?MakeFont(BodyPoints(uiZoom),FontStyle.Bold):BodyFont;
        }
        workGroup.Visible=profile.Modules.Any(x=>x is not ("Upozornenia" or "Nastavenia"));
        quickTitle.Visible=quickPanel.Visible=profile.QuickSummary;
        ResizeSidebar(BodyFont,uiZoom/100f);
        RefreshSidebarCounts();
    }
    void StartSidebarTimer()
    {
        sidebarTimer.Tick+=(s,e)=>{if(!busy&&!mirrorWorking)RefreshSidebarCounts();};
        sidebarTimer.Start();
    }
    void RefreshSidebarCounts()
    {
        if(!MenuFor(CurrentRole).QuickSummary)return;
        if(testMode||!File.Exists(Database)){SetSidebarCounts(null,null,null,null);return;}
        try{
            using var terms=Terms();
            var active=terms.AsEnumerable().Where(r=>Convert.ToString(r["Metrologický stav"])!="retired").ToArray();
            using var alerts=AlertData(terms,DateOnly.FromDateTime(DateTime.Today),alertWeeks);
            SetSidebarCounts(active.Length,alerts.AsEnumerable().Count(r=>r.Field<string>("Upozornenie")=="Po termíne"),alerts.AsEnumerable().Count(r=>r.Field<string>("Upozornenie")=="Končí kalibrácia"),alerts.AsEnumerable().Count(r=>r.Field<string>("Upozornenie")=="Neurčený termín"));
        }catch{SetSidebarCounts(null,null,null,null);}
    }
    void SetSidebarCounts(int? total,int? overdue,int? soon,int? unknown)
    {
        string N(int? x)=>x?.ToString()??"—";
        quickTotal.Text="Nevyradené";
        quickOverdue.Text="Po termíne";
        quickSoon.Text="Do "+alertWeeks+" týž.";
        quickUnknown.Text="Bez termínu";
        quickValues[0].Text=N(total);quickValues[1].Text=N(overdue);quickValues[2].Text=N(soon);quickValues[3].Text=N(unknown);
        quickOverdue.ForeColor=quickValues[1].ForeColor=overdue>0?DesktopThemes.Fore(AlertRed):DesktopThemes.Fore(Muted);
        quickSoon.ForeColor=quickValues[2].ForeColor=soon>0?DesktopThemes.Fore(AlertRed):DesktopThemes.Fore(Muted);
        quickValues[0].ForeColor=DesktopThemes.Fore(Navy);quickValues[3].ForeColor=DesktopThemes.Fore(Muted);
    }
    void AdminPage(TableLayoutPanel stack)
    {
        RequireAdmin();Put(stack,Note("Správa aplikácie • Lokálne účty DEV. Centrálne serverové oprávnenia zatiaľ nie sú zavedené."));
        Put(stack,SettingsTile("Používatelia","Účty, roly, oddelenia a heslá.",("Správa používateľov","Používatelia")));
        Put(stack,SettingsTile("Používateľské rozhranie","Nastavenie navigácie a úvodnej obrazovky.",("Viditeľnosť bočného menu","Editor menu"),("Editor dashboardu","Editor dashboardu")));
        Put(stack,SettingsTile("Údaje a údržba","Databáza, import, export a záznamy zmien.",("Databáza a reset","Databáza"),("Import / Export","Import / Export"),("Audit trail","Audit trail")));
        Put(stack,SettingsTile("Konfigurácia","Vzhľad, termíny a e-mailové upozornenia.",("Všetky nastavenia","Nastavenia"),("Upozornenia a e-mail","Nastavenia upozornení")));
    }
    void MenuEditor(TableLayoutPanel stack)
    {
        Put(stack,ActionButton("Späť do Admin zóny",()=>{Navigate("Admin zóna");return Task.CompletedTask;}));
        Put(stack,Note("Vyberte položky bočného menu pre konkrétnu rolu. Admin profil sa prejaví hneď po uložení. Profily sa použijú po prihlásení. Viditeľnosť menu nie je samotné oprávnenie."));
        var role=new ComboBox{DropDownStyle=ComboBoxStyle.DropDownList};
        role.Items.AddRange(DashboardRoleNames.Cast<object>().ToArray());role.SelectedIndex=0;UiLanguage.Choice(role);
        Put(stack,new Label{Text="Používateľská rola",AutoSize=true});Put(stack,role);
        Put(stack,Note("Dashboard je pevná domovská stránka. Admin zóna je pevný vstup pre administrátora."));
        var boxes=new Dictionary<string,CheckBox>();
        foreach(var module in OptionalModules)
        {
            var b=new CheckBox{Text=module,AutoSize=true,Margin=new Padding(0,5,0,5)};
            boxes.Add(module,b);Put(stack,b);
        }
        var summary=new CheckBox{Text="Rýchly prehľad pod navigáciou",AutoSize=true,Margin=new Padding(0,10,0,8)};Put(stack,summary);
        var preview=Note("");Put(stack,preview);
        string Key()=>DashboardRoles[Math.Max(0,role.SelectedIndex)];
        MenuProfile Selected()=>RestrictMenu(Key(),new(boxes.Where(p=>p.Value.Checked).Select(p=>p.Key).ToArray(),summary.Checked));
        void UpdatePreview()
        {
            var p=Selected();
            preview.Text="Náhľad: Dashboard"+(p.Modules.Length==0?"":" → "+string.Join(" → ",p.Modules))+(Key()=="admin"?" → Admin zóna":"")+(p.QuickSummary?" | Rýchly prehľad":"");
        }
        void Set(MenuProfile p)
        {
            var allowed=AllowedMenu(Key());
            foreach(var (name,box) in boxes){box.Enabled=allowed.Contains(name);box.Checked=box.Enabled&&p.Modules.Contains(name);}
            summary.Enabled=Key()!="quality";summary.Checked=summary.Enabled&&p.QuickSummary;
            UpdatePreview();
        }
        foreach(var box in boxes.Values)box.CheckedChanged+=(s,e)=>UpdatePreview();
        summary.CheckedChanged+=(s,e)=>UpdatePreview();
        role.SelectedIndexChanged+=(s,e)=>Set(MenuFor(Key()));
        Set(MenuFor(Key()));
        Put(stack,ActionButton("Uložiť a použiť viditeľnosť",()=>{
            SaveMenuProfile(Key(),Selected());state.Text="Viditeľnosť menu uložená – "+role.Text;return Task.CompletedTask;
        }));
        Put(stack,ActionButton("Obnoviť predvolené menu",()=>{Set(DefaultMenu(Key()));return Task.CompletedTask;}));
    }
    void VerifySidebar()
    {
        var all=new MenuProfile(OptionalModules.ToArray(),true);
        var dept=RestrictMenu("department",all);
        if(dept.Modules.Contains("Nastavenia")||dept.Modules.Contains("Príjem / výdaj")||dept.Modules.Contains("Oddelenia"))throw new InvalidOperationException("Department menu exceeded role.");
        if(RestrictMenu("quality",all).Modules.Length!=0||RestrictMenu("quality",all).QuickSummary)throw new InvalidOperationException("Quality profile received operational menu.");
        var copy=JsonSerializer.Deserialize<MenuProfile>(JsonSerializer.Serialize(all));
        if(copy==null||!copy.Modules.SequenceEqual(all.Modules)||!copy.QuickSummary)throw new InvalidOperationException("Menu persistence regression.");
        Navigate("Editor menu");
        SaveMenuProfile("admin",new([],false));
        Application.DoEvents();
        if(!navButtons["Dashboard"].Visible||!navButtons["Admin zóna"].Visible||navButtons["Meradlá"].Visible||navButtons["Nastavenia"].Visible||quickPanel.Visible)throw new InvalidOperationException("Admin menu visibility regression.");
        SaveMenuProfile("admin",DefaultMenu("admin"));
        Application.DoEvents();
        if(!navButtons["Meradlá"].Visible||!quickPanel.Visible)throw new InvalidOperationException("Menu defaults restore regression.");
    }
}
