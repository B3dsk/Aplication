using System.Data;
using System.Text.Json;

namespace CckMc.Desktop;

internal sealed partial class MainWindow
{
#if !VCK_DEMO
    void ControlledCalibrationPage(TableLayoutPanel stack)
    {
        RequireAdmin();
        Put(stack,ActionButton("Späť do Admin zóny",()=>{Navigate("Admin zóna");return Task.CompletedTask;}));
        Put(stack,Heading("Interná kalibrácia – izolovaný DEV nácvik"));
        Put(stack,Note("Posuvné meradlá a vonkajšie mikrometre. Používajte výhradne schválené anonymizované testovacie dáta. Metóda, meracie body, etalóny a rozhodovacie pravidlá musia byť riadene schválené pred zavedením do prevádzky."));
        Put(stack,Note("Prototyp postupuje po povinných krokoch. Neukladá výsledok do evidencie meradiel, nemení kalibračné termíny, nevydáva protokol a nemení synchronizačné jadro."));
        Put(stack,ActionButton("Načítať lokálny skúšobný postup a začať nácvik",StartControlledCalibrationDraft));
    }
    Task StartControlledCalibrationDraft()
    {
        RequireAdmin();
        if(testMode||busy||mirrorWorking||mailWorking)return Task.CompletedTask;
        if(MessageBox.Show(this,"Iba anonymizovaná DEV evidencia, nie skutočná kalibrácia. Pokračovať?","Interná kalibrácia DEV",MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return Task.CompletedTask;
        using var picker=new OpenFileDialog{Title="Vyberte lokálnu definíciu skúšobného postupu",Filter="Definícia JSON|*.json",CheckFileExists=true};
        if(picker.ShowDialog(this)!=DialogResult.OK)return Task.CompletedTask;
        var info=new FileInfo(picker.FileName);
        if(info.Length>512*1024)throw new InvalidDataException("Príliš veľká definícia postupu.");
        var bytes=File.ReadAllBytes(info.FullName);
        var program=JsonSerializer.Deserialize<CalibrationDraftEngine.Program>(bytes)??throw new InvalidDataException("Neplatný postup.");
        CalibrationDraftEngine.ValidateProgram(program);
        if(!File.Exists(Database))throw new InvalidOperationException("Najprv pripravte anonymizovanú evidenciu.");
        var instruments=Query("SELECT asset_id,name,manufacturer,model,serial,measurement_range FROM instrument WHERE metrological_state<>'retired' ORDER BY asset_id");
        var ids=instruments.Rows.Cast<DataRow>().Select(r=>Convert.ToString(r["asset_id"])??"").Where(s=>s!="").ToArray();
        if(ids.Length==0)throw new InvalidOperationException("Evidencia neobsahuje meradlá.");
        using var select=new EntryDialog("Výber meradla – DEV",uiZoom);
        select.Section("Identifikácia");
        select.ReadField("method","Skúšobný postup",program.Method+" / "+program.Version);
        select.Choice("asset","Asset Number *",new[]{""}.Concat(ids));
        select.SubmitText("Začať nácvik");
        if(select.ShowDialog(this)!=DialogResult.OK)return Task.CompletedTask;
        string asset=select.Value("asset");
        var row=instruments.Rows.Cast<DataRow>().Single(r=>Convert.ToString(r["asset_id"])==asset);
        var snapshot=instruments.Columns.Cast<DataColumn>().ToDictionary(c=>c.ColumnName,c=>Convert.ToString(row[c])??"");
        var draft=CalibrationDraftEngine.Start(program,CalibrationDraftEngine.Hash(bytes),currentUser.Name,asset,snapshot);
        // Keep this entirely outside the synchronized dataset and backup selection.
        var folder=Path.Combine(root,"calibration-drafts-dev",draft.Id);
        Directory.CreateDirectory(folder);
        void Save(CalibrationDraftEngine.Draft value)
        {
            var file=Path.Combine(folder,DateTime.UtcNow.ToString("yyyyMMddHHmmssfffffff")+"-"+Guid.NewGuid().ToString("N")+".json");
            using var stream=new FileStream(file,FileMode.CreateNew,FileAccess.Write,FileShare.None);
            JsonSerializer.Serialize(stream,new{At=DateTimeOffset.UtcNow,Record=value});
        }
        Save(draft);
        busy=true;
        try{
            while(draft.Next<program.Stages.Length){
                var stage=program.Stages[draft.Next];
                using var f=new EntryDialog($"DEV • krok {draft.Next+1}/{program.Stages.Length} – {stage.Caption}",uiZoom);
                f.Section(stage.Caption);
                f.ReadField("__asset","Meradlo z evidencie",asset+" | "+snapshot["name"]+" | "+snapshot["manufacturer"]+" | "+snapshot["measurement_range"]);
                foreach(var field in stage.Fields){
                    var label=field.Label+" *";
                    if(field.Kind=="choice")f.Choice(field.Key,label,new[]{""}.Concat(field.Choices!));
                    else if(field.Kind=="check")f.Choice(field.Key,label,["","Potvrdené","Nevyhovuje"]);
                    else f.TextField(field.Key,label);
                }
                f.SubmitText("Overiť a pokračovať");
                if(f.ShowDialog(this)!=DialogResult.OK){
                    using var stop=new EntryDialog("Zadržanie rozpracovaného záznamu",uiZoom);
                    stop.Section("Dôvod zastavenia");stop.TextField("reason","Dôvod *");stop.SubmitText("Zadržať");
                    if(stop.ShowDialog(this)!=DialogResult.OK)continue;
                    draft=CalibrationDraftEngine.Hold(draft,stop.Value("reason"));Save(draft);return Task.CompletedTask;
                }
                var values=stage.Fields.ToDictionary(x=>x.Key,x=>f.Value(x.Key));
                try{var next=CalibrationDraftEngine.Advance(draft,draft.Next,values);Save(next);draft=next;}
                catch(InvalidDataException ex){UiLanguage.Message(this,ex.Message);}
            }
            UiLanguage.Message(this,"DEV nácvik dokončený. Bez schváleného výsledku, protokolu alebo zmeny evidencie.");
        }finally{busy=false;}
        return Task.CompletedTask;
    }
#endif
}
