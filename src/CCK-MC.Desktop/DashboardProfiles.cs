using System.Text.Json;
namespace CckMc.Desktop;
internal sealed partial class MainWindow
{
    sealed record DashboardProfile(bool Alerts,bool AlertList,bool Summary,bool Actions,bool Departments);
    static readonly string[] DashboardRoles=["admin","workshop","department","quality"];
    static readonly string[] DashboardRoleNames=["Administrátor","Dielňa","Oddelenie","Manažér kvality"];
    readonly Dictionary<string,DashboardProfile> dashboardProfiles=new(StringComparer.Ordinal);
    string DashboardProfilePath=>Path.Combine(root,"dashboard-profiles.json");
    static DashboardProfile DefaultDashboard(string role)=>role switch{
        "admin" or "workshop"=>new(true,true,true,false,false),
        "department"=>new(true,true,true,false,false),
        _=>new(false,false,false,false,false)};
    static DashboardProfile RestrictDashboard(string role,DashboardProfile requested)=>role switch{
        "admin" or "workshop"=>requested with{AlertList=requested.Alerts&&requested.AlertList},
        "department"=>requested with{AlertList=requested.Alerts&&requested.AlertList,Actions=false,Departments=false},
        _=>new(false,false,false,false,false)};
    DashboardProfile DashboardProfileFor(string role)=>RestrictDashboard(role,dashboardProfiles.TryGetValue(role,out var p)?p:DefaultDashboard(role));
    void LoadDashboardProfiles()
    {
        try{
            if(!File.Exists(DashboardProfilePath))return;
            var saved=JsonSerializer.Deserialize<Dictionary<string,DashboardProfile>>(File.ReadAllText(DashboardProfilePath));
            if(saved==null)return;
            foreach(var role in DashboardRoles)if(saved.TryGetValue(role,out var p)&&p!=null)dashboardProfiles[role]=RestrictDashboard(role,p);
        }catch{state.Text="Nastavenia dashboardu sa nedajú načítať; používajú sa predvolené hodnoty.";}
    }
    void SaveDashboardProfile(string role,DashboardProfile profile)
    {
        if(!DashboardRoles.Contains(role))throw new InvalidDataException("Neznáma rola.");
        var copy=DashboardRoles.ToDictionary(r=>r,r=>DashboardProfileFor(r));
        copy[role]=RestrictDashboard(role,profile);
        if(!testMode)AtomicText(DashboardProfilePath,JsonSerializer.Serialize(copy));
        foreach(var (r,p) in copy)dashboardProfiles[r]=p;
    }
    void DashboardEditor(TableLayoutPanel stack)
    {
        Put(stack,ActionButton("Späť do nastavení",()=>{Navigate("Nastavenia");return Task.CompletedTask;}));
        Put(stack,Note("Vyberte rolu a bloky, ktoré sa majú zobrazovať na jej úvodnej obrazovke. Nastavenie viditeľnosti nemení prístupové práva."));
        Put(stack,Note("DEV: aktuálne je používaný lokálny profil Administrátor bez prihlásenia. Ostatné profily sú pripravené pre budúce autentifikované účty. Oddelenie smie vidieť iba vlastné údaje; manažér kvality má správu účtov, nie automatický prístup k evidencii."));
        var role=new ComboBox{DropDownStyle=ComboBoxStyle.DropDownList};
        role.Items.AddRange(DashboardRoleNames.Cast<object>().ToArray());role.SelectedIndex=0;
        Put(stack,new Label{Text="Používateľská rola",AutoSize=true});Put(stack,role);
        CheckBox Item(string text){var box=new CheckBox{Text=text,AutoSize=true,Margin=new Padding(0,6,0,6)};Put(stack,box);return box;}
        var warnings=Item("Dôležité upozornenia (po termíne a končiace)");
        var list=Item("Zoznam najbližších kritických meradiel");
        var summary=Item("Základné počty a stav termínov");
        var actions=Item("Rýchle akcie – nové meradlo, kalibrácia, príloha");
        var departments=Item("Prehľad meradiel podľa všetkých oddelení");
        var checkboxes=new[]{warnings,list,summary,actions,departments};
        var description=Note("");Put(stack,description);
        string Key()=>DashboardRoles[Math.Max(0,role.SelectedIndex)];
        void Set(DashboardProfile profile)
        {
            var key=Key();var p=RestrictDashboard(key,profile);bool operational=key!="quality",write=key is "admin" or "workshop";
            warnings.Enabled=summary.Enabled=operational;
            warnings.Checked=p.Alerts;list.Checked=p.AlertList;summary.Checked=p.Summary;actions.Checked=p.Actions;departments.Checked=p.Departments;
            list.Enabled=operational&&warnings.Checked;actions.Enabled=departments.Enabled=write;
            description.Text=key switch{"department"=>"Iba čítanie vlastného oddelenia po zavedení účtov.","quality"=>"Správa účtov podľa R-24. Prevádzkové údaje nie sú automaticky povolené.",_=>"Profil pre pracovníkov s prístupom k celej evidencii."};
        }
        role.SelectedIndexChanged+=(s,e)=>Set(DashboardProfileFor(Key()));
        warnings.CheckedChanged+=(s,e)=>{list.Enabled=warnings.Enabled&&warnings.Checked;if(!warnings.Checked)list.Checked=false;};
        Set(DashboardProfileFor(Key()));
        Put(stack,ActionButton("Uložiť profil dashboardu",()=>{
            SaveDashboardProfile(Key(),new(warnings.Checked,list.Checked,summary.Checked,actions.Checked,departments.Checked));
            state.Text="Profil dashboardu uložený – "+role.Text;return Task.CompletedTask;
        }));
        Put(stack,ActionButton("Obnoviť predvolené hodnoty",()=>{Set(DefaultDashboard(Key()));return Task.CompletedTask;}));
        Put(stack,ActionButton("Otvoriť aktuálny dashboard",()=>{Navigate("Dashboard");return Task.CompletedTask;}));
    }
    static void VerifyDashboardProfiles()
    {
        var all=new DashboardProfile(true,true,true,true,true);
        var dept=RestrictDashboard("department",all);
        if(dept.Actions||dept.Departments||!dept.Alerts)throw new InvalidOperationException("Department layout exceeded role.");
        if(RestrictDashboard("quality",all)!=DefaultDashboard("quality"))throw new InvalidOperationException("Quality role received operational layout.");
        if(RestrictDashboard("admin",all with{Alerts=false}).AlertList)throw new InvalidOperationException("Orphan alert list.");
        var defaults=DefaultDashboard("admin");
        if(defaults.Actions||defaults.Departments||!defaults.Alerts)throw new InvalidOperationException("Dashboard default not compact.");
        if(JsonSerializer.Deserialize<DashboardProfile>(JsonSerializer.Serialize(all))!=all)throw new InvalidOperationException("Dashboard profile serialization.");
    }
}
