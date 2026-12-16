using Central=CckMc.Desktop.AccountStore.Central;
namespace CckMc.Desktop;
internal sealed partial class MainWindow
{
    static string CentralPointer=>AccountStore.DefaultPath+".central";
    static string? centralFile;
    static Guid centralId;
    string? displayedVersion;
    static string? SelectedAccounts(){
        try{
            var lines=File.ReadAllLines(CentralPointer);
            if(lines.Length!=2||!Guid.TryParse(lines[0],out centralId))throw new InvalidDataException("Neplatný výber účtov.");
            var file=lines[1];
            if(!Path.IsPathFullyQualified(file)||Path.GetFileName(file)!=Central.FileName)
                throw new InvalidDataException("Neplatná cesta k účtom.");
            return file;
        }catch(FileNotFoundException){return null;}
    }
    static Central? OpenCentral(){
        if(centralFile==null)return null;
        var shared=new Central(centralFile);
        if(shared.Id==centralId)return shared;
        shared.Dispose();
        throw new InvalidDataException("V priečinku je iná evidencia účtov. Skontrolujte verzie OneDrive.");
    }
    void ModifyAccounts(Action<AccountStore> change,bool checkVersion=true){
        using var shared=OpenCentral();
        if(shared==null){change(Accounts);PublishAfterChange();return;}
        if(shared.Store.Current(currentUser.Name)!=currentUser)
            throw new UnauthorizedAccessException("Účet sa zmenil. Prihláste sa znova.");
        if(checkVersion&&shared.Version!=displayedVersion)
            throw new InvalidOperationException("Zoznam účtov sa zmenil. Použite Obnoviť účty.");
        change(shared.Store);
        shared.Save();
    }
    Task SelectCentral(bool create){
        CheckDataIdle();
        using var folder=new FolderBrowserDialog{Description="Spoločný priečinok OneDrive iba pre testovacie účty",UseDescriptionForTitle=true};
        if(Directory.Exists(syncFolder))folder.SelectedPath=syncFolder;
        if(folder.ShowDialog(this)!=DialogResult.OK)return Task.CompletedTask;
        var file=Path.Combine(folder.SelectedPath,Central.FileName);
        Guid selectedId;
        if(create){
            if(MessageBox.Show(this,"Vytvoriť spoločnú evidenciu zo všetkých lokálnych účtov tohto PC vrátane správcu? Používajte iba testovacie heslá. Súbor obsahuje overovacie hodnoty hesiel. Právo zápisu smú mať iba dôveryhodní správcovia.\n"+file,
                "Testovacie účty",MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return Task.CompletedTask;
            using var confirm=new EntryDialog("Vytvoriť spoločnú evidenciu",uiZoom);
            confirm.PasswordField("password","Aktuálne heslo lokálneho správcu");
            confirm.PasswordField("next","Nové heslo spoločného správcu (6–29 znakov)");
            confirm.PasswordField("repeat","Zopakujte nové heslo");
            if(confirm.ShowDialog(this)!=DialogResult.OK)return Task.CompletedTask;
            if(confirm.Secret("next")!=confirm.Secret("repeat"))throw new InvalidDataException("Heslá sa nezhodujú.");
            Central.Create(file,Accounts,currentUser.Name,confirm.Secret("password"),confirm.Secret("next"));
            using var created=new Central(file);
            selectedId=created.Id;
        }else{
            if(!File.Exists(file))throw new FileNotFoundException("Chýba "+Central.FileName+". Skontrolujte priečinok a počkajte na OneDrive.");
            using var shared=new Central(file);
            selectedId=shared.Id;
            using var verify=new EntryDialog("Overiť spoločnú evidenciu",uiZoom);
            verify.TextField("user","Meno spoločného účtu");
            verify.PasswordField("pass","Heslo spoločného účtu");
            if(verify.ShowDialog(this)!=DialogResult.OK)return Task.CompletedTask;
            if(shared.Store.Authenticate(verify.Value("user"),verify.Secret("pass"))==null)
                throw new UnauthorizedAccessException("Spoločný účet nie je aktívny alebo nesprávne heslo.");
        }
        CheckDataIdle();
        AtomicText(CentralPointer,selectedId+Environment.NewLine+file);
        MessageBox.Show(this,"Od ďalšieho štartu platia iba spoločné účty. Lokálne údaje sa zachovali. Spustite aplikáciu znova.","VCK");
        Close();
        return Task.CompletedTask;
    }
    void CentralControls(TableLayoutPanel stack){
        if(centralFile==null){
            if(!IsAdmin)return;
            Put(stack,Note("OneDrive – vytvorte jednu evidenciu na jednom PC. Na ostatných PC sa pripojte k rovnakému priečinku."));
            Put(stack,ActionButton("Vytvoriť spoločné účty",()=>SelectCentral(true)));
            Put(stack,ActionButton("Pripojiť spoločné účty",()=>SelectCentral(false)));
            Put(stack,ActionButton("Porovnať lokálne účty pred migráciou",ReviewLocalAccounts));
            return;
        }
        Put(stack,Note("Spoločné testovacie účty • "+centralFile+" • Úpravy robte na jednom PC naraz. Počkajte na synchronizáciu OneDrive."));
        Put(stack,ActionButton("Obnoviť účty",()=>{Navigate("Používatelia");return Task.CompletedTask;}));
        if(!IsAdmin)return;
        Put(stack,ActionButton("Pridať chýbajúce lokálne účty",()=>{
            RequireAdmin();
            using var shared=OpenCentral()!;
            int added=shared.ImportMissing(Accounts,currentUser.Name);
            if(added==0){state.Text="Žiadne chýbajúce účty.";return Task.CompletedTask;}
            if(MessageBox.Show(this,$"Pridať účty ako neaktívne ({added})? Existujúce mená a lokálny správca sa preskočia.",
                "Import",MessageBoxButtons.YesNo,MessageBoxIcon.Question)==DialogResult.Yes){
                shared.Save();Navigate("Používatelia");
            }
            return Task.CompletedTask;
        }));
        Put(stack,ActionButton("Vrátiť lokálne účty",()=>{
            CheckDataIdle();
            if(MessageBox.Show(this,"Po reštarte sa obnoví pôvodný režim účtov tohto PC. Spoločný súbor sa nezmení.",
                "Odpojiť",MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)==DialogResult.Yes){
                File.Delete(CentralPointer);Close();
            }
            return Task.CompletedTask;
        }));
    }
}
