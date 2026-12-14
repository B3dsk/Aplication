namespace CckMc.Desktop;
internal static partial class LocalRecords
{
    static void VerifyReceiptExchange(string dir,InstrumentInput a,ReceiptInput input)
    {
        string left=Path.Combine(dir,"left.db"),right=Path.Combine(dir,"right.db");
        var folder=Path.Combine(dir,"receipt-share");
        var affected=new HashSet<string>();
        ExchangeResult Sync(string db)=>SyncReceipts(db,folder,db==left?"admin":"workshop",affected);
        long Id(string dbPath,string asset){
            using var db=Open(dbPath);using var tx=db.BeginTransaction();
            return Convert.ToInt64(Scalar(db,tx,"SELECT id FROM instrument WHERE asset_id=$a",("$a",asset)));
        }
        foreach(var path in new[]{left,right}){
            AddInstrument(path,a with{Asset=path==left?"R-1":"R-2"});
            AddInstrument(path,a with{Asset=path==left?"R-2":"R-1"});
        }
        var day=input.Date;
        var number=AddReceipt(left,input);
        var first=Id(left,"R-1");
        EditReceipt(left,1,first,0,"A","B",input.Condition,"","notes","reason");
        TransitionReceipt(left,1,first,1,"internal","Test",null);
        AddCalibration(left,new("R-1",day,"Demo","internal","Nevyhovuje","CERT"));
        TransitionReceipt(left,1,first,2,"ready","Test",1);
        ReleaseReceipt(left,1,first,3,day,"A","B","NEPOUŽÍVAŤ",true);
        if(SyncReceipts(left,folder,"department",affected)!=default||Directory.Exists(folder))
            throw new Exception("Department published receipt data");
        if(Sync(left)!=default||Sync(right)!=new ExchangeResult(3,2,0))
            throw new Exception("Missing calibration did not defer release");
        AddCalibration(right,new("R-2",day,"Demo","internal","Vyhovuje","OTHER"));
        AddCalibration(right,new("R-1",day,"Demo","internal","Nevyhovuje","CERT"));
        if(Sync(right)!=new ExchangeResult(2,0,0)||Sync(right)!=default)
            throw new Exception("Receipt retry or replay failed");
        var rightFirst=Id(right,"R-1");
        using(var db=Open(right))using(var tx=db.BeginTransaction()){
            var item=Item(db,tx,1,rightFirst);
            if(Long(item,"calibration_id")!=2||Str(item,"release_state")!="failed"||
               Str(item,"release_note")!="NEPOUŽÍVAŤ"||Str(item,"receipt_number")!=number||
               Scalar(db,tx,"SELECT workflow_state FROM receipt") as string!="Čiastočne vydané"||
               Convert.ToInt64(Scalar(db,tx,"SELECT count(*) FROM receipt_work_event"))!=5)
                throw new Exception("Partial release, history or calibration mapping failed");
        }
        TransitionReceipt(right,1,Id(right,"R-2"),1,"cancelled","Test",null);
        Sync(right);
        if(Sync(left)!=new ExchangeResult(1,0,0))throw new Exception("Reverse receipt sync failed");
        using(var db=Open(left))using(var tx=db.BeginTransaction()){
            if(Scalar(db,tx,"SELECT workflow_state FROM receipt") as string!="Vydané")
                throw new Exception("Closed receipt not synchronized");
        }

        var collision=Path.Combine(dir,"collision.db");
        AddInstrument(collision,a);
        AddReceipt(collision,input with{Assets=[a.Asset],Handed="Separate intake"});
        var competing=Path.Combine(dir,"competing");
        SyncReceipts(left,competing,"admin",affected);
        if(SyncReceipts(collision,competing,"workshop",affected).Conflicts==0)
            throw new Exception("Duplicate receipt number overwritten");
        using(var db=Open(collision))using(var tx=db.BeginTransaction()){
            if(Scalar(db,tx,"SELECT handed_by FROM receipt") as string!="Separate intake")
                throw new Exception("Collision changed header");
        }
        var delayed=Path.Combine(dir,"delayed.db");
        AddInstrument(delayed,a);
        if(SyncReceipts(delayed,folder,"workshop",affected).Imported!=0)
            throw new Exception("Incomplete intake accepted");
        AddInstrument(delayed,a with{Asset="R-2"});
        if(SyncReceipts(delayed,folder,"workshop",affected).Imported!=3)
            throw new Exception("Missing instrument retry failed");

        // Both machines share the same old intake, without a synchronization journal.
        string old=Path.Combine(dir,"old.db"),copy=Path.Combine(dir,"copy.db"),legacy=Path.Combine(dir,"legacy");
        AddInstrument(old,a);
        AddReceipt(old,input with{Assets=[a.Asset]});
        using(var db=Open(old))Exec(db,null,"DROP TABLE dev_receipt_changes");
        File.Copy(old,copy);
        TransitionReceipt(old,1,1,0,"internal","Test",null);
        SyncReceipts(old,legacy,"admin",affected);
        if(SyncReceipts(copy,legacy,"workshop",affected)!=new ExchangeResult(1,0,0))
            throw new Exception("Common pre-journal receipt rejected");
        TransitionReceipt(old,1,1,1,"waiting","First",null);
        TransitionReceipt(copy,1,1,1,"waiting","Second",null);
        SyncReceipts(old,legacy,"admin",affected);
        if(SyncReceipts(copy,legacy,"workshop",affected).Conflicts!=1||
           SyncReceipts(old,legacy,"admin",affected).Conflicts!=1)
            throw new Exception("Parallel receipt updates were not isolated");
    }
}
