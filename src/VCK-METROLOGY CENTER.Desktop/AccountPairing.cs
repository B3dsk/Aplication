using System.Security.Cryptography;
using System.Text.Json;
using AccountLink=CckMc.Desktop.AccountStore.Link;
namespace CckMc.Desktop;

internal sealed partial class MainWindow
{
    static string PairingPath=>AccountStore.DefaultPath+".pair";
    static AccountLink? Pairing(){
        try{
            var bytes=Convert.FromBase64String(File.ReadAllText(PairingPath));
            return JsonSerializer.Deserialize<AccountLink>(ProtectedData.Unprotect(bytes,null,DataProtectionScope.CurrentUser))
                ??throw new InvalidDataException();
        }catch(FileNotFoundException){return null;}
    }
    static void SavePairing(AccountLink link){
        var bytes=ProtectedData.Protect(JsonSerializer.SerializeToUtf8Bytes(link),null,DataProtectionScope.CurrentUser);
        AtomicText(PairingPath,Convert.ToBase64String(bytes));
    }
    static AppUser? LoginAccount(AccountStore store,string name,string secret){
        if(store.Current(name)?.Role=="admin")return store.Authenticate(name,secret);
        var link=Pairing();
        return link==null?store.Authenticate(name,secret):store.SignInShared(link,name,secret);
    }
    void PublishAfterChange(){
        try{
            if(Pairing() is {Publisher:true} link)Accounts.PublishAccounts(link,currentUser.Name);
        }catch(Exception ex){
            MessageBox.Show(this,"Zmena je uložená iba lokálne. Na ostatných PC platí predošlá verzia. Použite Odoslať účty.\n"+ex.Message,
                "Synchronizácia účtov",MessageBoxButtons.OK,MessageBoxIcon.Warning);
        }
    }
    void ShowPairCode(AccountLink link){
        RequireAdmin();
        using var form=new EntryDialog("Prepojenie počítačov",uiZoom);
        form.ReadField("code","Tajný kód pre druhý PC (Ctrl+A, Ctrl+C)",link.Code);
        form.ShowDialog(this);
    }
    void PairingControls(TableLayoutPanel stack,AccountLink? link){
        Put(stack,Note(link==null?"Účty sú lokálne. Na PC s účtami zvoľte Vytvoriť zdroj. Na druhom PC zadajte kód zo zdroja. Kód odovzdajte súkromne.":
            (link.Publisher?"Zdroj účtov – zmeny sa odosielajú automaticky.":"Pripojený PC – účty a heslá sa spravujú na zdrojovom PC. Prihlásenie načíta poslednú dostupnú verziu.")+" "+link.Folder));
        if(!IsAdmin)return;
        var bar=new FlowLayoutPanel{AutoSize=true,WrapContents=true};
        Put(stack,bar);
        if(link==null){
            bar.Controls.Add(ActionButton("Vytvoriť zdroj",()=>{
                RequireAdmin();
                var source=AccountLink.Source(RequireSyncFolder());
                if(MessageBox.Show(this,"Zdieľať všetky účty okrem administrátora cez "+source.Folder+"? Kód poskytnite iba dôveryhodným správcom.",
                    "Zdroj účtov",MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return Task.CompletedTask;
                Accounts.PublishAccounts(source,currentUser.Name);
                SavePairing(source);ShowPairCode(source);Navigate("Používatelia");return Task.CompletedTask;
            }));
            bar.Controls.Add(ActionButton("Pripojiť k zdroju",()=>{
                RequireAdmin();
                var folder=RequireSyncFolder();
                using var f=new EntryDialog("Pripojiť k zdroju",uiZoom);
                f.PasswordField("code","Párovací kód zo zdrojového PC");
                if(f.ShowDialog(this)!=DialogResult.OK)return Task.CompletedTask;
                var reader=AccountLink.Reader(folder,f.Secret("code"));
                if(!File.Exists(reader.FileName))throw new InvalidOperationException("Zoznam účtov sa nenašiel. Skontrolujte spoločný priečinok a kód. Počkajte, kým OneDrive dokončí synchronizáciu.");
                var count=Accounts.SharedList(reader).Length-1;
                if(MessageBox.Show(this,$"Počet prijatých účtov: {count}. Lokálny admin zostane dostupný. Ostatné lokálne účty budú do odpojenia skryté a nebudú sa môcť prihlásiť. Pokračovať?",
                    "Prepojenie",MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)==DialogResult.Yes){
                    SavePairing(reader);Navigate("Používatelia");
                }
                return Task.CompletedTask;
            }));
        }else if(link.Publisher){
            bar.Controls.Add(ActionButton("Párovací kód",()=>{ShowPairCode(link);return Task.CompletedTask;}));
            bar.Controls.Add(ActionButton("Odoslať účty",()=>{Accounts.PublishAccounts(link,currentUser.Name);state.Text="Účty uložené v spoločnom priečinku.";return Task.CompletedTask;}));
        }else{
            bar.Controls.Add(ActionButton("Obnoviť účty",()=>{Navigate("Používatelia");return Task.CompletedTask;}));
        }
        if(link!=null)bar.Controls.Add(ActionButton("Odpojiť",()=>{
            RequireAdmin();
            if(MessageBox.Show(this,"Prepnúť na pôvodné lokálne účty? Zdieľaná kópia zostane dostupná. Po odpojení zdroja prestanú ostatné PC dostávať zmeny.",
                "Odpojiť",MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)==DialogResult.Yes){
                File.Delete(PairingPath);Navigate("Používatelia");
            }
            return Task.CompletedTask;
        }));
    }
}
