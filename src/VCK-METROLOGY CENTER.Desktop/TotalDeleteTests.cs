using Microsoft.Data.Sqlite;
namespace CckMc.Desktop;
internal static partial class LocalRecords
{
    static void VerifyTotalDelete(string dir,InstrumentInput input)
    {
        var path=Path.Combine(dir,"delete.db");
        var accounts=new AccountStore(Path.Combine(dir,"delete-users.db"));
        const string password="SyntheticTest";
        accounts.Bootstrap("DemoAdmin",password);
        accounts.Create("DemoAdmin",new("DemoShop","workshop","",true),password);
        var original=SessionActor;
        try{
            SessionActor="DemoShop";
            foreach(var asset in new[]{"A","B","C"})AddInstrument(path,input with{Asset=asset});
            var shared=Path.Combine(dir,"delete-share");
            SyncNewInstruments(path,shared,"admin","");
            var today=DateOnly.FromDateTime(DateTime.Today);
            AddReceipt(path,new(["A","B"],today,"Demo","Demo","Interná kalibrácia","Bez zjavného poškodenia","",""));
            AddCalibration(path,new("A",today,"Demo","internal","Vyhovuje","CERT"));
            var file=Path.Combine(dir,"demo.pdf");
            File.WriteAllText(file,"%PDF-synthetic");
            Attach(path,"A",null,"certificate","",file);
            SyncChanges(path,shared,"admin","");
            SyncReceipts(path,shared,"admin",new HashSet<string>());
            var targets=DeleteCandidates(path).Where(i=>i.Asset!="B").ToArray();
            void Denied(string pass){
                try{TotalDelete(path,accounts,pass,targets);}
                catch(UnauthorizedAccessException){return;}
                throw new Exception("Unauthorized deletion");
            }
            Denied(password);
            SessionActor="DemoAdmin";
            Denied("invalid");
            using(var db=Open(path))Exec(db,null,"CREATE TRIGGER fail_delete BEFORE DELETE ON instrument BEGIN SELECT RAISE(ABORT,'rollback test'); END;");
            try{TotalDelete(path,accounts,password,targets);throw new Exception("Expected rollback");}
            catch(SqliteException ex) when(ex.Message.Contains("rollback test")){}
            using(var db=Open(path)){
                using var check=Cmd(db,null,"SELECT (SELECT count(*) FROM instrument)=3 AND (SELECT count(*) FROM local_attachment)=1 AND (SELECT count(*) FROM receipt_work_event)=2");
                if((long)check.ExecuteScalar()! !=1)throw new Exception("Partial delete");
                Exec(db,null,"DROP TRIGGER fail_delete");
            }
            TotalDelete(path,accounts,password,targets);
            if(SyncNewInstruments(path,shared,"admin","")!=default||DeleteCandidates(path) is not [{Asset:"B"}])
                throw new Exception("Wrong selection or sync restored deleted records");
            if(SyncChanges(path,shared,"admin","")!=default ||
               SyncReceipts(path,shared,"admin",new HashSet<string>())!=default)
                throw new Exception("Stale records replayed");
            // A second PC with no local deletion audit must honor shared deletion evidence
            // for absent assets, without suppressing unknown or still-existing assets.
            var clean=Path.Combine(dir,"clean-delete.db");
            var sharedDeleted=new HashSet<string>();
            SyncImportedCatalogue(path,shared,"admin","");
            SyncImportedCatalogue(clean,shared,"admin","",null,sharedDeleted);
            SyncNewInstruments(clean,shared,"admin","",sharedDeleted);
            var diagnostics=new List<string>();
            if(!sharedDeleted.Contains("A")||SyncChanges(clean,shared,"admin","",null,sharedDeleted,diagnostics)!=default||!diagnostics.Any(s=>s.Contains("Historické zmeny")))
                throw new Exception("Shared deletion evidence not honored for missing asset");
            if(SyncChanges(clean,shared,"admin","").Conflicts==0)throw new Exception("Missing asset silently suppressed without deletion evidence");
            AddInstrument(clean,input with{Asset="A"});
            SyncChanges(clean,shared,"admin","",null,sharedDeleted);
            if(!DeleteCandidates(clean).Any(x=>x.Asset=="A"))throw new Exception("Live asset automatically deleted");
            using var conn=Open(path);
            using var verify=Cmd(conn,null,"""
                SELECT NOT EXISTS(SELECT 1 FROM calibration) AND NOT EXISTS(SELECT 1 FROM local_attachment)
                  AND (SELECT count(*) FROM audit_log WHERE action='total-delete' AND actor='DemoAdmin')=2
                  AND (SELECT quantity FROM receipt)=1 AND (SELECT count(*) FROM receipt_work_event)=1
                  AND NOT EXISTS(SELECT 1 FROM pragma_foreign_key_check)
                """);
            if((long)verify.ExecuteScalar()! !=1)throw new Exception("Deletion integrity");
            try{Exec(conn,null,"DELETE FROM receipt_work_event");throw new Exception("History guard missing");}
            catch(SqliteException ex) when(ex.SqliteErrorCode==19){}
        }finally{SessionActor=original;}
    }
}
