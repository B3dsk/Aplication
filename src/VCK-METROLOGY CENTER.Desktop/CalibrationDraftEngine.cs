using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;

namespace CckMc.Desktop;

// Isolated DEV workflow. Method definitions are loaded locally, not bundled
// with the public repository. This module cannot release a calibration result.
internal static class CalibrationDraftEngine
{
    internal sealed record Field(string Key,string Label,string Kind,decimal? Min=null,decimal? Max=null,string[]? Choices=null);
    internal sealed record Stage(string Id,string Caption,Field[] Fields);
    internal sealed record Program(string Method,string Version,string InstrumentKind,Stage[] Stages);
    internal sealed record Draft(string Id,string Actor,string Asset,string ProgramHash,Program Definition,
        Dictionary<string,string> Instrument,int Next,string State,Dictionary<string,string>[] Entries,string? Reason);
    internal static readonly string[] RequiredStages=["identity","inspection","environment-start","references","measurements","environment-end","evaluation","review"];
    internal static string Hash(byte[] bytes)=>Convert.ToHexString(SHA256.HashData(bytes));
    static string Require(string? s){if(string.IsNullOrWhiteSpace(s)||s.Length>500)throw new InvalidDataException("Chýbajúci alebo neplatný údaj.");return s.Trim();}
    internal static void ValidateProgram(Program p)
    {
        Require(p.Method);Require(p.Version);
        if(p.InstrumentKind is not ("caliper" or "micrometer"))throw new InvalidDataException("Nepodporovaný typ meradla.");
        if(p.Stages==null||!p.Stages.Select(x=>x.Id).SequenceEqual(RequiredStages))throw new InvalidDataException("Neúplný alebo nesprávne zoradený merací postup.");
        foreach(var s in p.Stages){
            Require(s.Caption);
            if(s.Fields==null||s.Fields.Length is <1 or >250||s.Fields.Select(f=>f.Key).Distinct(StringComparer.Ordinal).Count()!=s.Fields.Length)
                throw new InvalidDataException("Neplatné povinné polia kroku.");
            foreach(var f in s.Fields){
                Require(f.Key);Require(f.Label);
                if(f.Key.StartsWith("__",StringComparison.Ordinal))throw new InvalidDataException("Rezervovaný názov poľa.");
                if(f.Kind is not ("text" or "number" or "choice" or "check")||f.Min>f.Max)throw new InvalidDataException("Neplatná definícia poľa.");
                if(f.Kind=="choice"&&(f.Choices==null||f.Choices.Length==0||f.Choices.Any(string.IsNullOrWhiteSpace)||f.Choices.Distinct().Count()!=f.Choices.Length))
                    throw new InvalidDataException("Chýbajúce hodnoty výberu.");
            }
        }
    }
    internal static Draft Start(Program program,string hash,string actor,string asset,Dictionary<string,string> instrument)
    {
        ValidateProgram(program);Require(actor);Require(asset);Require(hash);
        return new(Guid.NewGuid().ToString("N"),actor,asset,hash,program,new(instrument),0,"Rozpracovaný DEV",[],null);
    }
    internal static Draft Advance(Draft draft,int step,Dictionary<string,string> raw)
    {
        if(draft.State!="Rozpracovaný DEV"||step!=draft.Next||step>=draft.Definition.Stages.Length||draft.Entries.Length!=step)
            throw new InvalidOperationException("Kroky sa nesmú preskakovať, opakovať ani meniť.");
        var fields=draft.Definition.Stages[step].Fields;
        if(raw.Count!=fields.Length||fields.Any(f=>!raw.ContainsKey(f.Key)))throw new InvalidDataException("Nie sú vyplnené všetky povinné údaje.");
        var result=new Dictionary<string,string>(StringComparer.Ordinal);
        foreach(var f in fields){
            var v=Require(raw[f.Key]);
            if(f.Kind=="number"){
                if(!decimal.TryParse(v.Replace(',','.'),NumberStyles.AllowLeadingSign|NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out var number))
                    throw new InvalidDataException(f.Label+": zadajte platné číslo.");
                if(f.Min.HasValue&&number<f.Min.Value||f.Max.HasValue&&number>f.Max.Value)
                    throw new InvalidDataException(f.Label+": mimo dovolených podmienok. Záznam zadržte.");
                v=number.ToString(CultureInfo.InvariantCulture);
            }
            if(f.Kind=="choice"&&!f.Choices!.Contains(v,StringComparer.Ordinal))throw new InvalidDataException(f.Label+": vyberte hodnotu.");
            if(f.Kind=="check"&&v!="Potvrdené")throw new InvalidDataException(f.Label+": nevyhovujúca alebo nepotvrdená kontrola. Záznam zadržte.");
            result.Add(f.Key,v);
        }
        int next=step+1;
        return draft with{Entries=[..draft.Entries,result],Next=next,State=next==draft.Definition.Stages.Length?"Neuverifikovaný DEV – bez konečného výsledku":"Rozpracovaný DEV"};
    }
    internal static Draft Hold(Draft draft,string reason)
    {
        if(draft.State!="Rozpracovaný DEV")throw new InvalidOperationException("Záznam už nie je rozpracovaný.");
        return draft with{State="Zadržaný DEV",Reason=Require(reason)};
    }

