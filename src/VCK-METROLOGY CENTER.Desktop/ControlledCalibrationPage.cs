using System.Text.Json;

namespace CckMc.Desktop;
internal sealed partial class MainWindow
{
#if !VCK_DEMO
    bool CanReviewCalibration()=>IsAdmin&&string.Equals(currentUser.Name,"admin",StringComparison.OrdinalIgnoreCase);
    void RequireCalibrationReview()
    {
        RequireAdmin();
        if(!CanReviewCalibration())throw new UnauthorizedAccessException("Náhľad je dostupný iba účtu admin.");
    }
    string CalibrationDraftFolder=>Path.Combine(root,"calibration-drafts-dev");
    // Photo is supplied internally, not redistributed through the public repository.
    string InstrumentPhotoPath(bool micrometer)
    {
        string filename=micrometer?"P12-micrometer.png":"P11-caliper.png";
        var installed=Path.Combine(root,"CalibrationAssets",filename);
        if(File.Exists(installed))return installed;
        var local=Path.Combine(AppContext.BaseDirectory,"CalibrationAssets",filename);
        if(File.Exists(local))return local;
        if(!string.IsNullOrWhiteSpace(syncFolder)){
            var shared=Path.Combine(syncFolder,"CalibrationAssets",filename);
            if(File.Exists(shared))return shared;
        }
        return installed;
    }
    Task PreviewCalibrationPhotos()
    {
        RequireCalibrationReview();
        using var form=new EntryDialog("Kontrola fotografií meradiel – DEV",uiZoom,true);
        foreach(var micrometer in new[]{false,true}){
            string path=InstrumentPhotoPath(micrometer);
            string caption=micrometer?"P-12 • Strmeňový mikrometer":"P-11 • Posuvné meradlo";
            form.InstrumentPreview(micrometer,caption,path);
            using var photo=CalibrationInstrumentArt.LoadPhoto(path);
            form.ReadField(micrometer?"p12":"p11",caption,photo!=null?$"Načítané • {photo.Width} × {photo.Height} px":"Fotografia chýba alebo sa nedá načítať.");
        }
        form.SubmitText("Zavrieť");form.PrepareCalibration();form.ShowDialog(this);
        return Task.CompletedTask;
    }
    void ControlledCalibrationPage(TableLayoutPanel stack)
    {
        RequireCalibrationReview();
        Put(stack,ActionButton("Späť do Admin zóny",()=>{Navigate("Admin zóna");return Task.CompletedTask;}));
        var intro=WorkspaceCard();
        Put(intro,Heading("Calibration Engine – odborný náhľad DEV"));
        Put(intro,Note("Výlučne fiktívne meradlá. Pracovné kroky a výpočty na odborné posúdenie. Nejde o schválený kalibračný postup. Nácvik nemení evidenciu, kalibračné termíny, certifikáty ani SharePoint."));
        Put(stack,intro);
        var methods=WorkspaceCard();Put(methods,Heading("Druhy meradiel"));
        Put(methods,ActionButton("Posuvné meradlá – ukážka",()=>StartExampleCalibration(false)));
        Put(methods,ActionButton("Strmeňové mikrometre – ukážka",()=>StartExampleCalibration(true)));
        Put(methods,ActionButton("Skontrolovať fotografie P-11 a P-12",PreviewCalibrationPhotos));
        Put(methods,ActionButton("Načítať lokálny pracovný postup JSON",LoadCalibrationReview));
        Put(stack,methods);
        var refs=WorkspaceCard();Put(refs,Heading("Etalóny – fiktívny katalóg"));
        Put(refs,Note("DEMO-BLOCKS: koncové mierky | DEMO-BALL: guľôčka | DEMO-FLAT: rovinná mierka | DEMO-FORCE: silomer | DEMO-ROLLER: valček | DEMO-STEP: stupňová mierka."));
        Put(refs,Note("Simulovaná platnosť: tieto položky sú určené výlučne na nácvik. Reálna evidencia, korekcie a certifikáty ešte nie sú zavedené."));
        Put(stack,refs);
        var history=WorkspaceCard();Put(history,Heading("Lokálne záznamy nácviku"));
        Put(history,ActionButton("Zobraziť posledné záznamy",ShowCalibrationDraftHistory));
        Put(history,Note("Bez synchronizácie s ostatnými PC. Protokol, uvoľnenie výsledku a zmena stavu meradla sú zablokované."));
        Put(stack,history);
    }
    Task StartExampleCalibration(bool micrometer)
    {
        RequireCalibrationReview();
        using var select=new EntryDialog("Ukážkový rozsah meradla",uiZoom);
        select.InstrumentPreview(micrometer,micrometer?"P-12 • Strmeňový mikrometer":"P-11 • Posuvné meradlo",InstrumentPhotoPath(micrometer));
        var ranges=micrometer?new[]{"0–25","25–50","50–75","75–100"}:new[]{"0–150","0–300"};
        select.Choice("range","Rozsah [mm] *",new[]{""}.Concat(ranges));
        select.SubmitText("Začať nácvik");select.PrepareCalibration();
        if(select.ShowDialog(this)!=DialogResult.OK)return Task.CompletedTask;
        var parts=select.Value("range").Split('–').Select(int.Parse).ToArray();
        var program=CalibrationDraftEngine.Example(micrometer,parts[0],parts[1]-parts[0]);
        return RunCalibrationReview(program,JsonSerializer.SerializeToUtf8Bytes(program),select.Value("range"));
    }
    Task LoadCalibrationReview()
    {
        RequireCalibrationReview();
        using var picker=new OpenFileDialog{Title="Vyberte lokálnu pracovnú definíciu",Filter="Definícia JSON|*.json",CheckFileExists=true};
        if(picker.ShowDialog(this)!=DialogResult.OK)return Task.CompletedTask;
        var info=new FileInfo(picker.FileName);
        if(info.Length>512*1024)throw new InvalidDataException("Príliš veľká definícia postupu.");
        var bytes=File.ReadAllBytes(info.FullName);
        var program=JsonSerializer.Deserialize<CalibrationDraftEngine.Program>(bytes)??throw new InvalidDataException("Neplatný postup.");
        return RunCalibrationReview(program,bytes,"Podľa lokálneho pracovného návrhu");
    }
    Task RunCalibrationReview(CalibrationDraftEngine.Program program,byte[] bytes,string range)
    {
        RequireCalibrationReview();
        if(busy||mirrorWorking||mailWorking){UiLanguage.Message(this,"Prebieha zápis alebo synchronizácia. Skúste znova.");return Task.CompletedTask;}
        CalibrationDraftEngine.ValidateProgram(program);
        string asset="DEMO-"+(program.InstrumentKind=="micrometer"?"MIC":"CAL");
        var snapshot=new Dictionary<string,string>{{"name",program.InstrumentKind=="micrometer"?"Fiktívny mikrometer":"Fiktívne posuvné meradlo"},{"measurement_range",range},{"manufacturer","DEMO"},{"serial","DEMO-0001"}};
        var draft=CalibrationDraftEngine.Start(program,CalibrationDraftEngine.Hash(bytes),currentUser.Name,asset,snapshot);
        var folder=Path.Combine(CalibrationDraftFolder,draft.Id);Directory.CreateDirectory(folder);
        void Save(CalibrationDraftEngine.Draft value)
        {
            var file=Path.Combine(folder,DateTime.UtcNow.ToString("yyyyMMddHHmmssfffffff")+"-"+Guid.NewGuid().ToString("N")+".json");
            using var stream=new FileStream(file,FileMode.CreateNew,FileAccess.Write,FileShare.None);
            JsonSerializer.Serialize(stream,new{At=DateTimeOffset.UtcNow,Record=value});
        }
        Save(draft);busy=true;
        try{
            while(draft.Next<program.Stages.Length){
                RequireCalibrationReview();
                var stage=program.Stages[draft.Next];
                var values=new Dictionary<string,string>();
                while(true){
                    using var f=new EntryDialog($"DEV • krok {draft.Next+1}/{program.Stages.Length} – {stage.Caption}",uiZoom);
                    f.InstrumentPreview(program.InstrumentKind=="micrometer",snapshot["name"]+" • "+range,InstrumentPhotoPath(program.InstrumentKind=="micrometer"));
                    f.ReadField("__asset","Fiktívne meradlo",asset+" | "+snapshot["name"]+" | "+range);
                    if(stage.Id=="evaluation"||stage.Id=="review"){
                        var calc=CalibrationDraftEngine.PreviewCalculations(draft);
                        if(calc.Length>0){int index=0;foreach(var line in calc.Split(Environment.NewLine))f.ReadField("__calc"+index++,"Výpočet bez schválenej tolerancie",line);}
                    }
                    foreach(var field in stage.Fields){
                        var label=field.Label+" *";var value=values.GetValueOrDefault(field.Key,"");
                        if(field.Kind=="choice")f.Choice(field.Key,label,new[]{""}.Concat(field.Choices!),value);
                        else if(field.Kind=="check")f.Choice(field.Key,label,["","Potvrdené","Nevyhovuje"],value);
                        else f.TextField(field.Key,label,value);
                    }
                    f.SubmitText("Overiť a pokračovať");f.PrepareCalibration(true);
                    var action=f.ShowDialog(this);
                    if(action==DialogResult.Yes){
                        values=stage.Fields.ToDictionary(x=>x.Key,x=>f.Value(x.Key));
                        using var stop=new EntryDialog("Zadržanie rozpracovaného záznamu",uiZoom);
                        stop.TextField("reason","Dôvod *");stop.SubmitText("Zadržať");stop.PrepareCalibration();
                        if(stop.ShowDialog(this)!=DialogResult.OK)continue;
                        draft=CalibrationDraftEngine.Hold(draft,stop.Value("reason"));Save(draft);return Task.CompletedTask;
                    }
                    if(action!=DialogResult.OK){
                        // Cancel/X/Escape are terminal; never open a second modal dialog.
                        draft=CalibrationDraftEngine.Cancel(draft);Save(draft);return Task.CompletedTask;
                    }
                    values=stage.Fields.ToDictionary(x=>x.Key,x=>f.Value(x.Key));
                    try{var next=CalibrationDraftEngine.Advance(draft,draft.Next,values);Save(next);draft=next;break;}
                    catch(InvalidDataException ex){UiLanguage.Message(this,ex.Message);}
                }
            }
            UiLanguage.Message(this,"DEV nácvik dokončený. Bez schváleného výsledku, protokolu alebo zmeny evidencie.");
        }finally{busy=false;}
        return Task.CompletedTask;
    }
    Task ShowCalibrationDraftHistory()
    {
        RequireCalibrationReview();
        var lines=new List<string>();
        if(Directory.Exists(CalibrationDraftFolder)){
            foreach(var dir in Directory.EnumerateDirectories(CalibrationDraftFolder).OrderByDescending(Directory.GetLastWriteTimeUtc).Take(50)){
                var file=Directory.EnumerateFiles(dir,"*.json").OrderByDescending(x=>x,StringComparer.Ordinal).FirstOrDefault();if(file==null)continue;
                try{
                    using var doc=JsonDocument.Parse(File.ReadAllBytes(file));
                    var draft=doc.RootElement.GetProperty("Record").Deserialize<CalibrationDraftEngine.Draft>()!;
                    lines.Add($"{draft.Definition.Method} | {draft.State} | {draft.Next}/{draft.Definition.Stages.Length} | {doc.RootElement.GetProperty("At").GetDateTimeOffset().ToLocalTime():dd.MM.yyyy HH:mm}");
                    if(draft.Reason!=null)lines.Add("Dôvod: "+draft.Reason);
                    if(draft.Next==8)lines.Add("Pripomienky: "+string.Join("; ",draft.Entries[7].Values));
                }catch(Exception){lines.Add("Nečitateľný lokálny záznam.");}
            }
        }
        using var f=new EntryDialog("Lokálne DEV nácviky",uiZoom,true);
        if(lines.Count==0)f.ReadField("empty","História","Zatiaľ bez záznamov.");
        else for(int i=0;i<lines.Count;i++)f.ReadField("entry"+i,"DEV",lines[i]);
        f.SubmitText("Zavrieť");f.PrepareCalibration();f.ShowDialog(this);return Task.CompletedTask;
    }
#endif
}
