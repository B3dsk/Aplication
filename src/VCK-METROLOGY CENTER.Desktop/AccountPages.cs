using System.Data;
using Microsoft.Data.Sqlite;
namespace CckMc.Desktop;
internal sealed partial class MainWindow
{
    readonly AppUser currentUser;
    static CentralAccounts? central;
    void AccountWrite(Action local,string action,string name,string? role=null,string? department=null,bool? active=null,string? password=null,string? oldPassword=null)
    {
        if(sharedUsers!=null){sharedUsers.Write(action,name,role,department,active,password);return;}
        if(central!=null){central.Write(action,name,role,department,active,password,oldPassword);return;}
        if(DiscoverAccounts()!=null)throw new InvalidOperationException("V priečinku sú spoločné účty. Reštartujte aplikáciu.");
        local();
        PublishAfterChange();
    }
    string CurrentRole=>currentUser.Role;
    bool IsAdmin=>CurrentRole=="admin";
    bool IsMasterAdmin=>IsAdmin&&(sharedUsers==null||sharedUsers.HasAdmin);
    bool CanEditSharedAccounts=>sharedUsers==null||IsMasterAdmin;
    bool CanWrite=>CurrentRole is "admin" or "workshop";
    bool CanManage=>CurrentRole is "admin" or "quality";
    AccountStore Accounts=>new(AccountStore.DefaultPath);
    static string RoleName(string role)=>role switch{"admin"=>"Administrátor","workshop"=>"Dielňa","department"=>"Oddelenie","quality"=>"Manažér kvality",_=>"Neznáma rola"};
    static bool AllowedPage(string role,string target)=>target switch{
        "Dashboard" or "Môj účet" or "Jazyk aplikácie" or "Nastavenia"=>true,
        "Etalóny"=>role is "admin" or "workshop" or "department" or "quality",
        "Používatelia"=>role is "admin" or "quality",
        "Archív" or "Legislatíva a súlad" or "Security Audit" or "Interná kalibrácia DEV" or "Admin zóna" or "Databáza" or "Nastavenia upozornení" or "Editor menu" or "Editor dashboardu" or "Audit trail" or "Import / Export"=>role=="admin",
        "Príjem / výdaj" or "Oddelenia"=>role is "admin" or "workshop",
        "Meradlá" or "Kalibrácie" or "Certifikáty" or "Upozornenia"=>role is "admin" or "workshop" or "department",
        _=>false};
    bool CanOpen(string target)=>AllowedPage(CurrentRole,target);
    void RequireAdmin(){if(!IsAdmin)throw new UnauthorizedAccessException("Táto funkcia je iba pre administrátora.");}
    void RequireWrite(){if(!CanWrite)throw new UnauthorizedAccessException("Účet má iba prístup na čítanie.");}
    void RequireManager(){if(!CanManage)throw new UnauthorizedAccessException("Správa používateľov nie je povolená.");}
    const string Scope="($all=1 OR i.department_id IN (SELECT id FROM department WHERE name=$department))";
    void BindScope(SqliteCommand cmd){cmd.Parameters.AddWithValue("$all",CanWrite?1:0);cmd.Parameters.AddWithValue("$department",CurrentRole=="department"?currentUser.Department:"");}
#if !VCK_DEMO
    static bool remapRequested;
    internal static AppUser? SignIn()
    {
        var address=Environment.GetEnvironmentVariable("VCK_ACCOUNTS_URL");
        if(!string.IsNullOrWhiteSpace(address))return SignInCore();
        bool force=false;
        while(true){
            remapRequested=false;
            try{if(!FindLibraryOnStartup(force))return null;}
            catch(Exception ex){
                if(MessageBox.Show("Mapovanie SharePoint: "+ex.Message+"\nVybrať priečinok znova?","VCK • SharePoint",MessageBoxButtons.RetryCancel,MessageBoxIcon.Warning)!=DialogResult.Retry)return null;
                force=true;continue;
            }
            var user=SignInCore();
            if(!remapRequested)return user;
            force=true;
        }
    }
    static AppUser? SignInCore()
    {
        var address=Environment.GetEnvironmentVariable("VCK_ACCOUNTS_URL");
        if(!string.IsNullOrWhiteSpace(address)){
            try{
                central=new CentralAccounts(address.Trim());
                return central.Login();
            }catch(Exception ex){UiLanguage.Message("Centrálne účty: "+ex.Message);return null;}
        }
        try{
            if(DiscoverAccounts() is { } folder)return LoginFolder(folder);
        }catch(Exception ex){remapRequested=MessageBox.Show("Kontrola spoločných účtov zlyhala: "+ex.Message+"\nZmeniť mapovanie?","VCK • SharePoint",MessageBoxButtons.YesNo,MessageBoxIcon.Warning)==DialogResult.Yes;return null;}
        var store=new AccountStore(AccountStore.DefaultPath);
        if(!File.Exists(AccountStore.DefaultPath)){
            try{store.Bootstrap("admin","admin",initialDev:true);}
            catch(Exception ex){UiLanguage.Message("Účty sa nepodarilo načítať: "+ex.Message,"VCK-METROLOGY CENTER",MessageBoxButtons.OK,MessageBoxIcon.Error);return null;}
        }
        using var login=new LoginWindow();
        login.AllowMapping();
        var resumed=StartAccounts(store,login);
        if(resumed!=null)return resumed;
        int attempts=0;
        while(true){
            var result=login.ShowDialog();
            if(result==DialogResult.Abort){remapRequested=true;return null;}
            if(result==DialogResult.Retry){
                login.ResetSecret();
                resumed=StartAccounts(store,login);
                if(resumed!=null)return resumed;
                continue;
            }
            if(result!=DialogResult.OK)return null;
            try{
                var name=login.Username;
                var link=store.Current(name)?.Role=="admin"?null:Pairing();
                AccountStore.Ticket? ticket=null;
                var user=link is {Publisher:false}
                    ?store.LoginReader(link,name,login.Password,login.Remember,out ticket)
                    :store.Authenticate(name,login.Password);
                if(user!=null)
                {
                    ForgetLogin();
                    if(ticket!=null)
                    {
                        try{AtomicText(SessionFile,AccountStore.ProtectTicket(ticket));}
                        catch(Exception){UiLanguage.Message("Prihlásenie platí iba do zatvorenia aplikácie.");}
                    }
                    return user;
                }
                UiLanguage.Message("Nesprávne meno, heslo alebo neaktívny účet.","VCK-METROLOGY CENTER",MessageBoxButtons.OK,MessageBoxIcon.Warning);
                if(++attempts>=5)return null;
            }catch(Exception ex){
                UiLanguage.Message("Účty sa nepodarilo načítať. Skontrolujte OneDrive a prihláste sa znova.\n"+ex.Message,
                    "VCK-METROLOGY CENTER",MessageBoxButtons.OK,MessageBoxIcon.Error);
            }
            login.ResetSecret();login.DialogResult=DialogResult.None;
        }
    }
#endif
    string[] AccountDepartments()
    {
        RequireManager();if(!File.Exists(Database))return [];
        using var db=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=Database,Mode=SqliteOpenMode.ReadOnly,Pooling=false}.ToString());db.Open();
        using var cmd=db.CreateCommand();cmd.CommandText="SELECT name FROM department ORDER BY name";using var r=cmd.ExecuteReader();var list=new List<string>();while(r.Read())list.Add(r.GetString(0));return list.ToArray();
    }
    void UsersPage(TableLayoutPanel stack)
    {
        RequireManager();
        if(IsAdmin)Put(stack,TotalDeleteAction());
        if(testMode)return;
        var link=central==null&&sharedUsers==null?Pairing():null;
        if(sharedUsers!=null){
            Put(stack,Note("SharePoint • Central_Accounts • kontrola každých 15 sekúnd"));
            if(!IsAdmin){Put(stack,Note("Používateľov spravuje spoločný administrátor."));return;}
            Put(stack,ActionButton("Obnoviť účty",()=>{Navigate("Používatelia");return Task.CompletedTask;}));
        }
        else if(central==null)FolderOptions(stack,link);
        else{
            Put(stack,Note("Centrálne účty • "+central.Host));
            if(!IsAdmin){Put(stack,Note("Spoločné účty spravuje administrátor."));return;}
            Put(stack,ActionButton("Obnoviť účty",()=>{Navigate("Používatelia");return Task.CompletedTask;}));
        }
        AppUser[] users;
        ComboBox? selected=null;
        Button? editButton=null,resetButton=null,deleteButton=null;
        if(link is {Publisher:false}){
            try{users=Accounts.SharedList(link);}
            catch(Exception ex){Put(stack,Note("Účty nedostupné. Skontrolujte synchronizáciu priečinka. "+ex.Message));return;}
        }else{
            users=sharedUsers?.List()??central?.List()??Accounts.List(currentUser.Name);
            if(sharedUsers?.Conflicts is {Length:>0} conflicts)
                Put(stack,Note("Zablokované pre konflikt: "+string.Join(", ",conflicts)+". Pri zhodnom mene odstráňte konfliktný účet a vytvorte ho znova. Pri zhodnom oddelení deaktivujte jeden účet."));
            if(CanEditSharedAccounts){
            selected=new ComboBox{DropDownStyle=ComboBoxStyle.DropDownList,Width=250};selected.Items.AddRange(users.Select(u=>(object)u.Name).ToArray());if(selected.Items.Count>0)selected.SelectedIndex=0;
            if(sharedUsers!=null)accountSelection=selected;
            AppUser Pick()=>users.FirstOrDefault(u=>u.Name==selected.Text)??throw new InvalidOperationException("Vyberte používateľa.");
            var bar=new FlowLayoutPanel{AutoSize=true,WrapContents=true};
            bar.Controls.Add(ActionButton("+ Pridať používateľa",()=>{CreateUser();return Task.CompletedTask;}));
            editButton=ActionButton("Upraviť / deaktivovať",()=>{EditUser(Pick());return Task.CompletedTask;});bar.Controls.Add(editButton);
            resetButton=ActionButton("Reset hesla",()=>{ResetUser(Pick());return Task.CompletedTask;});bar.Controls.Add(resetButton);
            if(IsAdmin){deleteButton=ActionButton("Odstrániť deaktivovaný účet",()=>{
                var user=Pick();
                if(user.Active||string.Equals(user.Name,"admin",StringComparison.OrdinalIgnoreCase))throw new InvalidOperationException("Najprv deaktivujte účet. Master účet nemožno odstrániť.");
                if(MessageBox.Show(this,"Odstrániť účet "+user.Name+"? História auditu zostane zachovaná.","VCK-MC",MessageBoxButtons.YesNo,MessageBoxIcon.Warning)==DialogResult.Yes){
                    AccountWrite(()=>Accounts.DeleteInactive(currentUser.Name,user.Name),"delete",user.Name);Navigate("Používatelia");
                }
                return Task.CompletedTask;
            });bar.Controls.Add(deleteButton);}
            Put(stack,Note("Vyberte používateľa priamo v tabuľke alebo v zozname. Master účet sa mení v Môj účet."));
            Put(stack,selected);Put(stack,bar);
            }else Put(stack,Note("Administrátor – prehľad účtov iba na čítanie. Zmeny podpisuje hlavný správca admin."));
        }
        var table=new DataTable();foreach(var c in new[]{"Používateľ","Rola","Oddelenie","Stav"})table.Columns.Add(c);
        foreach(var u in users)table.Rows.Add(u.Name,u.Role=="admin"&&string.Equals(u.Name,"admin",StringComparison.OrdinalIgnoreCase)?"Master administrátor":RoleName(u.Role),u.Department,u.Active?"Aktívny":"Deaktivovaný");
        var view=AddReadGrid(stack,table);
        if(selected!=null){
            void UpdateActions(){
                var user=users.FirstOrDefault(u=>u.Name==selected.SelectedItem as string);
                var allowed=user!=null&&!(user.Role=="admin"&&(sharedUsers==null||string.Equals(user.Name,"admin",StringComparison.OrdinalIgnoreCase)))&&user.Name!=currentUser.Name;
                if(editButton!=null)editButton.Enabled=allowed;
                if(resetButton!=null)resetButton.Enabled=allowed;
                if(deleteButton!=null)deleteButton.Enabled=allowed&&user is {Active:false};
            }
            BindAccountSelection(view,selected,UpdateActions);
        }
    }

    // One selection for both controls, keyed by account name rather than row index.
    static void BindAccountSelection(DataGridView view,ComboBox combo,Action changed)
    {
        view.SelectionMode=DataGridViewSelectionMode.FullRowSelect;
        view.MultiSelect=false;
        bool updating=false;
        string? RowName(DataGridViewRow? row)=>row?.DataBoundItem is DataRowView item?item.Row.Field<string>("Používateľ"):null;
        void FromGrid(){
            if(updating||view.IsDisposed||combo.IsDisposed)return;
            updating=true;
            try{
                var name=RowName(view.CurrentRow);
                combo.SelectedIndex=name==null?-1:combo.Items.IndexOf(name);
                changed();
            }finally{updating=false;}
        }
        void FromCombo(){
            if(updating||view.IsDisposed||combo.IsDisposed)return;
            updating=true;
            try{
                var name=combo.SelectedItem as string;
                var row=view.Rows.Cast<DataGridViewRow>().FirstOrDefault(r=>name!=null&&RowName(r)==name);
                view.ClearSelection();
                if(row!=null){
                    var cell=row.Cells.Cast<DataGridViewCell>().FirstOrDefault(c=>c.Visible);
                    if(cell!=null)view.CurrentCell=cell;
                    row.Selected=true;
                }else view.CurrentCell=null;
                changed();
            }finally{updating=false;}
        }
        view.CurrentCellChanged+=(_,_)=>FromGrid();
        view.DataBindingComplete+=(_,_)=>FromCombo();
        combo.SelectedIndexChanged+=(_,_)=>FromCombo();
        FromCombo();
    }

    static void VerifyAccountSelection()
    {
        using var form=new Form();
        using var table=new DataTable();table.Columns.Add("Používateľ");table.Rows.Add("admin");table.Rows.Add("Example");
        using var view=new DataGridView{DataSource=table,AllowUserToAddRows=false,Dock=DockStyle.Fill};
        using var combo=new ComboBox{Dock=DockStyle.Top,DropDownStyle=ComboBoxStyle.DropDownList};
        combo.Items.AddRange(["admin","Example"]);combo.SelectedIndex=0;
        form.Controls.Add(view);form.Controls.Add(combo);form.Show();Application.DoEvents();
        BindAccountSelection(view,combo,()=>{});
        view.CurrentCell=view.Rows[1].Cells[0];
        if((string?)combo.SelectedItem!="Example")throw new InvalidOperationException("Account grid selection regression");
        combo.SelectedIndex=0;
        if(view.CurrentRow?.Index!=0)throw new InvalidOperationException("Account combo selection regression");
        form.Close();
    }
    bool ConfirmNamedAdminUpgrade()=>MessageBox.Show(this,"Potvrdzujete, že všetky pracovné PC majú Build 003 alebo novší? Staršie verzie nedokážu načítať nový typ spoločného účtu.","VCK-MC • administrátori",MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)==DialogResult.Yes;
    void CreateUser()
    {
        RequireManager();if(!CanEditSharedAccounts)throw new UnauthorizedAccessException("Vyžaduje sa hlavný správca.");using var f=new EntryDialog("Pridať používateľa",uiZoom);
        f.TextField("name","Meno účtu *");f.Choice("role","Rola *",sharedUsers!=null&&IsMasterAdmin?new[]{"Dielňa","Oddelenie","Manažér kvality","Administrátor"}:new[]{"Dielňa","Oddelenie","Manažér kvality"});
        if(sharedUsers!=null&&IsMasterAdmin)f.ReadField("upgrade","Administrátori","Pred pridaním správcu aktualizujte všetky PC na Build 003 alebo novší. Staršie verzie nové účty odmietnu.");
        f.Choice("dept","Oddelenie (povinné pre Basic user)",new[]{""}.Concat(AccountDepartments()));
        f.PasswordField("password",$"Heslo ({AccountStore.PasswordMinimum}–{AccountStore.PasswordMaximum} znakov) *");f.PasswordField("confirm","Zopakujte heslo *");
        while(f.ShowDialog(this)==DialogResult.OK){
            try{
                var role=f.Value("role") switch{"Dielňa"=>"workshop","Oddelenie"=>"department","Administrátor" when sharedUsers!=null&&IsMasterAdmin=>"admin",_=>"quality"};var dept=f.Value("dept");
                if(role=="department"&&!AccountDepartments().Contains(dept))throw new InvalidDataException("Vyberte existujúce oddelenie.");
                var pass=f.Secret("password");if(pass!=f.Secret("confirm"))throw new InvalidDataException("Heslá sa nezhodujú.");
                if(role=="admin"&&!ConfirmNamedAdminUpgrade())return;
                AccountWrite(()=>Accounts.Create(currentUser.Name,new(f.Value("name"),role,dept,true),pass),"create",f.Value("name"),role,dept,password:pass);Navigate("Používatelia");return;
            }catch(Exception ex){UiLanguage.Message(this,ex.Message,"VCK-METROLOGY CENTER",MessageBoxButtons.OK,MessageBoxIcon.Warning);f.DialogResult=DialogResult.None;}
        }
    }
    void EditUser(AppUser user)
    {
        RequireManager();if(!CanEditSharedAccounts||user.Name==currentUser.Name||(user.Role=="admin"&&(sharedUsers==null||string.Equals(user.Name,"admin",StringComparison.OrdinalIgnoreCase))))throw new InvalidOperationException("Tento účet tu nemožno upraviť.");
        using var f=new EntryDialog("Upraviť používateľa",uiZoom);f.ReadField("name","Meno",user.Name);
        bool changeRole=sharedUsers!=null&&IsMasterAdmin;
        if(changeRole){f.Choice("role","Rola *",new[]{"Dielňa","Oddelenie","Manažér kvality","Administrátor"},RoleName(user.Role));f.ReadField("upgrade","Zmena roly","Pred priradením roly Administrátor aktualizujte všetky PC na Build 003 alebo novší.");}
        else f.ReadField("role","Rola",RoleName(user.Role));
        if(changeRole||user.Role=="department")f.Choice("dept","Oddelenie (povinné pre Basic user)",new[]{""}.Concat(AccountDepartments()),user.Department);
        f.Choice("status","Stav",["Aktívny","Deaktivovaný"],user.Active?"Aktívny":"Deaktivovaný");
        while(f.ShowDialog(this)==DialogResult.OK){
            try{var role=changeRole?f.Value("role") switch{"Dielňa"=>"workshop","Oddelenie"=>"department","Manažér kvality"=>"quality","Administrátor"=>"admin",_=>throw new InvalidDataException("Vyberte rolu.")}:user.Role;var dept=role=="department"?f.Value("dept"):"";bool active=f.Value("status")=="Aktívny";
                if(role=="department"&&!AccountDepartments().Contains(dept))throw new InvalidDataException("Vyberte existujúce oddelenie.");
                if(role=="admin"&&user.Role!="admin"&&!ConfirmNamedAdminUpgrade())return;
                AccountWrite(()=>Accounts.Update(currentUser.Name,user.Name,dept,active),"update",user.Name,role:changeRole?role:null,department:dept,active:active);Navigate("Používatelia");return;
            }catch(Exception ex){UiLanguage.Message(this,ex.Message,"VCK-METROLOGY CENTER",MessageBoxButtons.OK,MessageBoxIcon.Warning);f.DialogResult=DialogResult.None;}
        }
    }
    void ResetUser(AppUser user)
    {
        RequireManager();if(!CanEditSharedAccounts)throw new UnauthorizedAccessException("Vyžaduje sa hlavný správca.");using var f=new EntryDialog("Reset hesla",uiZoom);f.ReadField("name","Účet",user.Name);
        f.PasswordField("password",$"Nové heslo ({AccountStore.PasswordMinimum}–{AccountStore.PasswordMaximum} znakov) *");f.PasswordField("confirm","Zopakujte heslo *");
        if(f.ShowDialog(this)!=DialogResult.OK)return;
        var pass=f.Secret("password");if(pass!=f.Secret("confirm"))throw new InvalidDataException("Heslá sa nezhodujú.");
        AccountWrite(()=>Accounts.Reset(currentUser.Name,user.Name,pass),"reset",user.Name,password:pass);state.Text="Heslo bolo zmenené.";
    }
    void MyAccountPage(TableLayoutPanel stack)
    {
        Put(stack,Note(currentUser.Name+" • "+RoleName(CurrentRole)+(CurrentRole=="department"?" • "+currentUser.Department:"")));
        Put(stack,ActionButton("Nastavenia",()=>{Navigate("Nastavenia");return Task.CompletedTask;}));
        if(sharedUsers!=null&&IsMasterAdmin)
            Put(stack,ActionButton("Zmeniť heslo spoločného admina",()=>{
                using var f=new EntryDialog("Zmena spoločného hesla admin",uiZoom);
                f.PasswordField("old","Pôvodné heslo *");
                f.PasswordField("password","Nové heslo (6–29 znakov alebo DEV admin) *");
                f.PasswordField("confirm","Zopakujte heslo *");
                if(f.ShowDialog(this)!=DialogResult.OK)return Task.CompletedTask;
                var pass=f.Secret("password");
                if(pass!=f.Secret("confirm"))throw new InvalidDataException("Heslá sa nezhodujú.");
                var useDefault=pass==AccountStore.FolderAccounts.DevDefaultAdminPassword;
                if(useDefault&&!ConfirmDevDefault(this))return Task.CompletedTask;
                sharedUsers.ChangeAdminPassword(f.Secret("old"),pass,useDefault);
                state.Text="Spoločné heslo bolo zmenené. Ostatné účty zostali zachované.";return Task.CompletedTask;
            }));
        else if(sharedUsers!=null)
            Put(stack,Note("Spoločné účty VCK • zmenu používateľského hesla vykonáva správca cez Používatelia."));
        else if(central==null&&!testMode&&!IsAdmin&&Pairing() is {Publisher:false})
            Put(stack,Note("Heslo zmeníte na zdrojovom počítači."));
        else Put(stack,ActionButton("Zmeniť vlastné heslo",()=>{
            using var f=new EntryDialog("Zmena hesla",uiZoom);f.PasswordField("old","Pôvodné heslo *");f.PasswordField("password",$"Nové heslo ({AccountStore.PasswordMinimum}–{AccountStore.PasswordMaximum} znakov) *");f.PasswordField("confirm","Zopakujte heslo *");
            if(f.ShowDialog(this)!=DialogResult.OK)return Task.CompletedTask;
            if(f.Secret("password")!=f.Secret("confirm"))throw new InvalidDataException("Heslá sa nezhodujú.");
            AccountWrite(()=>Accounts.Change(currentUser.Name,f.Secret("old"),f.Secret("password")),"password",currentUser.Name,password:f.Secret("password"),oldPassword:f.Secret("old"));
            if(central!=null){UiLanguage.Message("Heslo sa zmenilo. Prihláste sa znova.");Close();return Task.CompletedTask;}
            state.Text="Heslo bolo zmenené.";return Task.CompletedTask;
        }));
        Put(stack,ActionButton("Odhlásiť sa (ukončiť aplikáciu)",()=>{
            if(busy||mirrorWorking||mailWorking)throw new InvalidOperationException("Najprv dokončite operáciu.");
#if !VCK_DEMO
            if(sharedUsers!=null)sharedUsers.Close();
            else if(!testMode && central!=null){
                central.Forget();
                try{central.Write("logout",currentUser.Name);}catch(Exception){UiLanguage.Message("Odhlásenie sa uložilo iba na tomto PC.");}
            }else if(!testMode)ForgetLogin();
#endif
            Close();return Task.CompletedTask;
        }));
    }
    bool AttachmentTableExists()
    {
        using var db=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=Database,Mode=SqliteOpenMode.ReadOnly,Pooling=false}.ToString());db.Open();
        using var c=db.CreateCommand();c.CommandText="SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name='local_attachment'";return Convert.ToInt64(c.ExecuteScalar())==1;
    }
    (string Name,byte[] Bytes) ReadScopedAttachment(long id)
    {
        using var db=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=Database,Mode=SqliteOpenMode.ReadOnly,Pooling=false}.ToString());db.Open();using var c=db.CreateCommand();
        c.CommandText="SELECT a.filename,a.sha256,a.content FROM local_attachment a JOIN instrument i ON i.id=a.instrument_id WHERE a.id=$id AND "+Scope;c.Parameters.AddWithValue("$id",id);BindScope(c);
        using var r=c.ExecuteReader();if(!r.Read())throw new UnauthorizedAccessException("Príloha nie je dostupná.");
        var bytes=(byte[])r.GetValue(2);if(!string.Equals(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes)),r.GetString(1),StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("Kontrola integrity prílohy zlyhala.");
        return(Path.GetFileName(r.GetString(0)),bytes);
    }
    static void VerifyRolePolicy()
    {
        foreach(var role in new[]{"admin","workshop","quality","department","unknown"})
            if(AllowedPage(role,"Legislatíva a súlad")!=(role=="admin"))
                throw new Exception("Compliance role policy regression.");

        if(!AllowedPage("admin","Interná kalibrácia DEV")||AllowedPage("workshop","Interná kalibrácia DEV")||AllowedPage("quality","Interná kalibrácia DEV")||AllowedPage("department","Interná kalibrácia DEV")||AllowedPage("department","Databáza")||AllowedPage("department","Príjem / výdaj")||AllowedPage("workshop","Admin zóna")||AllowedPage("quality","Meradlá")||!AllowedPage("quality","Používatelia")||!AllowedPage("admin","Databáza"))throw new Exception("Role policy regression.");
    }
}