    internal static Draft Cancel(Draft draft)
    {
        if(draft.State!="Rozpracovaný DEV")throw new InvalidOperationException("Záznam už nie je rozpracovaný.");
        return draft with{State="Zrušený DEV – bez výsledku",Reason="Záznam ukončený používateľom; bez zmeny evidencie."};
    }

    // Synthetic example only: these are NOT approved instrument methods.
    internal static Program Example(bool micrometer,int start,int span)
    {
        if(micrometer?(span!=25||start is not (0 or 25 or 50 or 75)):(start!=0||span<=0))
            throw new InvalidDataException("Nepodporovaný ukážkový rozsah.");
        Field N(string key,string label,decimal? min=null,decimal? max=null)=>new(key,label,"number",min,max);
        Field C(string key,string label)=>new(key,label,"check");
        Field T(string key,string label)=>new(key,label,"text");
        Field Ref(string key,string label,string id)=>new(key,label,"choice",Choices:[id]);
        Stage S(string id,string label,params Field[] fields)=>new(id,label,fields);
        var measure=new List<Field>();
        int count=micrometer?10:span==150?5:6;
        for(int i=1;i<=count;i++){
            decimal nominal=start+(decimal)span*i/count;
            measure.Add(N("ref_"+i,$"Bod {nominal:0.###} mm – referenčná hodnota Lref [mm]"));
            measure.Add(N("ind_"+i,$"Bod {nominal:0.###} mm – indikácia I [mm]"));
        }
        for(int i=1;i<=(micrometer?7:3);i++)measure.Add(N("rep_"+i,$"Ukážkové opakovanie {i} [mm]"));
        if(micrometer){
            for(int i=1;i<=5;i++)measure.Add(N("partial_fixed_"+i,$"Čiastočný kontakt – pevný dotyk, poloha {i} [mm]"));
            for(int i=1;i<=5;i++)measure.Add(N("partial_spindle_"+i,$"Čiastočný kontakt – vreteno, poloha {i} [mm]"));
            measure.Add(N("flat_fixed","Rovinnosť – pevný dotyk [prúžky]",0));
            measure.Add(N("flat_spindle","Rovinnosť – vreteno [prúžky]",0));
            measure.Add(N("force","Meracia sila [N]",0));
            measure.Add(N("lock","Zmena pri aretácii [µm]"));
        }else{
            for(int i=1;i<=3;i++)measure.Add(N("contact_"+i,$"Priamka kontaktu – poloha {i} [mm]"));
            foreach(var kind in new[]{"vnútorné","hĺbkové","stupňové"}){
                measure.Add(N("s_ref_"+kind,$"{kind} meranie – referenčná hodnota [mm]"));
                measure.Add(N("s_ind_"+kind,$"{kind} meranie – indikácia [mm]"));
            }
        }
        var inspection=new List<Field>{C("surfaces","Čistota a stav meracích plôch"),C("mechanics","Mechanická funkčnosť"),C("display","Čitateľnosť indikácie")};
        if(micrometer){inspection.Add(C("ratchet","Funkcia rohatky / trecej spojky"));inspection.Add(C("spindle","Plynulosť vretena a vôľa"));}
        for(int i=1;i<=(micrometer?1:3);i++)inspection.Add(N("zero_"+i,$"Kontrola nulovej polohy {i} [mm]"));
        var references=new List<Field>{Ref("blocks","Koncové mierky – platný fiktívny etalón","DEMO-BLOCKS")};
        if(micrometer){references.Add(Ref("ball","Čiastočný kontakt","DEMO-BALL"));references.Add(Ref("flat","Rovinná mierka","DEMO-FLAT"));references.Add(Ref("force_ref","Silomer","DEMO-FORCE"));}
        else{references.Add(Ref("roller","Valček","DEMO-ROLLER"));references.Add(Ref("shift","Etalón posunutej chyby","DEMO-STEP"));}
        references.Add(C("reference_ok","Podľa certifikátov overená platnosť, pokrytie všetkých bodov, korekcie a neistota"));
        return new Program(micrometer?"Mikrometer – ukážka":"Posuvné meradlo – ukážka","DEMO-1",micrometer?"micrometer":"caliper",[
            S("identity","Identifikácia",C("identity_ok","Identifikácia meradla potvrdená")),
            S("inspection","Vstupná kontrola",inspection.ToArray()),
            S("environment-start","Podmienky pred meraním",N("temp","Teplota [°C]",18,22),N("rh","Vlhkosť [%]",35,65),N("minutes","Aklimatizácia [min]",60)),
            S("references","Etalóny",references.ToArray()),
            S("measurements","Pevný ukážkový merací program",measure.ToArray()),
            S("environment-end","Záverečná kontrola",N("temp_end","Teplota po meraní [°C]",18,22),N("rh_end","Vlhkosť po meraní [%]",35,65),N("zero_end","Nulová poloha po meraní [mm]")),
            S("evaluation","Výpočty a neistota – bez záveru",N("u","Ukážková rozšírená neistota [µm]",0),T("limits","Poznámka k zdroju limitov (DEV)")),
            S("review","Odborné posúdenie",T("feedback","Pripomienka k pracovnému postupu"),C("no_release","Beriem na vedomie, že nejde o schválenú kalibráciu"))]);
    }
    internal static string PreviewCalculations(Draft draft)
    {
        if(draft.Next<5)return "";
        var m=draft.Entries[4];
        decimal D(string key)=>decimal.Parse(m[key],CultureInfo.InvariantCulture);
        var lines=new List<string>();var errors=new List<decimal>();
        foreach(var key in m.Keys.Where(k=>k.StartsWith("ref_",StringComparison.Ordinal)&&m.ContainsKey("ind_"+k[4..]))){
            var e=(D("ind_"+key[4..])-D(key))*1000;
            errors.Add(Math.Abs(e));lines.Add($"Bod {key[4..]}: e = {e:0.###} µm");
        }
        if(errors.Count>0)lines.Add($"max |e| = {errors.Max():0.###} µm");
        foreach(var (prefix,label) in new[]{("rep_","Opakovateľnosť"),("partial_fixed_","Čiastočný kontakt – pevný dotyk"),("partial_spindle_","Čiastočný kontakt – vreteno"),("contact_","Priamka kontaktu")}){
            var v=m.Keys.Where(k=>k.StartsWith(prefix,StringComparison.Ordinal)).Select(D).ToArray();
            if(v.Length>1)lines.Add($"{label}: {(v.Max()-v.Min())*1000:0.###} µm");
        }
        foreach(var key in m.Keys.Where(k=>k.StartsWith("s_ref_",StringComparison.Ordinal)&&m.ContainsKey("s_ind_"+k[6..])))
            lines.Add($"{key[6..]}: {(D("s_ind_"+key[6..])-D(key))*1000:0.###} µm");
        return string.Join(Environment.NewLine,lines);
    }

