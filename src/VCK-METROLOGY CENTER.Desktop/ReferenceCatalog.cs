#if !VCK_DEMO
using System.Text.Json;
using System.Globalization;
namespace CckMc.Desktop;
internal sealed partial class MainWindow
{
    static readonly Dictionary<string,string> ReferenceKinds=new(){
        ["blocks"]="Koncové mierky / dĺžkový etalón",["roller"]="Valček",["shift"]="Stupňová mierka",
        ["ball"]="Guľôčka",["flat"]="Rovinná mierka",["force_ref"]="Silomer"};
    sealed record Standard(string Id,string Kind,string Serial,string Lab,string Certificate,DateOnly Calibrated,
        DateOnly Until,string Scope,int Reach,string Approval,string Editor)
    {
        public bool Eligible(DateOnly day,int end)=>Approval.Length>0&&Calibrated<=day&&day<=Until&&(Kind!="blocks"||Reach>=end);
        public string Display=>$"{Id} · {Serial} · {Certificate} · do {Until:dd.MM.yyyy}";
    }
    string StandardsFile=>Path.Combine(CalibrationDraftFolder,"etalony.json");
    List<Standard> Standards()=>File.Exists(StandardsFile)?
        JsonSerializer.Deserialize<List<Standard>>(File.ReadAllBytes(StandardsFile))??throw new InvalidDataException("Nečitateľný katalóg."):[];
    void ReferenceCatalog(TableLayoutPanel stack)
    {
        var card=WorkspaceCard();
        Put(card,Heading("Katalóg etalónov"));
        Put(card,Note("Lokálne na tomto PC. Zadajte údaje podľa certifikátu a interného schválenia. VCK neoveruje akreditáciu ani pravosť dokladov."));
        Put(card,ActionButton("+ Pridať etalón",()=>EditStandard(null)));
        var today=DateOnly.FromDateTime(DateTime.Today);
        foreach(var s in Standards().OrderBy(x=>x.Id)){
            var status=s.Until<today?"Po termíne":s.Eligible(today,0)?"Interne schválený":"Blokovaný";
            Put(card,ActionButton($"{s.Id}   ·   {ReferenceKinds[s.Kind]}   ·   {status}   ·   {s.Until:dd.MM.yyyy}   ·   Upraviť",()=>EditStandard(s)));
        }
        Put(stack,card);
    }
    Task EditStandard(Standard? old)
    {
        RequireCalibrationReview();
        using var f=new EntryDialog("Katalóg etalónov • DEV",uiZoom);
        if(old==null)f.TextField("id","Evidenčné číslo *");
        else f.ReadField("id","Evidenčné číslo",old.Id);
        f.Choice("category","Druh *",new[]{""}.Concat(ReferenceKinds.Values),old==null?"":ReferenceKinds[old.Kind]);
        f.TextField("serial","Výrobné číslo / číslo súpravy *",old?.Serial??"");
        f.TextField("lab","Laboratórium a číslo akreditácie / doklad nadväznosti *",old?.Lab??"");
        f.TextField("cert","Číslo kalibračného certifikátu *",old?.Certificate??"");
        f.TextField("date","Dátum kalibrácie (dd.MM.rrrr) *",old?.Calibrated.ToString("dd.MM.yyyy")??"");
        f.TextField("until","Interný termín ďalšej kalibrácie (dd.MM.rrrr) *",old?.Until.ToString("dd.MM.yyyy")??"");
        f.TextField("scope","Rozsah, jednotky, neistota a odkaz na korekcie *",old?.Scope??"");
        f.TextField("reach","Len dĺžkový etalón – horná hranica [celé mm]",old?.Reach.ToString()??"");
        f.TextField("proof","Interné schválenie – kto a číslo dokladu (prázdne = blokovať)",old?.Approval??"");
        f.SubmitText("Uložiť etalón");f.PrepareCalibration();
        string Need(string key)=>f.Value(key) is {Length:>0} v?v:throw new InvalidDataException("Vyplňte povinné polia.");
        DateOnly Date(string key)=>DateOnly.TryParseExact(Need(key),"d.M.yyyy",CultureInfo.InvariantCulture,DateTimeStyles.None,out var d)?d:throw new InvalidDataException("Skontrolujte dátum, napr. 05.03.2026.");
        while(f.ShowDialog(this)==DialogResult.OK){
            try{
                RequireCalibrationReview();
                var id=old?.Id??Need("id");
                var category=Need("category");
                var key=ReferenceKinds.Single(x=>x.Value==category).Key;
                int reach=0;
                if(key=="blocks"&&(!int.TryParse(f.Value("reach"),out reach)||reach<=0))throw new InvalidDataException("Doplňte hornú hranicu v mm.");
                var s=new Standard(id,key,Need("serial"),Need("lab"),Need("cert"),Date("date"),Date("until"),Need("scope"),reach,f.Value("proof"),currentUser.Name);
                if(s.Calibrated>DateOnly.FromDateTime(DateTime.Today)||s.Until<s.Calibrated)throw new InvalidDataException("Skontrolujte poradie dátumov a dátum kalibrácie.");
                if(s.Display.Length>500)throw new InvalidDataException("Skráťte identifikačné údaje etalónu.");
                Directory.CreateDirectory(CalibrationDraftFolder);
                using(var guard=File.Open(StandardsFile+".lock",FileMode.OpenOrCreate,FileAccess.Write,FileShare.None)){
                    var all=Standards();
                    var match=all.SingleOrDefault(x=>x.Id.Equals(id,StringComparison.OrdinalIgnoreCase));
                    if(match!=old)throw new InvalidDataException("Číslo už existuje alebo sa záznam zmenil.");
                    if(old!=null)all.Remove(old);
                    all.Add(s);
                    AtomicText(StandardsFile,JsonSerializer.Serialize(all));
                }
                Navigate("Interná kalibrácia DEV");break;
            }catch(InvalidDataException ex){UiLanguage.Message(this,ex.Message);}
        }
        return Task.CompletedTask;
    }
    static void VerifyStandards()
    {
        var day=DateOnly.FromDateTime(DateTime.Today);
        var all=ReferenceKinds.Keys.Select(k=>new Standard(k,k,"S","L","C",day.AddDays(-1),day,"mm",5000,"A","T")).ToList();
        var sample=all.Single(x=>x.Kind=="blocks");
        if(sample.Eligible(day,5001)||sample.Eligible(day.AddDays(1),100)||(sample with{Approval=""}).Eligible(day,100))
            throw new InvalidOperationException("Etalón – kontrola rozsahu a platnosti.");
        foreach(bool mic in new[]{true,false}){
            int end=mic?25:5000;
            var p=BindStandards(CalibrationDraftEngine.Example(mic,0,end),all,end);
            CalibrationDraftEngine.ValidateProgram(p);
            if(p.Stages[3].Fields.Where(x=>x.Kind=="choice").Any(x=>x.Choices!.Single()!=all.Single(a=>a.Kind==x.Key).Display))
                throw new InvalidOperationException("Etalón – nesprávny druh.");
        }
    }
    static CalibrationDraftEngine.Program BindStandards(CalibrationDraftEngine.Program program,List<Standard> all,int end)
    {
        var stage=program.Stages.Single(x=>x.Id=="references");
        var missing=new List<string>();
        for(int i=0;i<stage.Fields.Length;i++){
            var field=stage.Fields[i];
            if(!ReferenceKinds.TryGetValue(field.Key,out var name))continue;
            var choices=all.Where(s=>s.Kind==field.Key&&s.Eligible(DateOnly.FromDateTime(DateTime.Today),end)).Select(s=>s.Display).ToArray();
            if(choices.Length==0)missing.Add(name);
            stage.Fields[i]=field with{Label=name,Choices=choices};
        }
        if(missing.Count>0)throw new InvalidDataException("Chýbajú použiteľné etalóny pre tento rozsah: "+string.Join(", ",missing));
        return program;
    }
}
#endif
