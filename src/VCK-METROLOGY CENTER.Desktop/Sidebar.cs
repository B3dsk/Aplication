using System.Data;
using System.Text.Json;
namespace CckMc.Desktop;
internal sealed partial class MainWindow
{
    // These profiles customize navigation, not authorization. Only local DEV admin is active.
    sealed record MenuProfile(string[] Modules,bool QuickSummary);
    static readonly string[] OptionalModules=["Upozornenia","Meradlá","Etalóny","Kalibrácie","Externé kalibrácie","Certifikáty","Príjem / výdaj","Oddelenia","Nastavenia"];
    static readonly Color SideBackground=Color.FromArgb(234,241,247);
    readonly Dictionary<string,MenuProfile> menuProfiles=new(StringComparer.Ordinal);
    readonly System.Windows.Forms.Timer sidebarTimer=new(){Interval=60000};
    readonly CheckBox workGroup=SectionToggle("MODULY");
    readonly Label adminGroup=new(){Text="SPRÁVA",AutoSize=true,ForeColor=Muted};
    readonly CheckBox quickTitle=SectionToggle("PREHĽAD");
    readonly TableLayoutPanel quickPanel=new(){ColumnCount=2,RowCount=5,AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,BackColor=Color.White,Margin=new Padding(0,6,0,6)};
    readonly Label quickTotal=new(){AutoSize=true,ForeColor=Ink,Text="Nevyradené"};
    readonly Label quickOverdue=new(){AutoSize=true,ForeColor=AlertRed,Text="Po termíne"};
    readonly Label quickSoon=new(){AutoSize=true,ForeColor=AlertRed,Text="Končí do 3 týž."};
    readonly Label quickUnknown=new(){AutoSize=true,ForeColor=Muted,Text="Bez termínu"};
    readonly Label quickCertificates=new(){AutoSize=true,ForeColor=Ink,Text="Certifikáty"};
    readonly Label quickCertificateValue=new(){AutoSize=true,Text="—"};
    string MenuPath=>Path.Combine(root,"menu-profiles.json");
    static string[] AllowedMenu(string role)=>role switch{
        "admin"=>OptionalModules,
        "workshop"=>OptionalModules.Where(x=>x!="Nastavenia"&&x!="Externé kalibrácie").ToArray(),
        "department"=>["Upozornenia","Meradlá","Etalóny","Kalibrácie","Certifikáty"],
        "quality"=>["Etalóny"],
        _=>[]};
    static MenuProfile DefaultMenu(string role)=>role switch{
        "admin"=>new(OptionalModules.ToArray(),true),
        "workshop"=>new(AllowedMenu(role),true),
        "department"=>new(["Upozornenia","Meradlá"],true),
        _=>new([],false)};
    static MenuProfile RestrictMenu(string role,MenuProfile profile)
    {
        var allowed=AllowedMenu(role);
        var modules=allowed.Where(x=>x=="Etalóny"||profile.Modules?.Contains(x,StringComparer.Ordinal)==true).ToArray();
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
    static CheckBox SectionToggle(string title)
    {
        var toggle=new CheckBox {
            Text=title, Checked=true, Appearance=Appearance.Button, FlatStyle=FlatStyle.Flat,
            TextAlign=ContentAlignment.MiddleLeft, ForeColor=Muted, TabStop=true,
            UseVisualStyleBackColor=false, AutoEllipsis=true
        };
        toggle.FlatAppearance.BorderSize=0;
        toggle.Paint+=(_,e)=>{
            int r=Math.Max(3,toggle.Font.Height/4);
            int x=toggle.Width-2*r-4, y=toggle.Height/2;
            using var pen=new Pen(toggle.ForeColor,Math.Max(1f,r/3f));
            e.Graphics.SmoothingMode=System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            Point[] points=toggle.Checked
                ? [new(x-r,y-r/2),new(x,y+r/2),new(x+r,y-r/2)]
                : [new(x-r/2,y-r),new(x+r/2,y),new(x-r/2,y+r)];
            e.Graphics.DrawLines(pen,points);
        };
        return toggle;
    }
    readonly HashSet<string> workModules=new(StringComparer.Ordinal);

    void BuildSidebar()
    {
        Button Nav(string name)
        {
            var b=new Button{Text=name,AutoSize=false,TextAlign=ContentAlignment.MiddleLeft,FlatStyle=FlatStyle.Flat,ForeColor=Ink,BackColor=SideBackground,UseVisualStyleBackColor=false,TabStop=true};
            b.Cursor=Cursors.Hand;
            b.Paint+=(s,e)=>{
                DrawNavigationIcon(e.Graphics,b,name);
                if(b.BackColor!=DesktopThemes.Current.Accent)return;
                int inset=b.Height/4;
                e.Graphics.FillRectangle(Brushes.White,0,inset,b.LogicalToDeviceUnits(3),b.Height-2*inset);
            };
            b.FlatAppearance.BorderSize=0;b.FlatAppearance.MouseOverBackColor=Color.FromArgb(211,226,239);
            b.Click+=(s,e)=>{if(!busy)Navigate(name);};
            navButtons[name]=b;navigation.Controls.Add(b);return b;
        }
        Nav("Dashboard");Nav("Upozornenia");
        navigation.Controls.Add(workGroup);
        foreach(var name in pages.Where(x=>x is not ("Dashboard" or "Upozornenia" or "Nastavenia"))){
            workModules.Add(name);
            Nav(name);
        }
        workGroup.CheckedChanged+=(_,_)=>UpdateSectionVisibility(MenuFor(CurrentRole));
        quickTitle.CheckedChanged+=(_,_)=>{
            UpdateSectionVisibility(MenuFor(CurrentRole));
            if(quickTitle.Checked)RefreshSidebarCounts();
        };
        navigation.Controls.Add(adminGroup);Nav("Nastavenia");Nav("Admin zóna");Nav("Používatelia");Nav("Môj účet");
        navigation.Controls.Add(quickTitle);
        quickPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        quickPanel.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        for(int i=0;i<4;i++)quickPanel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        var captions=new[]{quickTotal,quickOverdue,quickSoon,quickUnknown,quickCertificates};
        for(int row=0;row<captions.Length;row++)
        {
            var label=captions[row];label.Dock=DockStyle.Fill;label.TextAlign=ContentAlignment.MiddleLeft;
            var value=row==4?quickCertificateValue:quickValues[row];value.Dock=DockStyle.Fill;value.TextAlign=ContentAlignment.MiddleRight;
            quickPanel.Controls.Add(label,0,row);quickPanel.Controls.Add(value,1,row);
        }
        navigation.Controls.Add(quickPanel);
    }
    static void DrawNavigationIcon(Graphics g,Button b,string name)
    {
        var saved=g.Save();
        try{
            float size=Math.Min(b.Height-8,Math.Max(12,b.Font.Height));
            if(name!="confirm"&&b.BackColor==DesktopThemes.Current.Accent)
            {
                using var marker=new SolidBrush(DesktopThemes.IsClassic?Color.FromArgb(89,233,222):b.ForeColor);
                g.FillRectangle(marker,0,b.Height/5,b.LogicalToDeviceUnits(3),b.Height*3/5);
            }
            g.TranslateTransform(Math.Max(5,(b.Padding.Left-size)/2),(b.Height-size)/2);
            g.ScaleTransform(size/24,size/24);
            g.SmoothingMode=System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            using var p=new Pen(b.ForeColor,1.7f){StartCap=System.Drawing.Drawing2D.LineCap.Round,EndCap=System.Drawing.Drawing2D.LineCap.Round,LineJoin=System.Drawing.Drawing2D.LineJoin.Round};
            void L(float x,float y,float a,float z)=>g.DrawLine(p,x,y,a,z);
            void R(float x,float y,float w,float h)=>g.DrawRectangle(p,x,y,w,h);
            void E(float x,float y,float w,float h)=>g.DrawEllipse(p,x,y,w,h);
            switch(name){
                case "confirm": L(4,12,10,18);L(10,18,21,6);break;
                case "dismiss": L(5,5,19,19);L(5,19,19,5);break;
                case "trash": L(3,5,21,5);L(9,2,15,2);L(9,2,9,5);L(15,2,15,5);L(6,5,7,21);L(18,5,17,21);L(7,21,17,21);L(10,9,10,17);L(14,9,14,17);break;
                case "Dashboard": R(3,3,7,7);R(14,3,7,7);R(3,14,7,7);R(14,14,7,7);break;
                case "Upozornenia": g.DrawArc(p,6,3,12,16,180,180);L(6,11,4,18);L(18,11,20,18);L(4,18,20,18);L(10,21,14,21);break;
                case "Meradlá": R(2,7,20,10);for(int i=5;i<22;i+=4)L(i,7,i,i%8==5?13:10);break;
                case "Etalóny":
                    // Variant C: two precision gauge blocks above a graduated ruler.
                    R(2,18,20,4);
                    L(7,22,7,20);L(12,22,12,19.5f);L(17,22,17,20);
                    R(4,9,5,7);L(4,9,6,7);L(6,7,11,7);L(11,7,11,14);L(11,14,9,16);L(9,9,11,7);
                    R(14,4,5,12);L(14,4,16,2);L(16,2,21,2);L(21,2,21,14);L(21,14,19,16);L(19,4,21,2);
                    break;
                case "Kalibrácie": g.DrawArc(p,3,4,18,18,180,180);L(3,13,3,20);L(21,13,21,20);L(3,20,21,20);L(12,15,17,8);E(10,13,4,4);break;
                case "Externé kalibrácie": R(2,5,12,12);R(14,9,7,8);E(5,16,5,5);E(16,16,5,5);break;
                case "Certifikáty": R(5,2,14,19);L(8,6,16,6);L(8,10,16,10);E(10,13,5,5);break;
                case "Príjem / výdaj": L(3,7,21,7);L(17,3,21,7);L(17,11,21,7);L(21,17,3,17);L(7,13,3,17);L(7,21,3,17);break;
                case "Oddelenia": R(5,3,14,19);for(int y=6;y<18;y+=5){R(8,y,2,2);R(14,y,2,2);}break;
                case "Nastavenia": E(4,4,16,16);E(9,9,6,6);for(int i=0;i<8;i++){double a=i*Math.PI/4;L(12+8*(float)Math.Cos(a),12+8*(float)Math.Sin(a),12+11*(float)Math.Cos(a),12+11*(float)Math.Sin(a));}break;
                case "Admin zóna": g.DrawPolygon(p,new Point[]{new(12,2),new(21,6),new(19,15),new(12,22),new(5,15),new(3,6)});L(8,12,11,15);L(11,15,16,9);break;
                case "Používatelia": E(4,3,7,7);E(14,4,6,6);g.DrawArc(p,1,12,13,13,180,180);g.DrawArc(p,13,12,10,12,180,180);break;
                default: E(3,3,18,18);E(9,6,6,6);g.DrawArc(p,6,13,12,10,180,180);break;
            }
        }finally{g.Restore(saved);}
    }
    void ResizeSidebar(Font font,float factor)
    {
        if(resizingSidebar||shell.ColumnStyles.Count<3)return;
        resizingSidebar=true;
        try{
            var profile=MenuFor(CurrentRole);
            var shown=profile.Modules.Append("Dashboard").Append("Admin zóna").Append("Používatelia").Append("Môj účet").Select(UiLanguage.T);
            int measured=shown.Select(x=>TextRenderer.MeasureText(x,font).Width+66).DefaultIfEmpty(130).Max();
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
                b.Font=b.BackColor==DesktopThemes.Current.Accent?MakeFont(BodyPoints(uiZoom),FontStyle.Bold):font;b.MinimumSize=Size.Empty;
                b.Padding=new Padding(Math.Max(b.Font.Height+b.LogicalToDeviceUnits(18),(int)(38*factor*dpi/96f)),0,2,0);
                b.Margin=new Padding(0,0,0,Math.Max(2,(int)(3*factor)));
                b.Width=inner;b.AutoEllipsis=true;
                b.Height=Math.Max(font.Height+Math.Max(14,(int)(18*factor)),(int)(40*factor));
                sidebarTips.SetToolTip(b,b.Text);
            }
            var small=MakeFont(BodyPoints(uiZoom)*0.85f,FontStyle.Bold);
            adminGroup.Font=small;
            adminGroup.MaximumSize=new Size(inner,0);
            adminGroup.Margin=new Padding(2,Math.Max(5,(int)(10*factor)),0,Math.Max(3,(int)(4*factor)));
            foreach(var toggle in new[]{workGroup,quickTitle})
            {
                toggle.Font=small;
                toggle.Margin=new Padding(0,adminGroup.Margin.Top/2,0,2);
                toggle.Padding=new Padding(2,0,small.Height+8,0);
                toggle.Size=new Size(inner,small.Height+toggle.LogicalToDeviceUnits(12));
                toggle.BackColor=toggle.FlatAppearance.CheckedBackColor=navigation.BackColor;
                toggle.ForeColor=NavigationCaption;
                toggle.FlatAppearance.MouseOverBackColor=NavigationHover;
                toggle.FlatAppearance.MouseDownBackColor=NavigationHover;
                sidebarTips.SetToolTip(toggle,toggle.Text);
            }
            quickPanel.Font=font;quickPanel.Padding=new Padding(Math.Max(4,(int)(7*factor)));
            quickPanel.MinimumSize=new Size(inner,0);quickPanel.MaximumSize=new Size(inner,0);quickPanel.Width=inner;
            var captionFont=MakeFont(BodyPoints(uiZoom)*0.9f);
            var countFont=MakeFont(BodyPoints(uiZoom)*1.12f,FontStyle.Bold);
            var valueWidth=Math.Min(Math.Max(TextRenderer.MeasureText("99999",countFont).Width+4,30),Math.Max(30,inner/2));
            foreach(var label in new[]{quickTotal,quickOverdue,quickSoon,quickUnknown,quickCertificates})
            {
                label.Font=captionFont;label.MaximumSize=new Size(Math.Max(20,inner-quickPanel.Padding.Horizontal-valueWidth-8),0);
                label.Margin=new Padding(0,5,4,5);
            }
            foreach(var value in quickValues.Append(quickCertificateValue))
            {
                value.Font=countFont;value.MinimumSize=Size.Empty;value.MaximumSize=Size.Empty;
                value.Margin=new Padding(0,4,0,4);
            }
            navigation.ResumeLayout(true);
        }finally{resizingSidebar=false;}
    }
    void UpdateSectionVisibility(MenuProfile profile)
    {
        bool hasModules=false;
        navigation.SuspendLayout();
        try{
            foreach(var (key,button) in navButtons)
            {
                bool module=workModules.Contains(key);
                bool allowed=(key!="Externé kalibrácie"||IsAdmin)&&CanOpen(key)&&(key is "Dashboard" or "Admin zóna" or "Používatelia" or "Môj účet"||profile.Modules.Contains(key));
                hasModules|=module&&allowed;
                button.Visible=allowed&&(!module||workGroup.Checked);
            }
            workGroup.Visible=hasModules;
            quickTitle.Visible=profile.QuickSummary;
            quickPanel.Visible=profile.QuickSummary&&quickTitle.Checked;
        }finally{navigation.ResumeLayout(true);}
    }