    internal static void Verify()
    {
        var p=new Program("Synthetic","1","micrometer",RequiredStages.Select(id=>new Stage(id,id,[new Field("value","Test","number",0,10)])).ToArray());
        var d=Start(p,"test","SyntheticAdmin","DEMO",new());
        void Reject(Action action){try{action();}catch(InvalidOperationException){return;}catch(InvalidDataException){return;}throw new Exception("Calibration guard failed");}
        Reject(()=>Advance(d,1,new(){{"value","1"}}));Reject(()=>Advance(d,0,new()));Reject(()=>Advance(d,0,new(){{"value","11"}}));
        Reject(()=>ValidateProgram(p with{Stages=p.Stages.Skip(1).ToArray()}));
        var held=Hold(d,"Synthetic interruption");Reject(()=>Advance(held,0,new(){{"value","1"}}));
        var cancelled=Cancel(d);Reject(()=>Advance(cancelled,0,new(){{"value","1"}}));
        if(cancelled.Next!=0||cancelled.State!="Zrušený DEV – bez výsledku")throw new Exception("Calibration cancel regression");
        for(int i=0;i<RequiredStages.Length;i++)d=Advance(d,i,new(){{"value","2,5"}});
        if(d.Next!=RequiredStages.Length||d.State!="Neuverifikovaný DEV – bez konečného výsledku"||d.Entries[0]["value"]!="2.5")throw new Exception("Calibration draft progression");
        Reject(()=>Advance(d,d.Next,new()));
        foreach(var (mic,start,span) in new[]{(true,0,25),(true,25,25),(true,50,25),(true,75,25),(false,0,150),(false,0,300),(false,0,5000),(false,0,3500)}){
            var example=Example(mic,start,span);ValidateProgram(example);
            var draft=Start(example,"test","Synthetic","DEMO",new());
            Reject(()=>Advance(draft,0,new(){{"identity_ok","Nevyhovuje"}}));
            for(int i=0;i<example.Stages.Length;i++){
                var raw=example.Stages[i].Fields.ToDictionary(f=>f.Key,f=>f.Kind switch{"check"=>"Potvrdené","choice"=>f.Choices![0],"number"=>(f.Min??0).ToString(CultureInfo.InvariantCulture),_=>"Synthetic"});
                draft=Advance(draft,i,raw);
            }
            if(!PreviewCalculations(draft).Contains("max |e|")||draft.Next!=8)throw new Exception("Example workflow regression");
        }
    }
}
