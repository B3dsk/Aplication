using System.Text.Json;
using Microsoft.Win32;

namespace CckMc.Desktop;
internal sealed partial class MainWindow
{
    static bool IsVckLibrary(string folder)
    {
        if(!Path.IsPathFullyQualified(folder)||!Directory.Exists(folder))return false;
        return Directory.Exists(Path.Combine(folder,"Database")) &&
            Directory.Exists(Path.Combine(folder,"Certificates")) &&
            (Directory.Exists(Path.Combine(folder,"Sync"))||Directory.Exists(Path.Combine(folder,"Backups")));
    }

    static string[] LibraryCandidates(IEnumerable<string> roots)
    {
        var found=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach(var root in roots.Where(Directory.Exists).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            void Check(string path)
            {
                var name=Path.GetFileName(Path.TrimEndingDirectorySeparator(path));
                if((name.Equals("VCK-MC",StringComparison.OrdinalIgnoreCase)||
                    name.EndsWith(" - VCK-MC",StringComparison.OrdinalIgnoreCase))&&IsVckLibrary(path))
                    found.Add(Path.TrimEndingDirectorySeparator(Path.GetFullPath(path)));
            }
            Check(root);
            try{
                foreach(var path in Directory.EnumerateDirectories(root,"*VCK-MC",SearchOption.TopDirectoryOnly))Check(path);
            }catch(Exception ex) when(ex is IOException or UnauthorizedAccessException){}
        }
        return found.Order().ToArray();
    }

    static string[] LibraryRoots()
    {
        var roots=new List<string>();
        var business=Environment.GetEnvironmentVariable("OneDriveCommercial");
        if(!string.IsNullOrWhiteSpace(business))roots.Add(business);
        try{
            using var provider=Registry.CurrentUser.OpenSubKey(@"Software\SyncEngines\Providers\OneDrive");
            if(provider!=null)foreach(var name in provider.GetSubKeyNames()){
                using var item=provider.OpenSubKey(name);
                if(item?.GetValue("MountPoint") is string path)roots.Add(path);
            }
        }catch(Exception ex) when(ex is UnauthorizedAccessException or System.Security.SecurityException or IOException){}
        return roots.ToArray();
    }

    static string MappingConfirmation=>SharedSettings+".mapping-confirmed";
    static string SavedLibrary()=>File.Exists(SharedSettings)?
        JsonSerializer.Deserialize<DataOptions>(File.ReadAllText(SharedSettings))?.SyncFolder??"":"";

    static bool FindLibraryOnStartup(bool force=false)
    {
        var settings=File.Exists(SharedSettings)?
            JsonSerializer.Deserialize<DataOptions>(File.ReadAllText(SharedSettings))??throw new InvalidDataException():
            new DataOptions(null,"");
        var previous=settings.SyncFolder??"";
        if(!force&&IsVckLibrary(previous)&&File.Exists(MappingConfirmation)&&
            string.Equals(File.ReadAllText(MappingConfirmation),Path.GetFullPath(previous),StringComparison.OrdinalIgnoreCase))return true;
        var path=previous;
        if(!IsVckLibrary(path))
        {
            var configured=Environment.GetEnvironmentVariable("VCK_SHARED_FOLDER");
            if(!string.IsNullOrWhiteSpace(configured))path=Environment.ExpandEnvironmentVariables(configured);
            if(!IsVckLibrary(path))
            {
                var found=LibraryCandidates(LibraryRoots());
                path=found.Length==1?found[0]:"";
            }
        }
        if(!force&&IsVckLibrary(path))
        {
            var answer=MessageBox.Show("Potvrďte spoločný priečinok VCK-MC pred prihlásením:\n"+path+
                "\n\nÁno = použiť tento priečinok. Nie = vybrať iný priečinok. Zrušiť = ukončiť.",
                "VCK • mapovanie SharePoint",MessageBoxButtons.YesNoCancel,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2);
            if(answer==DialogResult.Cancel)return false;
            if(answer==DialogResult.Yes){SaveLibraryMapping(settings,path);return true;}
        }
        using var picker=new FolderBrowserDialog{Description="Vyberte synchronizovaný koreň VCK-MC v Prieskumníkovi (SharePoint / OneDrive).",UseDescriptionForTitle=true,ShowNewFolderButton=false};
        if(Directory.Exists(path))picker.SelectedPath=path;
        while(picker.ShowDialog()==DialogResult.OK)
        {
            try{SaveLibraryMapping(settings,picker.SelectedPath);return true;}
            catch(Exception ex){UiLanguage.Message("Priečinok nebol zmenený.\n"+ex.Message);}
        }
        if(force||File.Exists(DirectoryPin)||!string.IsNullOrWhiteSpace(previous))return false;
        return MessageBox.Show("Spoločný priečinok nie je nastavený. Pokračovať iba s lokálnymi DEV účtami?",
            "VCK • lokálny test",MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)==DialogResult.Yes;
    }