    void RefreshSidebar()
    {
        var profile=MenuFor(CurrentRole);
        foreach(var (key,b) in navButtons)
        {
            bool selected=key==page||(key=="Admin zóna"&&page is "Editor menu" or "Editor dashboardu" or "Databáza" or "Audit trail" or "Import / Export" or "Interná kalibrácia DEV" or "Legislatíva a súlad");
            selected=selected||(key=="Nastavenia"&&page=="Nastavenia upozornení");
            b.BackColor=selected?DesktopThemes.Current.Accent:NavigationBase;
            b.ForeColor=selected||DesktopThemes.IsClassic?Color.White:DesktopThemes.Current.Text;
            b.FlatAppearance.MouseOverBackColor=selected?b.BackColor:NavigationHover;
            b.FlatAppearance.MouseDownBackColor=b.FlatAppearance.MouseOverBackColor;
        }
        navigation.BackColor=adminGroup.BackColor=NavigationBase;
        adminGroup.ForeColor=NavigationCaption;
        UpdateSectionVisibility(profile);
        ResizeSidebar(BodyFont,uiZoom/100f);
        RefreshSidebarCounts();
    }
    void StartSidebarTimer()
    {
        sidebarTimer.Tick+=async(s,e)=>{
            if(!busy&&!mirrorWorking)RefreshSidebarCounts();
#if !VCK_DEMO
            if(!testMode&&IsAdmin&&!string.IsNullOrWhiteSpace(syncFolder)){
                try{await TryAutoPublish();}
                catch(Exception ex){backupStatus="Zálohovanie zlyhalo ("+ex.GetType().Name+"). Skontrolujte spoločný priečinok a oprávnenia.";}
            }
#endif
        };
        sidebarTimer.Start();
    }
    void RefreshSidebarCounts()
    {
        if(!quickTitle.Checked||!MenuFor(CurrentRole).QuickSummary)return;
#if VCK_DEMO

#else
        if(testMode||!File.Exists(Database)){SetSidebarCounts(null,null,null,null);return;}
#endif
        try{
            using var terms=Terms();
            var active=terms.AsEnumerable().Where(r=>Convert.ToString(r["Metrologický stav"])!="retired").ToArray();
            using var alerts=AlertData(terms,DateOnly.FromDateTime(DateTime.Today),alertWeeks);
#if VCK_DEMO
            int? certificates=terms.AsEnumerable().Count(HasCertificate);
#else
            int? certificates=null;
            if(CanOpen("Certifikáty")){
                certificates=0;
                if(AttachmentTableExists()){
                    using var certs=Query("SELECT count(*) FROM local_attachment a JOIN instrument i ON i.id=a.instrument_id WHERE a.kind='certificate' AND "+Scope);
                    certificates=Convert.ToInt32(certs.Rows[0][0]);
                }
            }
#endif
            SetSidebarCounts(active.Length,alerts.AsEnumerable().Count(r=>r.Field<string>("Upozornenie")=="Po termíne"),alerts.AsEnumerable().Count(r=>r.Field<string>("Upozornenie")=="Končí kalibrácia"),alerts.AsEnumerable().Count(r=>r.Field<string>("Upozornenie")=="Neurčený termín"),certificates);
        }catch{SetSidebarCounts(null,null,null,null);}
    }
    void SetSidebarCounts(int? total,int? overdue,int? soon,int? unknown,int? certificates=null)
    {
        string N(int? x)=>x?.ToString()??"—";
        quickTotal.Text="Nevyradené";
        quickOverdue.Text="Po termíne";
        quickSoon.Text="Do "+alertWeeks+" týž.";
        quickUnknown.Text="Bez termínu";
        quickCertificates.Text="Certifikáty";quickCertificateValue.Text=N(certificates);
        quickValues[0].Text=N(total);quickValues[1].Text=N(overdue);quickValues[2].Text=N(soon);quickValues[3].Text=N(unknown);
        var p=DesktopThemes.Current;
        quickPanel.BackColor=p.Side;
        foreach(Control item in quickPanel.Controls){
            item.BackColor=quickPanel.BackColor;
            item.ForeColor=p.Text;
        }
        if(overdue>0)quickOverdue.ForeColor=quickValues[1].ForeColor=DesktopThemes.Fore(AlertRed);
        if(soon>0)quickSoon.ForeColor=quickValues[2].ForeColor=DesktopThemes.Fore(AlertRed);
    }
    void AdminPage(TableLayoutPanel stack)
    {
        RequireAdmin();Put(stack,Note("Správa aplikácie • Lokálne účty DEV. Centrálne serverové oprávnenia zatiaľ nie sú zavedené."));
        Put(stack,SettingsTile("Používatelia","Účty, roly, oddelenia a heslá.",("Správa používateľov","Používatelia")));
#if !VCK_DEMO
        Put(stack,TotalDeleteAction());
#endif
#if !VCK_DEMO
        Put(stack,SettingsTile("Bezpečnosť a diagnostika","Lokálny audit iba na čítanie, kontrola integrity a export reportu.",("Security & System Audit Center","Security Audit")));
        if(CanReviewCalibration())Put(stack,SettingsTile("Interná kalibrácia (DEV)","Odborný náhľad – posuvné meradlá a mikrometre.",("Calibration Engine","Interná kalibrácia DEV")));
        Put(stack,SettingsTile("Archív na 10 rokov","Databázové kópie vrátane meradiel, histórie a príloh.",("Otvoriť archív", "Archív")));
        Put(stack,SettingsTile("Legislatíva a súlad","Register požiadaviek a dôkazov.",("Otvoriť register","Legislatíva a súlad")));
#endif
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
        if(!RestrictMenu("quality",all).Modules.SequenceEqual(new[]{"Etalóny"})||RestrictMenu("quality",all).QuickSummary)throw new InvalidOperationException("Quality profile received operational menu.");
        var copy=JsonSerializer.Deserialize<MenuProfile>(JsonSerializer.Serialize(all));
        if(copy==null||!copy.Modules.SequenceEqual(all.Modules)||!copy.QuickSummary)throw new InvalidOperationException("Menu persistence regression.");
        Navigate("Editor menu");
        SaveMenuProfile("admin",new([],false));
        Application.DoEvents();
        if(!navButtons["Dashboard"].Visible||!navButtons["Admin zóna"].Visible||navButtons["Meradlá"].Visible||navButtons["Nastavenia"].Visible||quickPanel.Visible)throw new InvalidOperationException("Admin menu visibility regression.");
#if !VCK_DEMO
        Navigate("Admin zóna");Application.DoEvents();
        if(surface.Controls.Find("TotalDeleteButton",true).Length!=1)throw new InvalidOperationException("Total Delete must remain accessible with optional menu hidden.");
#endif
        workGroup.Checked=false;
        quickTitle.Checked=false;
        workGroup.Checked=true;
        quickTitle.Checked=true;
        if(navButtons["Meradlá"].Visible||quickPanel.Visible)throw new InvalidOperationException("Toggle bypassed profile.");
        SaveMenuProfile("admin",DefaultMenu("admin"));
        Application.DoEvents();
        if(!navButtons["Meradlá"].Visible||!quickPanel.Visible)throw new InvalidOperationException("Menu defaults restore regression.");
        workGroup.Checked=false;
        RefreshSidebar();
        if(navButtons["Meradlá"].Visible||!quickPanel.Visible||!navButtons["Admin zóna"].Visible||!navButtons["Dashboard"].Visible)
            throw new InvalidOperationException("Module collapse regression.");
        quickTitle.Checked=false;
        workGroup.Checked=true;
        if(!navButtons["Meradlá"].Visible||quickPanel.Visible)throw new InvalidOperationException("Independent sections regression.");
        quickTitle.Checked=true;
        if(!quickPanel.Visible)throw new InvalidOperationException("Summary expansion regression.");
    }
}
