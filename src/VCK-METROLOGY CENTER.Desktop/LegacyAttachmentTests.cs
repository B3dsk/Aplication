namespace CckMc.Desktop;
internal static partial class LocalRecords
{
    internal static void VerifyLegacyAttachmentSync()
    {
        var dir=Path.Combine(Path.GetTempPath(),"vck-legacy-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(dir);
        try{
            var a=Path.Combine(dir,"a.db");var b=Path.Combine(dir,"b.db");var shared=Path.Combine(dir,"share");
            var input=new InstrumentInput("LEGACY","Test","Maker","","","Demo","0–10","Test","Demo","Test","active","none","","",null,null,null);
            AddInstrument(a,input);AddInstrument(b,input);
            var pdf=Path.Combine(dir,"old.pdf");File.WriteAllText(pdf,"%PDF-1.4 synthetic");
            Attach(a,input.Asset,null,"certificate","legacy",pdf);
            using(var db=Open(a))Exec(db,null,"DELETE FROM dev_changes");
            if(SyncChanges(a,shared,"admin","")!=default||SyncChanges(b,shared,"workshop","").Imported!=1||SyncChanges(b,shared,"workshop","")!=default)
                throw new Exception("Legacy document exchange");
            using(var db=Open(b))using(var cmd=Cmd(db,null,"SELECT COUNT(*) FROM local_attachment"))
                if(Convert.ToInt32(cmd.ExecuteScalar())!=1)throw new Exception("Legacy document duplicate");
        }finally{Directory.Delete(dir,true);}
    }
}
