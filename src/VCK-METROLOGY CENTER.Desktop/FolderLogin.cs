using System.Text.Json;

namespace CckMc.Desktop;
internal sealed partial class MainWindow
{
    static AccountStore.FolderAccounts? sharedUsers;
    static string DirectoryPin=>AccountStore.DefaultPath+".directory-pin";
    static string SharedSettings=>Path.Combine(Path.GetDirectoryName(AccountStore.DefaultPath)!,"data-source.json");

    static AccountStore.FolderAccounts? DiscoverAccounts()
    {
        var root=File.Exists(SharedSettings)?JsonSerializer.Deserialize<DataOptions>(File.ReadAllText(SharedSettings))?.SyncFolder:null;
        if(!string.IsNullOrWhiteSpace(root)&&Path.IsPathFullyQualified(root))
        {
            var directory=new AccountStore.FolderAccounts(root,DirectoryPin);
            if(directory.Exists||Directory.Exists(directory.Folder)||File.Exists(DirectoryPin))return directory;
        }
        if(File.Exists(DirectoryPin))throw new InvalidDataException("Spoločný priečinok účtov nie je dostupný. Skontrolujte OneDrive.");
        return null;
    }

#if !VCK_DEMO
    static AppUser? LoginFolder(AccountStore.FolderAccounts directory)
    {
        using var form=new LoginWindow();
        form.AllowMapping();
        var library=SavedLibrary();
        form.SharedConnection(library,IsVckLibrary(library)&&directory.Exists,true);
        int attempts=0;
        while(attempts<5)
        {
            try{
                var result=form.ShowDialog();
                if(result==DialogResult.Abort){remapRequested=true;return null;}
                if(result!=DialogResult.OK)return null;
                var user=directory.Login(form.Username,form.Password);
                if(user!=null){sharedUsers=directory;return user;}
                attempts++;
                UiLanguage.Message(string.Equals(form.Username,"admin",StringComparison.OrdinalIgnoreCase)?"Spoločný účet admin má vlastné heslo nastavené pri vytvorení Central_Accounts. Predvolené admin funguje iba vtedy, ak bolo výslovne nastavené. Skontrolujte mapovanie a pôvodné heslo.":"Nesprávne heslo alebo účet nie je aktívny. Pri novom účte počkajte na synchronizáciu OneDrive.");
            }catch(Exception ex){
                UiLanguage.Message("Spoločné účty sa nepodarilo overiť. Skontrolujte OneDrive alebo zmeňte mapovanie.\n"+ex.Message);
            }
            form.ResetSecret();form.DialogResult=DialogResult.None;
        }
        return null;
    }

#endif
    void FolderOptions(TableLayoutPanel stack,AccountStore.Link? old)
    {
        if(old!=null){
            Put(stack,Note("Staršie prepojenie je aktívne. Po zapnutí Central_Accounts budú mať prednosť spoločné účty."));
        }
        if(string.IsNullOrWhiteSpace(syncFolder)){
            Put(stack,Note("Lokálne účty. Pre spoločné účty vyberte priečinok VCK-MC v Admin zóna → Databáza."));
            if(IsAdmin)Put(stack,ActionButton("Databáza",()=>{Navigate("Databáza");return Task.CompletedTask;}));
            return;
        }
        var folder=new AccountStore.FolderAccounts(syncFolder,DirectoryPin);
        if(Directory.Exists(folder.Folder)||File.Exists(DirectoryPin)){
            Put(stack,Note("Central_Accounts • zatvorte VCK a prihláste sa spoločným účtom."));
            return;
        }
        Put(stack,Note("Lokálne účty • "+folder.Folder+"\nAk už spoločné účty existujú, počkajte na OneDrive a znova spustite VCK."));
        if(!IsAdmin)return;
        Put(stack,ActionButton("Zapnúť spoločné účty",()=>{SetupFolder(folder);return Task.CompletedTask;}));
    }
    static bool ConfirmDevDefault(IWin32Window owner)=>MessageBox.Show(owner,"Heslo admin je verejne známe a nesmie chrániť reálne firemné údaje. Použiť iba v oddelenom DEV testovacom úložisku?","VCK • DEV",MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)==DialogResult.Yes;
    void SetupFolder(AccountStore.FolderAccounts folder)
    {
        RequireAdmin();
        var root=RequireSyncFolder();
        using var form=new EntryDialog("Spoločné účty • SharePoint",uiZoom);
        form.Section("Nový zoznam • lokálne účty sa nekopírujú");
        form.ReadField("access","Oprávnenia SharePoint","Čítanie pre tím, zápis len pre správcov. Vytvorte iba raz.");
        form.ReadField("folder","Spoločný priečinok",root);
        form.ReadField("dev","DEV – predvolený účet","admin / admin je možné použiť výhradne pre anonymizované testovacie dáta.");
        form.PasswordField("pass",$"Nové spoločné heslo admin ({AccountStore.FolderAccounts.AdminMinimum}–{AccountStore.FolderAccounts.PasswordMaximum} znakov alebo DEV admin) *","admin");
        form.PasswordField("again","Zopakujte spoločné heslo *","admin");
        form.SubmitText("Vytvoriť spoločné účty");
        while(form.ShowDialog(this)==DialogResult.OK)
        {
            var password=form.Secret("pass");
            if(password!=form.Secret("again")||!AccountStore.FolderAccounts.ValidDevAdminPassword(password)){
                UiLanguage.Message(this,$"Zadajte dvakrát rovnaké heslo s {AccountStore.FolderAccounts.AdminMinimum} až {AccountStore.FolderAccounts.PasswordMaximum} znakmi, alebo použite predvolené DEV heslo admin.");
                form.DialogResult=DialogResult.None;
                continue;
            }
            var useDefault=password==AccountStore.FolderAccounts.DevDefaultAdminPassword;
            if(useDefault&&!ConfirmDevDefault(this)){form.DialogResult=DialogResult.None;continue;}
            folder.Initialize(password,useDefault);
            if(folder.Login("admin",password)==null)throw new InvalidDataException("Overenie správcu zlyhalo.");
            sharedUsers=folder;
            Navigate("Používatelia");
            UiLanguage.Message(this,"Spoločné účty sú pripravené. Používateľov pridáte v časti Používatelia. Na ďalších PC počkajte na synchronizáciu OneDrive.");
            return;
        }
    }
}
