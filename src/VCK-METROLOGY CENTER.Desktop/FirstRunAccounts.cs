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

    static void FindLibraryOnStartup()
    {
        var settings=File.Exists(SharedSettings)?
            JsonSerializer.Deserialize<DataOptions>(File.ReadAllText(SharedSettings))??throw new InvalidDataException():
            new DataOptions(null,"");
        if(!string.IsNullOrWhiteSpace(settings.SyncFolder)||File.Exists(DirectoryPin))return;
        var path=Environment.GetEnvironmentVariable("VCK_SHARED_FOLDER");
        if(!string.IsNullOrWhiteSpace(path)){
            path=Environment.ExpandEnvironmentVariables(path);
            if(!IsVckLibrary(path))throw new DirectoryNotFoundException("VCK_SHARED_FOLDER nie je dostupný. Skontrolujte synchronizáciu.");
        }else{
            var found=LibraryCandidates(LibraryRoots());
            if(found.Length==1 && MessageBox.Show("Našiel sa spoločný priečinok VCK-MC:\n"+found[0]+
                "\n\nPoužiť ho na synchronizáciu meradiel a spoločné účty? Potvrďte iba dôveryhodnú firemnú knižnicu.",
                "VCK • SharePoint",MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)==DialogResult.Yes)
                path=found[0];
            else{
                using var picker=new FolderBrowserDialog{Description="Vyberte firemný priečinok VCK-MC s Database a Certificates. Zrušiť ponechá pôvodné nastavenia.",UseDescriptionForTitle=true,ShowNewFolderButton=false};
                if(picker.ShowDialog()!=DialogResult.OK)return;
                path=picker.SelectedPath;
                if(!IsVckLibrary(path))throw new InvalidDataException("Vyberte koreňový priečinok s Database, Certificates a Sync alebo Backups.");
            }
        }
        if(settings.Directory!=null&&Path.TrimEndingDirectorySeparator(Path.GetFullPath(settings.Directory)).Equals(
            Path.TrimEndingDirectorySeparator(Path.GetFullPath(path)),StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Priečinok lokálnej databázy nemožno zdieľať.");
        Directory.CreateDirectory(Path.GetDirectoryName(SharedSettings)!);
        AtomicText(SharedSettings,JsonSerializer.Serialize(settings with{SyncFolder=Path.GetFullPath(path)}));
    }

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
