using System.Data;
using System.Text.Json;
namespace CckMc.Desktop;
internal sealed partial class MainWindow
{
    // These profiles customize navigation, not authorization. Only local DEV admin is active.
    sealed record MenuProfile(string[] Modules,bool QuickSummary);
    static readonly string[] OptionalModules=["Upozornenia","Meradlá","Kalibrácie","Certifikáty","Príjem / výdaj","Oddelenia","Nastavenia"];
    static readonly Color SideBackground=Color.FromArgb(230,237,243);
    readonly Dictionary<string,MenuProfile> menuProfiles=new(StringComparer.Ordinal);
    readonly System.Windows.Forms.Timer sidebarTimer=new(){Interval=60000};
    readonly Label workGroup=new(){Text="PRACOVNÉ MODULY",AutoSize=true,ForeColor=Muted};
    readonly Label adminGroup=new(){Text="SPRÁVA",AutoSize=true,ForeColor=Muted};
    readonly Label quickTitle=new(){Text="RÝCHLY PREHĽAD",AutoSize=true,ForeColor=Muted};
    readonly TableLayoutPanel quickPanel=new(){ColumnCount=1,RowCount=4,AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,BackColor=Color.White,Margin=new Padding(0,6,0,6)};
    readonly Label quickTotal=new(){AutoSize=true,ForeColor=Ink,Text="Meradlá  —"};
    readonly Label quickOverdue=new(){AutoSize=true,ForeColor=AlertRed,Text="Po termíne  —"};
    readonly Label quickSoon=new(){AutoSize=true,ForeColor=AlertRed,Text="Končí  —"};
    readonly Label quickUnknown=new(){AutoSize=true,ForeColor=Muted,Text="Neurčené  —"};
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
        if(!DashboardRoles.Contains(role))throw new InvalidDataException("Neznáma rola.");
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
            b.FlatAppearance.BorderSize=0;
            b.Click+=(s,e)=>{if(!busy)Navigate(name);};
            navButtons[name]=b;navigation.Controls.Add(b);return b;
        }
        Nav("Dashboard");Nav("Upozornenia");
        navigation.Controls.Add(workGroup);
        foreach(var name in pages.Where(x=>x is not ("Dashboard" or "Upozornenia" or "Nastavenia")))Nav(name);
        navigation.Controls.Add(adminGroup);Nav("Nastavenia");Nav("Admin zóna");
        navigation.Controls.Add(quickTitle);
        quickPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        for(int i=0;i<4;i++)quickPanel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        int row=0;
        foreach(var label in new[]{quickTotal,quickOverdue,quickSoon,quickUnknown})
        {label.Dock=DockStyle.Top;quickPanel.Controls.Add(label,0,row++);}
        navigation.Controls.Add(quickPanel);
    }
    void ResizeSidebar(Font font,float factor)
    {
        var profile=MenuFor("admin");
        var shown=profile.Modules.Append("Dashboard").Append("Admin zóna");
        int width=shown.Select(x=>TextRenderer.MeasureText(x,font).Width+38).DefaultIfEmpty(130).Max();
        var navWidth=Math.Min(Math.Max((int)(176*factor),width+22),Math.Max(100,ClientSize.Width/3));
        shell.ColumnStyles[0].Width=navWidth;
        int inset=Math.Max(4,(int)(8*factor));
        navigation.Padding=new Padding(inset);
        int inner=Math.Max(60,navWidth-2*inset-20);
        navigation.SuspendLayout();
        foreach(var b in navButtons.Values)
        {
            b.Font=font;b.MinimumSize=Size.Empty;
            b.Padding=new Padding(Math.Max(4,(int)(8*factor)),0,2,0);
            b.Margin=new Padding(0,0,0,Math.Max(2,(int)(3*factor)));
            b.Width=inner;b.Height=Math.Max(font.Height+Math.Max(10,(int)(12*factor)),b.GetPreferredSize(new Size(inner,0)).Height);
            // Bound button height to the measured single-line text plus padding.
            b.Height=Math.Max(font.Height+Math.Max(10,(int)(12*factor)),(int)(30*factor));
        }
        var small=MakeFont(BodyPoints(uiZoom)*0.85f,FontStyle.Bold);
        foreach(var label in new[]{workGroup,adminGroup,quickTitle})
        {label.Font=small;label.MaximumSize=new Size(inner,0);label.Margin=new Padding(2,Math.Max(5,(int)(10*factor)),0,Math.Max(3,(int)(4*factor)));}
        quickPanel.Font=font;quickPanel.Padding=new Padding(Math.Max(4,(int)(7*factor)));
        quickPanel.MinimumSize=Size.Empty;quickPanel.MaximumSize=new Size(inner,0);quickPanel.Width=inner;
        foreach(var label in new[]{quickTotal,quickOverdue,quickSoon,quickUnknown})
        {label.Font=label==quickOverdue||label==quickSoon?MakeFont(BodyPoints(uiZoom),FontStyle.Bold):font;label.MaximumSize=new Size(Math.Max(40,inner-quickPanel.Padding.Horizontal-6),0);label.Margin=new Padding(0,3,0,3);}
        navigation.ResumeLayout(true);
    }
    void RefreshSidebar()
    {
        var profile=MenuFor("admin");
        foreach(var (key,b) in navButtons)
        {
            b.Visible=key is "Dashboard" or "Admin zóna"||profile.Modules.Contains(key);
            bool selected=key==page||(key=="Admin zóna"&&page is "Editor menu" or "Editor dashboardu" or "Databáza" or "Audit trail" or "Import / Export");
            b.BackColor=selected?Navy:SideBackground;b.ForeColor=selected?Color.White:Ink;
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
        if(!MenuFor("admin").QuickSummary)return;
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
        quickTotal.Text="Nevyradené  "+N(total);
        quickOverdue.Text="Po termíne  "+N(overdue);
        quickSoon.Text="Do "+alertWeeks+" týž.  "+N(soon);
        quickUnknown.Text="Neurčené  "+N(unknown);
        quickOverdue.ForeColor=overdue>0?AlertRed:Muted;quickSoon.ForeColor=soon>0?AlertRed:Muted;
    }
    void AdminPage(TableLayoutPanel stack)
    {
        Put(stack,Note("Lokálna administrátorská zóna DEV. Táto položka zostáva dostupná aj po skrytí Nastavení, aby sa menu dalo obnoviť. Skutočné prihlasovanie a serverové oprávnenia zatiaľ nie sú zavedené."));
        Put(stack,ActionButton("Viditeľnosť bočného menu",()=>{Navigate("Editor menu");return Task.CompletedTask;}));
        Put(stack,ActionButton("Editor dashboardu",()=>{Navigate("Editor dashboardu");return Task.CompletedTask;}));
        Put(stack,ActionButton("Všetky nastavenia",()=>{Navigate("Nastavenia");return Task.CompletedTask;}));
        Put(stack,ActionButton("Databáza a import",()=>{Navigate("Databáza");return Task.CompletedTask;}));
    }
    void MenuEditor(TableLayoutPanel stack)
    {
        Put(stack,ActionButton("Späť do Admin zóny",()=>{Navigate("Admin zóna");return Task.CompletedTask;}));
        Put(stack,Note("Vyberte položky bočného menu pre konkrétnu rolu. Admin profil sa prejaví hneď po uložení. Ostatné profily sú uložené pre budúce účty; nejde o aktívne obmedzenie prístupu k dátam."));
        var role=new ComboBox{DropDownStyle=ComboBoxStyle.DropDownList};
        role.Items.AddRange(DashboardRoleNames.Cast<object>().ToArray());role.SelectedIndex=0;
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
