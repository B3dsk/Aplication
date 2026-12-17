namespace CckMc.Desktop;
internal sealed partial class MainWindow
{
    const int SyncIntervalMs=15_000;
    readonly System.Windows.Forms.Timer accountTimer=new(){Interval=SyncIntervalMs};
    readonly Label accountStatus=new(){AutoSize=true,Dock=DockStyle.Top,ForeColor=Muted,Margin=Padding.Empty};
    ComboBox? accountSelection;
    bool checkingAccounts;
    string? endSession;

    void StartAccountChecks()
    {
        if(testMode||central!=null)return;
        footer.Controls.Add(accountStatus);
        accountStatus.Visible=sharedUsers!=null;
        accountStatus.Text="Central_Accounts • kontrola každých 15 sekúnd";
        accountTimer.Tick+=CheckAccounts;
        accountTimer.Start();
    }

    async void CheckAccounts(object? sender,EventArgs args)
    {
        if(checkingAccounts||IsDisposed||Disposing)return;
        checkingAccounts=true;
        try{
            var directory=sharedUsers;
            bool changed=false;
            if(directory==null&&endSession==null){
                // Another PC may have initialized the directory since local sign-in.
                if(string.IsNullOrWhiteSpace(syncFolder))return;
                var file=Path.Combine(syncFolder,AccountStore.FolderAccounts.DirectoryName,"directory.json");
                if(!File.Exists(file))return;
                endSession="OneDrive doručil spoločné účty. Spustite VCK znova a prihláste sa spoločným účtom.";
            }else if(directory!=null&&endSession==null){
                var result=await Task.Run(()=>directory.Poll(currentUser));
                if(IsDisposed||Disposing||directory!=sharedUsers)return;
                accountStatus.Visible=true;
                accountStatus.ForeColor=Muted;
                accountStatus.Text=$"Central_Accounts • lokálna kontrola {DateTime.Now:HH:mm:ss} • interval 15 s";
                if(!result.Valid)endSession="Účet sa zmenil alebo už nie je aktívny. VCK sa zavrie. Prihláste sa znova.";
                changed=result.Changed;
            }
            if(endSession!=null){
                accountStatus.Visible=true;
                accountStatus.Text=endSession;
                accountStatus.ForeColor=Color.DarkRed;
                while(!IsDisposed&&(!Enabled||busy||mirrorWorking||mailWorking))await Task.Delay(250);
                if(IsDisposed||Disposing)return;
                accountTimer.Stop();
                sharedUsers?.Close();
                UiLanguage.Message(this,endSession);
                Close();
                return;
            }
            while(changed&&!IsDisposed&&page=="Používatelia"&&Enabled&&busy)await Task.Delay(250);
            if(!IsDisposed&&changed&&page=="Používatelia"&&IsAdmin&&Enabled&&!busy&&
                accountSelection is not {IsDisposed:false,DroppedDown:true}){
                var selected=accountSelection is {IsDisposed:false}?accountSelection.SelectedItem as string:null;
                Navigate("Používatelia");
                if(selected!=null&&accountSelection is {IsDisposed:false} combo)
                    combo.SelectedIndex=combo.Items.IndexOf(selected);
            }
        }catch(Exception ex){
            if(IsDisposed||Disposing)return;
            accountStatus.Visible=true;
            accountStatus.ForeColor=Color.DarkRed;
            accountStatus.Text="Účty sa nepodarilo overiť. Ďalšia kontrola o 15 s. "+ex.Message;
        }finally{checkingAccounts=false;}
    }
}