    static void SaveLibraryMapping(DataOptions settings,string path)
    {
        var full=Path.GetFullPath(path);
        if(!IsVckLibrary(full))throw new InvalidDataException("Vyberte koreňový priečinok s Database, Certificates a Sync alebo Backups.");
        if(settings.Directory!=null&&Path.TrimEndingDirectorySeparator(Path.GetFullPath(settings.Directory)).Equals(
            Path.TrimEndingDirectorySeparator(full),StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Priečinok lokálnej databázy nemožno zdieľať.");
        var previous=settings.SyncFolder??"";
        Directory.CreateDirectory(Path.GetDirectoryName(SharedSettings)!);
        if(!string.IsNullOrWhiteSpace(previous)&&Directory.Exists(Path.Combine(previous,AccountStore.FolderAccounts.DirectoryName))&&
            !File.Exists(DirectoryPin)&&!string.Equals(Path.GetFullPath(previous),full,StringComparison.OrdinalIgnoreCase))
            new AccountStore.FolderAccounts(previous,DirectoryPin).Check();
        if(File.Exists(DirectoryPin))new AccountStore.FolderAccounts(full,DirectoryPin).Check();
#if !VCK_DEMO
        bool changed=string.IsNullOrWhiteSpace(previous)||!string.Equals(Path.GetFullPath(previous),full,StringComparison.OrdinalIgnoreCase);
        if(changed&&(File.Exists(MappingConfirmation)||File.Exists(DirectoryPin)))AuthorizeMappingChange(full,previous);
#endif
        AtomicText(SharedSettings,JsonSerializer.Serialize(settings with{SyncFolder=full}));
        AtomicText(MappingConfirmation,full);
    }

#if !VCK_DEMO
    static void AuthorizeMappingChange(string candidate,string previous)
    {
        using var form=new EntryDialog("Zmeniť mapovanie – správca",100);
        form.ReadField("folder","Spoločný priečinok",candidate);
        form.PasswordField("password","Heslo správcu *");
        form.SubmitText("Potvrdiť zmenu");
        if(form.ShowDialog()!=DialogResult.OK)throw new OperationCanceledException("Mapovanie zostalo nezmenené.");
        var password=form.Secret("password");
        if(File.Exists(DirectoryPin)){
            var folder=new AccountStore.FolderAccounts(candidate,DirectoryPin);
            try{
                folder.Check();
                if(folder.Login("admin",password) is not {Active:true,Role:"admin"})
                    throw new UnauthorizedAccessException("Nesprávne heslo spoločného správcu.");
            }finally{folder.Close();}
        }else{
            if(!string.IsNullOrWhiteSpace(previous)&&Directory.Exists(Path.Combine(previous,AccountStore.FolderAccounts.DirectoryName)))
                throw new InvalidDataException("Identitu pôvodného úložiska nie je možné potvrdiť.");
            if(!File.Exists(AccountStore.DefaultPath)||new AccountStore(AccountStore.DefaultPath).Authenticate("admin",password) is not {Active:true,Role:"admin"})
                throw new UnauthorizedAccessException("Vyžaduje sa platný lokálny správca.");
        }
    }
#endif

    void PromptSharedSetup()
    {
        if(testMode||central!=null||sharedUsers!=null||!IsAdmin||!Directory.Exists(syncFolder)||File.Exists(DirectoryPin))return;
        var folder=new AccountStore.FolderAccounts(RequireSyncFolder(),DirectoryPin);
        if(Directory.Exists(folder.Folder))return;
        if(MessageBox.Show(this,"V tomto priečinku ešte nevidím spoločné účty:\n"+folder.Folder+
            "\n\nZakladáte ich prvýkrát pre celú firmu? Ak už boli vytvorené na inom PC, zvoľte Nie a počkajte na OneDrive.",
            "VCK • prvé nastavenie",MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)==DialogResult.Yes)
            SetupFolder(folder);
    }
}
