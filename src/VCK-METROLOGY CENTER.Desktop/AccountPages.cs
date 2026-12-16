using System.Data;
using Microsoft.Data.Sqlite;
namespace CckMc.Desktop;
internal sealed partial class MainWindow
{
    readonly AppUser currentUser;
    string CurrentRole=>currentUser.Role;
    bool IsAdmin=>CurrentRole=="admin";
    bool CanWrite=>CurrentRole is "admin" or "workshop";
    bool CanManage=>CurrentRole is "admin" or "quality";
    AccountStore Accounts=>new(AccountStore.DefaultPath);
    static string RoleName(string role)=>role switch{"admin"=>"Administrátor","workshop"=>"Dielňa","department"=>"Oddelenie","quality"=>"Manažér kvality",_=>"Neznáma rola"};
    static bool AllowedPage(string role,string target)=>target switch{
        "Dashboard" or "Môj účet" or "Jazyk aplikácie" or "Nastavenia"=>true,
        "Používatelia"=>role is "admin" or "quality",
        "Admin zóna" or "Databáza" or "Nastavenia upozornení" or "Editor menu" or "Editor dashboardu" or "Audit trail" or "Import / Export"=>role=="admin",
        "Príjem / výdaj" or "Oddelenia"=>role is "admin" or "workshop",
        "Meradlá" or "Kalibrácie" or "Certifikáty" or "Upozornenia"=>role is "admin" or "workshop" or "department",
        _=>false};
    bool CanOpen(string target)=>AllowedPage(CurrentRole,target);
    void RequireAdmin(){if(!IsAdmin)throw new UnauthorizedAccessException("Táto funkcia je iba pre administrátora.");}
    void RequireWrite(){if(!CanWrite)throw new UnauthorizedAccessException("Účet má iba prístup na čítanie.");}
    void RequireManager(){if(!CanManage)throw new UnauthorizedAccessException("Správa používateľov nie je povolená.");}
    const string Scope="($all=1 OR i.department_id IN (SELECT id FROM department WHERE name=$department))";
    void BindScope(SqliteCommand cmd){cmd.Parameters.AddWithValue("$all",CanWrite?1:0);cmd.Parameters.AddWithValue("$department",CurrentRole=="department"?currentUser.Department:"");}
    internal static AppUser? SignIn()
    {
        var store=new AccountStore(AccountStore.DefaultPath);
        try{centralFile=SelectedAccounts();}
        catch(Exception ex){MessageBox.Show(ex.Message);return null;}
        if(centralFile==null&&!File.Exists(AccountStore.DefaultPath)){
            try{store.Bootstrap("admin","admin",initialDev:true);}
            catch(Exception ex){UiLanguage.Message("Účty sa nepodarilo načítať: "+ex.Message,"VCK-METROLOGY CENTER",MessageBoxButtons.OK,MessageBoxIcon.Error);return null;}
        }
        using var login=new LoginWindow();
        int attempts=0;
        while(login.ShowDialog()==DialogResult.OK){
            try{
                var secret=login.Password;
                using var shared=OpenCentral();
                var user=shared==null?LoginAccount(store,login.Username,secret):shared.Store.Authenticate(login.Username,secret);
                if(user!=null){
                    return user;
                }
                UiLanguage.Message("Nesprávne meno, heslo alebo neaktívny účet.","VCK-METROLOGY CENTER",MessageBoxButtons.OK,MessageBoxIcon.Warning);
                if(++attempts>=5)return null;
            }catch(Exception ex){UiLanguage.Message("Účty sa nepodarilo načítať: "+ex.Message,"VCK-METROLOGY CENTER",MessageBoxButtons.OK,MessageBoxIcon.Error);return null;}
            login.ResetSecret();login.DialogResult=DialogResult.None;
        }
        return null;
    }
    string[] AccountDepartments()
    {
        RequireManager();if(!File.Exists(Database))return [];
        using var db=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=Database,Mode=SqliteOpenMode.ReadOnly,Pooling=false}.ToString());db.Open();
        using var cmd=db.CreateCommand();cmd.CommandText="SELECT name FROM department ORDER BY name";using var r=cmd.ExecuteReader();var list=new List<string>();while(r.Read())list.Add(r.GetString(0));return list.ToArray();
    }
    void UsersPage(TableLayoutPanel stack)
    {
        RequireManager();
        if(testMode)return;
        CentralControls(stack);
        var link=centralFile==null?Pairing():null;
        if(link!=null)PairingControls(stack,link);
        AppUser[] users;
        if(link is {Publisher:false}){
            try{users=Accounts.SharedList(link);}
            catch(Exception ex){Put(stack,Note("Účty nedostupné. Skontrolujte synchronizáciu priečinka. "+ex.Message));return;}
        }else{
            try{
                using var directory=OpenCentral();
                users=(directory?.Store??Accounts).List(currentUser.Name);
                displayedVersion=directory?.Version;
            }catch(Exception ex){Put(stack,Note("Účty nedostupné. "+ex.Message));return;}
            var selected=new ComboBox{DropDownStyle=ComboBoxStyle.DropDownList,Width=250};selected.Items.AddRange(users.Select(u=>(object)u.Name).ToArray());if(selected.Items.Count>0)selected.SelectedIndex=0;
            AppUser Pick()=>users.FirstOrDefault(u=>u.Name==selected.Text)??throw new InvalidOperationException("Vyberte používateľa.");
            var bar=new FlowLayoutPanel{AutoSize=true,WrapContents=true};
            bar.Controls.Add(ActionButton("+ Pridať používateľa",()=>{CreateUser();return Task.CompletedTask;}));
            bar.Controls.Add(ActionButton("Upraviť / deaktivovať",()=>{EditUser(Pick());return Task.CompletedTask;}));
            bar.Controls.Add(ActionButton("Reset hesla",()=>{ResetUser(Pick());return Task.CompletedTask;}));
            if(IsAdmin)bar.Controls.Add(ActionButton("Odstrániť deaktivovaný účet",()=>{
                var user=Pick();
                if(user.Active||user.Role=="admin")throw new InvalidOperationException("Najprv deaktivujte účet. Administrátora nemožno odstrániť.");
                if(MessageBox.Show(this,"Odstrániť účet "+user.Name+"? História auditu zostane zachovaná.","VCK-MC",MessageBoxButtons.YesNo,MessageBoxIcon.Warning)==DialogResult.Yes){
                    ModifyAccounts(a=>a.DeleteInactive(currentUser.Name,user.Name));Navigate("Používatelia");
                }
                return Task.CompletedTask;
            }));
            Put(stack,selected);Put(stack,bar);
        }
        var table=new DataTable();foreach(var c in new[]{"Používateľ","Rola","Oddelenie","Stav"})table.Columns.Add(c);
        foreach(var u in users)table.Rows.Add(u.Name,RoleName(u.Role),u.Department,u.Active?"Aktívny":"Deaktivovaný");
        AddReadGrid(stack,table);
    }
    void CreateUser()
    {
        RequireManager();using var f=new EntryDialog("Pridať používateľa",uiZoom);
        f.TextField("name","Meno účtu *");f.Choice("role","Rola *",["Dielňa","Oddelenie","Manažér kvality"]);
        f.Choice("dept","Oddelenie (povinné pre Basic user)",new[]{""}.Concat(AccountDepartments()));
        f.PasswordField("password","Heslo (6–29 znakov) *");f.PasswordField("confirm","Zopakujte heslo *");
        while(f.ShowDialog(this)==DialogResult.OK){
            try{
                var role=f.Value("role") switch{"Dielňa"=>"workshop","Oddelenie"=>"department",_=>"quality"};var dept=f.Value("dept");
                if(role=="department"&&!AccountDepartments().Contains(dept))throw new InvalidDataException("Vyberte existujúce oddelenie.");
                var pass=f.Secret("password");if(pass!=f.Secret("confirm"))throw new InvalidDataException("Heslá sa nezhodujú.");
                ModifyAccounts(a=>a.Create(currentUser.Name,new(f.Value("name"),role,dept,true),pass));Navigate("Používatelia");return;
            }catch(Exception ex){UiLanguage.Message(this,ex.Message,"VCK-METROLOGY CENTER",MessageBoxButtons.OK,MessageBoxIcon.Warning);f.DialogResult=DialogResult.None;}
        }
    }
    void EditUser(AppUser user)
    {
        RequireManager();if(user.Role=="admin"||user.Name==currentUser.Name)throw new InvalidOperationException("Tento účet tu nemožno upraviť.");
        using var f=new EntryDialog("Upraviť používateľa",uiZoom);f.ReadField("name","Meno",user.Name);f.ReadField("role","Rola",RoleName(user.Role));
        if(user.Role=="department")f.Choice("dept","Oddelenie *",AccountDepartments(),user.Department);
        f.Choice("status","Stav",["Aktívny","Deaktivovaný"],user.Active?"Aktívny":"Deaktivovaný");
        while(f.ShowDialog(this)==DialogResult.OK){
            try{var dept=user.Role=="department"?f.Value("dept"):"";bool active=f.Value("status")=="Aktívny";
                if(user.Role=="department"&&!AccountDepartments().Contains(dept))throw new InvalidDataException("Vyberte existujúce oddelenie.");
                ModifyAccounts(a=>a.Update(currentUser.Name,user.Name,dept,active));Navigate("Používatelia");return;
            }catch(Exception ex){UiLanguage.Message(this,ex.Message,"VCK-METROLOGY CENTER",MessageBoxButtons.OK,MessageBoxIcon.Warning);f.DialogResult=DialogResult.None;}
        }
    }
    void ResetUser(AppUser user)
    {
        RequireManager();using var f=new EntryDialog("Reset hesla",uiZoom);f.ReadField("name","Účet",user.Name);
        f.PasswordField("password","Nové heslo (6–29 znakov) *");f.PasswordField("confirm","Zopakujte heslo *");
        if(f.ShowDialog(this)!=DialogResult.OK)return;
        var pass=f.Secret("password");if(pass!=f.Secret("confirm"))throw new InvalidDataException("Heslá sa nezhodujú.");
        ModifyAccounts(a=>a.Reset(currentUser.Name,user.Name,pass));Navigate("Používatelia");state.Text="Heslo bolo zmenené.";
    }
    void MyAccountPage(TableLayoutPanel stack)
    {
        Put(stack,Note(currentUser.Name+" • "+RoleName(CurrentRole)+(CurrentRole=="department"?" • "+currentUser.Department:"")));
        Put(stack,ActionButton("Nastavenia",()=>{Navigate("Nastavenia");return Task.CompletedTask;}));
        if(!testMode&&centralFile==null&&!IsAdmin&&Pairing() is {Publisher:false})
            Put(stack,Note("Heslo zmeníte na zdrojovom počítači."));
        else Put(stack,ActionButton("Zmeniť vlastné heslo",()=>{
            using var f=new EntryDialog("Zmena hesla",uiZoom);f.PasswordField("old","Pôvodné heslo *");f.PasswordField("password","Nové heslo (6–29 znakov) *");f.PasswordField("confirm","Zopakujte heslo *");
            if(f.ShowDialog(this)!=DialogResult.OK)return Task.CompletedTask;
            if(f.Secret("password")!=f.Secret("confirm"))throw new InvalidDataException("Heslá sa nezhodujú.");
            ModifyAccounts(a=>a.Change(currentUser.Name,f.Secret("old"),f.Secret("password")),false);state.Text="Heslo bolo zmenené.";return Task.CompletedTask;
        }));
        Put(stack,ActionButton("Odhlásiť sa (ukončiť aplikáciu)",()=>{if(busy||mirrorWorking||mailWorking)throw new InvalidOperationException("Najprv dokončite operáciu.");Close();return Task.CompletedTask;}));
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
        if(AllowedPage("department","Databáza")||AllowedPage("department","Príjem / výdaj")||AllowedPage("workshop","Admin zóna")||AllowedPage("quality","Meradlá")||!AllowedPage("quality","Používatelia")||!AllowedPage("admin","Databáza"))throw new Exception("Role policy regression.");
    }
}
