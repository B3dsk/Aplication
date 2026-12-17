using System.Runtime.InteropServices;

namespace CckMc.Desktop;
internal sealed partial class MainWindow
{
    // All Outlook objects stay on one STA. Only addresses leave the thread.
    static Task<string[]> ClassicOutlook(MailOptions? message=null,string subject="",string body="")
    {
        var result=new TaskCompletionSource<string[]>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread=new Thread(()=>{
            var references=new Stack<object>();
            dynamic Keep(object value){references.Push(value);return value;}
            try{
                var type=Type.GetTypeFromProgID("Outlook.Application")
                    ?? throw new InvalidDataException("Klasický Outlook nie je zaregistrovaný. Nový Outlook nepodporuje COM.");
                dynamic app=Keep(Activator.CreateInstance(type)!);
                dynamic session=Keep(app.Session);
                dynamic accounts=Keep(session.Accounts);
                var addresses=new List<string>();
                var objects=new List<object>();
                int count=accounts.Count;
                for(int i=1;i<=count;i++){
                    dynamic account=Keep(accounts[i]);
                    string address=((string?)account.SmtpAddress??"").Trim();
                    if(address.Length==0)continue;
                    addresses.Add(address);
                    objects.Add(account);
                }
                if(addresses.Count==0)throw new InvalidDataException("Otvorte klasický Outlook a prihláste sa do firemného účtu.");
                if(message!=null){
                    int index=OutlookAccount(addresses,message.From);
                    dynamic item=Keep(app.CreateItem(0));
                    item.SendUsingAccount=objects[index];
                    dynamic sender=Keep(item.SendUsingAccount);
                    if(!string.Equals((string)sender.SmtpAddress,message.From,StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException("Outlook nepotvrdil vybraného odosielateľa.");
                    item.To=string.Join(";",message.Recipients);
                    item.Subject=subject;
                    item.Body=body;
                    dynamic recipients=Keep(item.Recipients);
                    if(!(bool)recipients.ResolveAll()||(int)recipients.Count!=message.Recipients.Length)
                        throw new InvalidDataException("Outlook nerozpoznal všetkých príjemcov.");
                    item.Send();
                }
                result.SetResult(addresses.ToArray());
            }catch(InvalidDataException ex){result.SetException(ex);}
            catch(Exception ex){
                result.SetException(new InvalidDataException($"Outlook Classic (0x{ex.HResult:X8}). Skontrolujte profil, prípadnú výzvu Outlooku a pravidlá IT. Pred opakovaním overte Poštu na odoslanie."));
            }finally{
                // Never quit the user's Outlook session.
                while(references.TryPop(out var obj)){
                    try{if(Marshal.IsComObject(obj))Marshal.ReleaseComObject(obj);}
                    catch(InvalidComObjectException){}
                }
            }
        }){IsBackground=true,Name="VCK Outlook Classic"};
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return result.Task;
    }

    static int OutlookAccount(List<string> addresses,string from)
    {
        int index=addresses.FindIndex(a=>a.Equals(from,StringComparison.OrdinalIgnoreCase));
        if(index<0||addresses.FindLastIndex(a=>a.Equals(from,StringComparison.OrdinalIgnoreCase))!=index)
            throw new InvalidDataException("Účet odosielateľa chýba alebo nie je jednoznačný. Načítajte účty znova.");
        return index;
    }
}
