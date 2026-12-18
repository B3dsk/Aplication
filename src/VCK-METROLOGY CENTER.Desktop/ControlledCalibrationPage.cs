using System.Text.Json;

namespace CckMc.Desktop;
internal sealed partial class MainWindow
{
#if !VCK_DEMO
    bool CanReviewCalibration()=>IsAdmin;
    void RequireCalibrationReview()
    {
        RequireAdmin();
        if(!CanReviewCalibration())throw new UnauthorizedAccessException("Náhľad je dostupný iba administrátorom.");
    }
    string CalibrationDraftFolder=>Path.Combine(root,"calibration-drafts-dev");
    void ControlledCalibrationPage(TableLayoutPanel stack)
    {
        RequireCalibrationReview();
        Put(stack,ActionButton("Späť do Admin zóny",()=>{Navigate("Admin zóna");return Task.CompletedTask;}));
        var intro=WorkspaceCard();
        Put(intro,Heading("Pracovná kalibrácia • DEV"));
        Put(intro,Note("Neschválený merací postup. Body sú orientačné. Bez uvoľnenia výsledku, zmeny evidencie a synchronizácie."));
        Put(stack,intro);
        Put(stack,Heading("Druhy meradiel"));
        var methods=MetricGrid();
        methods.RowCount=1;
        methods.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        void AddMethod(bool micrometer,string code,string name,string ranges)
        {
            var tile=WorkspaceCard();
            tile.Dock=DockStyle.Fill;
            tile.Margin=new Padding(0,0,12,4);
            var image=CalibrationInstrumentArt.LoadEmbeddedPhoto(micrometer);
            var preview=new PictureBox{
                Image=image,SizeMode=PictureBoxSizeMode.Zoom,Height=LogicalToDeviceUnits(124),
                Margin=new Padding(0,0,0,12),AccessibleName=name,TabStop=false
            };
            preview.Disposed+=(_,_)=>image.Dispose();
            Put(tile,preview);
            Put(tile,Heading(code+"   "+name));
            Put(tile,Note(ranges+" mm"));
            var start=ActionButton("Spustiť kalibráciu",()=>StartExampleCalibration(micrometer));
            start.AccessibleName=start.Text+" – "+name;
            start.BackColor=Navy;
            start.ForeColor=Color.White;
            Put(tile,start);
            methods.Controls.Add(tile,micrometer?1:0,0);
        }
        AddMethod(false,"P-11","Posuvné meradlo","0–150 až 0–5 000  /  vlastný rozsah v");
        AddMethod(true,"P-12","Strmeňový mikrometer","0–25  /  25–50  /  50–75  /  75–100");
        Put(stack,methods);
        FitDashboardMetrics(methods,340);
        Put(stack,ActionButton("Načítať lokálny pracovný postup JSON",LoadCalibrationReview));
        ReferenceCatalog(stack);
        var history=WorkspaceCard();Put(history,Heading("Lokálne záznamy kalibrácií"));
        Put(history,ActionButton("Zobraziť posledné záznamy",ShowCalibrationDraftHistory));
        Put(history,Note("Bez synchronizácie s ostatnými PC. Protokol, uvoľnenie výsledku a zmena stavu meradla sú zablokované."));
        Put(stack,history);
    }
    Task StartExampleCalibration(bool micrometer)
    {
        RequireCalibrationReview();
        using var select=new EntryDialog("Rozsah a identifikácia meradla",uiZoom);
        select.InstrumentPreview(micrometer,micrometer?"P-12 • Strmeňový mikrometer":"P-11 • Posuvné meradlo",true);
        var ranges=micrometer?new[]{"0–25","25–50","50–75","75–100"}:
            new[]{150,200,250,300,400,500,600,750,800,1000,1200,1500,2000,2500,3000,4000,5000}.Select(n=>"0–"+n).ToArray();
        select.TextField("instrument","Evidenčné číslo meradla *");
        select.Choice("range",micrometer?"Rozsah [mm] *":"Rozsah [mm] alebo napíšte hornú hranicu, napr. 3500 *",new[]{""}.Concat(ranges),editable:!micrometer);
        if(!micrometer)select.Choice("functions","Funkcie posuvného meradla",["Vonkajšie, vnútorné, hĺbkové a stupňové","Iba vonkajšie"]);
        select.SubmitText("Spustiť kalibráciu");select.PrepareCalibration();
        if(select.ShowDialog(this)!=DialogResult.OK)return Task.CompletedTask;
        string asset=select.Value("instrument");
        if(asset.Length==0)throw new InvalidDataException("Zadajte evidenčné číslo.");
        var parts=select.Value("range").Replace('-','–').Split('–');
        int start=0;
        if(parts.Length>2||parts.Length==2&&!int.TryParse(parts[0],out start)||!int.TryParse(parts[^1],out int end)||end<=start||start<0)
            throw new InvalidDataException("Zadajte rozsah od nuly v celých mm.");
        var all=Standards();
        var program=CalibrationDraftEngine.Example(micrometer,start,end-start);
        if(!micrometer&&select.Value("functions")=="Iba vonkajšie"){
            program=program with{Method="Vonkajšie meranie • DEV"};
            var stage=program.Stages[4];
            program.Stages[4]=stage with{Fields=stage.Fields.Where(x=>!x.Key.StartsWith("s_",StringComparison.Ordinal)).ToArray()};
        }
        BindStandards(program,all,end);
        return RunCalibrationReview(program,JsonSerializer.SerializeToUtf8Bytes(program),$"{start}–{end} mm",asset,all);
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
    Task RunCalibrationReview(CalibrationDraftEngine.Program program,byte[] bytes,string range,string? instrument=null,List<Standard>? catalog=null)
    {
        RequireCalibrationReview();
        if(busy||mirrorWorking||mailWorking){UiLanguage.Message(this,"Prebieha zápis alebo synchronizácia. Skúste znova.");return Task.CompletedTask;}
        CalibrationDraftEngine.ValidateProgram(program);
        string asset="DEMO-"+(program.InstrumentKind=="micrometer"?"MIC":"CAL");
        var snapshot=new Dictionary<string,string>{{"name",program.InstrumentKind=="micrometer"?"Fiktívny mikrometer":"Fiktívne posuvné meradlo"},{"measurement_range",range},{"manufacturer","DEMO"},{"serial","DEMO-0001"}};
        if(instrument!=null){
            asset=instrument;
            snapshot=new(){{"name",program.InstrumentKind=="micrometer"?"Mikrometer":"Posuvné meradlo"},{"measurement_range",range}};
        }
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
                    f.InstrumentPreview(program.InstrumentKind=="micrometer",snapshot["name"]+" • "+range,true);
                    f.ReadField("__asset","Meradlo",asset+" | "+snapshot["name"]+" | "+range);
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
                    try{
                        var next=CalibrationDraftEngine.Advance(draft,draft.Next,values);
                        if(catalog!=null&&next.Next>=4){
                            var current=Standards();
                            foreach(var pair in next.Entries[3].Where(x=>ReferenceKinds.ContainsKey(x.Key))){
                                var chosen=catalog.Single(x=>x.Kind==pair.Key&&x.Display==pair.Value);
                                if(!current.Contains(chosen)||!chosen.Eligible(DateOnly.FromDateTime(DateTime.Today),0))
                                    throw new InvalidDataException("Etalón sa zmenil alebo už nie je platný. Záznam zadržte.");
                                next.Instrument["etalon_"+pair.Key]=JsonSerializer.Serialize(chosen);
                            }
                        }
                        Save(next);draft=next;break;
                    }
                    catch(InvalidDataException ex){UiLanguage.Message(this,ex.Message);}
                }
            }
            UiLanguage.Message(this,"Pracovná kalibrácia DEV dokončená. Bez schváleného výsledku, protokolu alebo zmeny evidencie.");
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
                    lines.Add($"{draft.Asset} | {draft.Instrument.GetValueOrDefault("measurement_range")} | {draft.Definition.Method} | {draft.State} | {draft.Next}/{draft.Definition.Stages.Length} | {doc.RootElement.GetProperty("At").GetDateTimeOffset().ToLocalTime():dd.MM.yyyy HH:mm}");
                    if(draft.Next>=4)lines.AddRange(draft.Entries[3].Where(x=>ReferenceKinds.ContainsKey(x.Key)).Select(x=>ReferenceKinds[x.Key]+" • "+x.Value));
                    if(draft.Reason!=null)lines.Add("Dôvod: "+draft.Reason);
                    if(draft.Next==8)lines.Add("Pripomienky: "+string.Join("; ",draft.Entries[7].Values));
                }catch(Exception){lines.Add("Nečitateľný lokálny záznam.");}
            }
        }
        using var f=new EntryDialog("Lokálne kalibrácie DEV",uiZoom,true);
        if(lines.Count==0)f.ReadField("empty","História","Zatiaľ bez záznamov.");
        else for(int i=0;i<lines.Count;i++)f.ReadField("entry"+i,"DEV",lines[i]);
        f.SubmitText("Zavrieť");f.PrepareCalibration();f.ShowDialog(this);return Task.CompletedTask;
    }
#endif
}
