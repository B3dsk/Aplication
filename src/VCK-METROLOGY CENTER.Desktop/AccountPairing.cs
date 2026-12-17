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
    void PublishAfterChange(){
        try{
            if(Pairing() is {Publisher:true} link)Accounts.PublishAccounts(link,currentUser.Name);
        }catch(Exception ex){
            MessageBox.Show(this,"Zmena je uložená iba lokálne. Na ostatných PC platí predošlá verzia. Skontrolujte OneDrive a zopakujte zmenu.\n"+ex.Message,
                "Synchronizácia účtov",MessageBoxButtons.OK,MessageBoxIcon.Warning);
        }
    }
}
