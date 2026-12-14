namespace CckMc.Desktop;
internal static partial class LocalRecords
{
    static void VerifyRecordExchange(string dir,InstrumentInput input)
    {
        string A=Path.Combine(dir,"a.db"),B=Path.Combine(dir,"b.db"),C=Path.Combine(dir,"c.db");
        var folder=Path.Combine(dir,"records");
        var asset=input.Asset;
        foreach(var path in new[]{A,B,C})AddInstrument(path,input);
        var before=GetProfile(A,asset);
        SaveProfile(A,asset,before,before.Values with{Owner="Nový pracovník"});
        var next=GetProfile(A,asset);
        SaveProfile(A,asset,next,next.Values with{Interval=18});
        bool stale=false;
        try{SaveProfile(A,asset,before,before.Values with{Interval=24});}
        catch(InvalidOperationException){stale=true;}
        if(!stale)throw new Exception("Stale edit accepted");
        var day=new DateOnly(2024,5,10);
        var cal=new CalibrationInput(asset,day,"Demo","internal","Vyhovuje","CERT-01");
        AddCalibration(B,cal with{Date=day.AddDays(-1),Certificate="OLD",Result="Nevyhovuje"});
        AddCalibration(A,cal);
        var pdf=Path.Combine(dir,"doc.pdf");
        File.WriteAllText(pdf,"%PDF-1.4 synthetic");
        Attach(A,asset,1,"certificate","sample",pdf);
        ExchangeResult Sync(string db)=>SyncChanges(db,folder,db==A?"admin":"workshop","");
        if(Sync(A)!=default||Sync(B)!=new ExchangeResult(4,0,0)||Sync(A)!=new ExchangeResult(1,0,0)||Sync(B)!=default)
            throw new Exception("Exchange replay failed");
        if(GetProfile(A,asset)!=GetProfile(B,asset))throw new Exception("Revision mismatch");
        using(var db=Open(B))
        using(var c=Cmd(db,null,"SELECT COUNT(*) FROM local_attachment a JOIN calibration c ON a.calibration_id=c.id WHERE c.id=2 AND c.certificate_number='CERT-01'"))
            if(Convert.ToInt64(c.ExecuteScalar())!=1)throw new Exception("Wrong calibration link");
        using(var db=Open(A))
        using(var c=Cmd(db,null,"SELECT metrological_state FROM instrument"))
            if(c.ExecuteScalar() as string!="valid")throw new Exception("Historical sync changed current state");
        if(SyncChanges(C,folder,"department","Other")!=default||GetProfile(C,asset)!=before)
            throw new Exception("Department scope failed");
        var file=Directory.GetFiles(folder,"*.bin",SearchOption.AllDirectories).Single();
        File.WriteAllText(file,"changed");
        if(SyncChanges(C,folder,"department","Demo")!=new ExchangeResult(4,0,1))
            throw new Exception("Corrupt attachment accepted");
        File.Copy(pdf,file,true);
        if(SyncChanges(C,folder,"department","Demo")!=new ExchangeResult(1,0,0))
            throw new Exception("Attachment retry failed");
        AddCalibration(A,cal with{Date=day.AddDays(1),Certificate="SAME",Result="Vyhovuje"});
        AddCalibration(B,cal with{Date=day.AddDays(1),Certificate="SAME",Result="Nevyhovuje"});
        Sync(A);
        var affected=new HashSet<string>();
        if(SyncChanges(B,folder,"workshop","",affected).Conflicts!=1||!affected.Contains(asset))
            throw new Exception("Concurrent calibration not flagged");
        using(var db=Open(B))
        using(var c=Cmd(db,null,"SELECT metrological_state FROM instrument"))
            if(c.ExecuteScalar() as string!="failed")throw new Exception("Conflicting calibration changed state");
        var common=GetProfile(B,asset);
        SaveProfile(A,asset,common,common.Values with{Owner="A"});
        SaveProfile(B,asset,common,common.Values with{Owner="B"});
        Sync(A);
        if(Sync(B).Conflicts!=2||Sync(A).Conflicts!=2||SyncChanges(C,folder,"department","Demo").Conflicts!=4||
           GetProfile(A,asset).Values.Owner!="A"||GetProfile(B,asset).Values.Owner!="B"||GetProfile(C,asset)!=common)
            throw new Exception("Concurrent edits overwrote local data");
    }
}
